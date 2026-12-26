// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>CSV import with preview, commit and report (FR-023, T-REG-03) on real PostgreSQL.</summary>
public class InstallationImportTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Counts(int New, int Unchanged, int Changed, int Rejected);
    private sealed record Error(string File, int Row, string Column, string Code);
    private sealed record Change(string File, int Row, string ExternalId, string Kind, string? Note);
    private sealed record Import(Guid Id, string Status, Counts Rows, int ErrorCount, Error[] Errors, Change[] Changes, Guid? JobId);
    private sealed record Accepted(Import Import, JsonElement Job);
    private sealed record Installation(Guid Id, string ExternalId, string Environment, int NodesInScope, JsonElement Topology);
    private sealed record InstallationPage(Installation[] Items, JsonElement Page);
    private sealed record Node(string ExternalId, string Status, bool InScope);
    private sealed record NodePage(Node[] Items, JsonElement Page);

    private const string CustomersHeader = "customer_external_id,customer_name,crm_ref\n";
    private const string InstallationsHeader = "installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source\n";
    private const string NodesHeader = "node_external_id,installation_external_id,node_type,role,status\n";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private async Task<(Guid Tenant, HttpClient Admin)> TenantAsync(string product = "lab-app")
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = product, name = "Lab App" })).StatusCode);
        return (tenant, client);
    }

    private static MultipartFormDataContent Files(string? customers = null, string? installations = null, string? nodes = null)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, text) in new[] { ("customers", customers), ("installations", installations), ("nodes", nodes) })
        {
            if (text is not null)
            {
                var part = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
                part.Headers.ContentType = new("text/csv");
                form.Add(part, name, $"{name}.csv");
            }
        }

        return form;
    }

    private static async Task<Import> PreviewAsync(HttpClient client, MultipartFormDataContent form)
    {
        var response = await client.PostAsync(U("/api/v1/installation-imports"), form);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<Import>())!;
    }

    private async Task<Import> CommitAndRunAsync(HttpClient client, Guid importId)
    {
        var response = await client.PostAsync(U($"/api/v1/installation-imports/{importId}/commit"), null);
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var runner = factory.Services.GetRequiredService<JobRunner>();
        while (await runner.RunDueAsync(20, CancellationToken.None) > 0)
        {
        }

        return (await client.GetFromJsonAsync<Import>(U($"/api/v1/installation-imports/{importId}")))!;
    }

    /// <summary>T-REG-03: 20 installations, a few with wrong mappings.</summary>
    private static (string Customers, string Installations, string Nodes) TwentyInstallations(bool withMistakes)
    {
        var customers = new StringBuilder(CustomersHeader);
        var installations = new StringBuilder(InstallationsHeader);
        var nodes = new StringBuilder(NodesHeader);
        for (var c = 1; c <= 5; c++)
        {
            customers.Append($"cust-{c},Customer {c},\n");
        }

        for (var i = 1; i <= 20; i++)
        {
            var customer = withMistakes && i == 7 ? "cust-99" : $"cust-{((i - 1) % 5) + 1}";
            var product = withMistakes && i == 12 ? "lab-app-typo" : "lab-app";
            var env = withMistakes && i == 15 ? "prod" : "production";
            var confirmed = i % 2 == 0 ? "2026-11-30T09:00:00Z,customer-confirmation" : ",";
            installations.Append($"inst-{i:00},{customer},{product},{env},ops-{i},{confirmed}\n");
            nodes.Append($"srv-a,inst-{i:00},server,app,active\nsrv-b,inst-{i:00},vm,db,active\n");
        }

        if (withMistakes)
        {
            nodes.Append("srv-a,inst-99,server,app,active\n");
        }

        return (customers.ToString(), installations.ToString(), nodes.ToString());
    }

    [Fact]
    public async Task Wrong_mappings_show_in_the_preview_and_the_corrected_import_creates_no_duplicates()
    {
        var (tenant, admin) = await TenantAsync();
        var bad = TwentyInstallations(withMistakes: true);

        var preview = await PreviewAsync(admin, Files(bad.Customers, bad.Installations, bad.Nodes));

        Assert.Equal("previewed", preview.Status);
        Assert.Equal(4, preview.ErrorCount);
        Assert.Contains(preview.Errors, e => e is { File: "installations", Row: 8, Column: "customer_external_id", Code: "unknown_reference" });
        Assert.Contains(preview.Errors, e => e is { File: "installations", Row: 13, Column: "product_external_id", Code: "unknown_reference" });
        Assert.Contains(preview.Errors, e => e is { File: "installations", Row: 16, Column: "environment", Code: "invalid_value" });
        Assert.Contains(preview.Errors, e => e is { File: "nodes", Column: "installation_external_id", Code: "unknown_reference" });
        Assert.Equal(4, preview.Rows.Rejected);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(U($"/api/v1/installation-imports/{preview.Id}/commit"), null)).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<InstallationPage>(U("/api/v1/installations")))!.Items);

        var good = TwentyInstallations(withMistakes: false);
        var fixedPreview = await PreviewAsync(admin, Files(good.Customers, good.Installations, good.Nodes));
        Assert.Equal(0, fixedPreview.ErrorCount);
        Assert.Equal(new Counts(New: 65, Unchanged: 0, Changed: 0, Rejected: 0), fixedPreview.Rows);
        var report = await CommitAndRunAsync(admin, fixedPreview.Id);
        Assert.Equal("committed", report.Status);

        var installations = (await admin.GetFromJsonAsync<InstallationPage>(U("/api/v1/installations?limit=200")))!.Items;
        Assert.Equal(20, installations.Length);
        Assert.All(installations, i => Assert.Equal(2, i.NodesInScope));
        Assert.Equal(10, installations.Count(i => i.Topology.GetProperty("state").GetString() == "confirmed"));

        // The same files again: everything unchanged, nothing written twice.
        var again = await PreviewAsync(admin, Files(good.Customers, good.Installations, good.Nodes));
        Assert.Equal(new Counts(New: 0, Unchanged: 65, Changed: 0, Rejected: 0), again.Rows);
        Assert.Empty(again.Changes);
        Assert.Equal("committed", (await CommitAndRunAsync(admin, again.Id)).Status);
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.Equal(5, await db.Customers.IgnoreQueryFilters().CountAsync(c => c.TenantId == tenant));
        Assert.Equal(20, await db.Installations.IgnoreQueryFilters().CountAsync(i => i.TenantId == tenant));
        Assert.Equal(40, await db.Nodes.IgnoreQueryFilters().CountAsync(n => n.TenantId == tenant));
        Assert.Equal(10, await db.TopologyObservations.IgnoreQueryFilters().CountAsync(o => o.TenantId == tenant));
    }

    [Fact]
    public async Task Changes_and_withdrawals_from_a_file_are_recorded_but_keep_nodes_in_scope()
    {
        var (_, admin) = await TenantAsync();
        var first = await PreviewAsync(admin, Files(CustomersHeader + "c1,Hospital,\n", InstallationsHeader + "i1,c1,lab-app,production,ops,,\n",
            NodesHeader + "n1,i1,server,app,active\nn2,i1,server,app,active\n"));
        await CommitAndRunAsync(admin, first.Id);

        var second = await PreviewAsync(admin, Files(installations: InstallationsHeader + "i1,c1,lab-app,staging,ops,,\n",
            nodes: NodesHeader + "n1,i1,server,app,active\nn2,i1,server,app,decommissioned\n"));
        Assert.Equal(new Counts(New: 0, Unchanged: 1, Changed: 2, Rejected: 0), second.Rows);
        Assert.Contains(second.Changes, c => c.ExternalId == "i1/n2" && c.Note!.Contains("stays in scope", StringComparison.Ordinal));
        await CommitAndRunAsync(admin, second.Id);

        var installation = (await admin.GetFromJsonAsync<InstallationPage>(U("/api/v1/installations")))!.Items.Single();
        Assert.Equal("staging", installation.Environment);
        var nodes = (await admin.GetFromJsonAsync<NodePage>(U($"/api/v1/installations/{installation.Id}/nodes")))!.Items;
        var n2 = nodes.Single(n => n.ExternalId == "n2");
        Assert.Equal("withdrawal_pending", n2.Status);
        Assert.True(n2.InScope);
        var history = await admin.GetFromJsonAsync<JsonElement>(U($"/api/v1/installations/{installation.Id}/history"));
        var withdrawal = history.GetProperty("items").EnumerateArray().First(e => e.GetProperty("kind").GetString() == "withdrawal_requested");
        Assert.StartsWith("CSV import ", withdrawal.GetProperty("reason").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_commit_re_checks_the_data_and_writes_nothing_when_it_changed_meanwhile()
    {
        var (_, admin) = await TenantAsync();
        var products = await admin.GetFromJsonAsync<JsonElement>(U("/api/v1/products"));
        var productId = products.GetProperty("items")[0].GetProperty("id").GetGuid();
        var preview = await PreviewAsync(admin, Files(CustomersHeader + "c1,Hospital,\n", InstallationsHeader + "i1,c1,lab-app,production,,,\n"));
        Assert.Equal(0, preview.ErrorCount);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(U($"/api/v1/products/{productId}/archive"), null)).StatusCode);
        var report = await CommitAndRunAsync(admin, preview.Id);

        Assert.Equal("failed", report.Status);
        Assert.Contains(report.Errors, e => e.Code == "product_archived");
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>(U("/api/v1/customers"))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(U($"/api/v1/installation-imports/{preview.Id}/commit"), null)).StatusCode);
    }

    [Fact]
    public async Task Committing_twice_queues_one_job()
    {
        var (_, admin) = await TenantAsync();
        var preview = await PreviewAsync(admin, Files(CustomersHeader + "c1,Hospital,\n"));

        var a = await (await admin.PostAsync(U($"/api/v1/installation-imports/{preview.Id}/commit"), null)).Content.ReadFromJsonAsync<Accepted>();
        var b = await (await admin.PostAsync(U($"/api/v1/installation-imports/{preview.Id}/commit"), null)).Content.ReadFromJsonAsync<Accepted>();

        Assert.Equal(a!.Job.GetProperty("id").GetGuid(), b!.Job.GetProperty("id").GetGuid());
        Assert.Equal("committing", b.Import.Status);
    }

    [Fact]
    public async Task Requests_that_are_not_template_files_are_refused()
    {
        var (_, admin) = await TenantAsync();

        var json = await admin.PostAsJsonAsync(U("/api/v1/installation-imports"), new { customers = "x" });
        var empty = await admin.PostAsync(U("/api/v1/installation-imports"), new MultipartFormDataContent { { new StringContent("x"), "note" } });
        var formula = await PreviewAsync(admin, Files(CustomersHeader + "c1,=HYPERLINK(\"http://x\"),\n"));
        var header = await PreviewAsync(admin, Files(installations: "installation_external_id,customer_external_id\n"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, json.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("formula_prefix", Assert.Single(formula.Errors).Code);
        Assert.Equal("header_mismatch", Assert.Single(header.Errors).Code);
    }

    [Theory]
    [InlineData(Role.Viewer, false)]
    [InlineData(Role.Operator, true)]
    public async Task Viewers_see_imports_but_cannot_upload_or_commit(Role role, bool canWrite)
    {
        var (tenant, admin) = await TenantAsync();
        var preview = await PreviewAsync(admin, Files(CustomersHeader + "c1,Hospital,\n"));
        var user = await factory.UserAsync("member");
        await factory.AddMemberAsync(tenant, user, role);
        var member = await factory.SessionAsync(user);

        var read = await member.GetAsync(U($"/api/v1/installation-imports/{preview.Id}"));
        var upload = await member.PostAsync(U("/api/v1/installation-imports"), Files(CustomersHeader + "c2,Other,\n"));
        var commit = await member.PostAsync(U($"/api/v1/installation-imports/{preview.Id}/commit"), null);
        var template = await member.GetAsync(U("/api/v1/installation-imports/templates/nodes.csv"));

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(canWrite ? HttpStatusCode.Created : HttpStatusCode.Forbidden, upload.StatusCode);
        Assert.Equal(canWrite ? HttpStatusCode.Accepted : HttpStatusCode.Forbidden, commit.StatusCode);
        Assert.Equal("node_external_id,installation_external_id,node_type,role,status\r\n", await template.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_filled_in_Excel_template_is_previewed_and_imported()
    {
        var (_, admin) = await TenantAsync();
        var response = await admin.GetAsync(U("/api/v1/installation-imports/templates/customers.xlsx?lang=pl"));
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("customers.xlsx", response.Content.Headers.ContentDisposition!.FileName);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(U("/api/v1/installation-imports/templates/customers.xlsx?lang=de"))).StatusCode);

        using var workbook = new MemoryStream();
        await response.Content.CopyToAsync(workbook);
        using (var zip = new ZipArchive(workbook, ZipArchiveMode.Update, leaveOpen: true))
        {
            var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            string xml;
            using (var reader = new StreamReader(sheet.Open()))
            {
                xml = await reader.ReadToEndAsync();
            }

            sheet.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open());
            await writer.WriteAsync(xml.Replace("</sheetData>",
                "<row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>c1</t></is></c><c r=\"B2\" t=\"inlineStr\"><is><t>Szpital Łódź, oddział 2</t></is></c></row></sheetData>",
                StringComparison.Ordinal));
        }

        var preview = await PreviewAsync(admin, new MultipartFormDataContent { { new ByteArrayContent(workbook.ToArray()), "customers", "customers.xlsx" } });
        Assert.Empty(preview.Errors);
        var done = await CommitAndRunAsync(admin, preview.Id);

        Assert.Equal("committed", done.Status);
        var customers = await admin.GetStringAsync(U("/api/v1/customers"));
        Assert.Contains("oddzia", customers, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_tenants_import_looks_missing_and_cannot_be_committed()
    {
        var (_, alice) = await TenantAsync();
        var (_, bob) = await TenantAsync();
        var preview = await PreviewAsync(alice, Files(CustomersHeader + "c1,Hospital,\n"));

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/installation-imports/{preview.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync(U($"/api/v1/installation-imports/{preview.Id}/commit"), null)).StatusCode);
        Assert.Empty((await bob.GetFromJsonAsync<JsonElement>(U("/api/v1/installation-imports"))).GetProperty("items").EnumerateArray());
    }
}
