// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// CRA reporting clock for actively exploited vulnerabilities (PSCP-085) and severe incidents (PSCP-101, docs/54): when the manufacturer became aware,
/// what it did and when, against the 24 h / 72 h / 14 day (vulnerability) or one month (incident) deadlines. A trail only: nothing is sent anywhere.
/// </summary>
public class CraTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record Kev(DateOnly DateAdded, DateOnly? DueDate, bool KnownRansomware);
    private sealed record Exploitation(string Cve, bool ViaAlias, Kev? Kev);
    private sealed record Stage(DateTimeOffset? DueAt, DateTimeOffset? DoneAt, string State);
    private sealed record Clock(DateTimeOffset AwareAt, Stage EarlyWarning, Stage Notification, Stage FinalReport, DateTimeOffset? CorrectiveAt,
        DateTimeOffset? UsersInformedAt, string Status, string? Closure, DateTimeOffset? ClosedAt, DateTimeOffset? NextDueAt);
    private sealed record Step(Guid Id, string Type, DateTimeOffset OccurredAt, string? Reference, string[] MemberStates, Guid? ReleaseId, string? Closure,
        string? Note);
    private sealed record Case(Guid Id, string Kind, string? VulnerabilityId, string? Title, string? Criterion, bool? MaliciousSuspected, Guid? ProductId, string? ProductName, string AwarenessSource, string? AwarenessNote,
        Exploitation? Exploitation, Clock Clock, Step[]? Steps);
    private sealed record MaterialField(string Key, string State, string[] Values, string[]? ToCheck);
    private sealed record MaterialLink(string VulnerabilityId, int AssessedReleases);
    private sealed record Material(string Kind, string Stage, string? VulnerabilityId, MaterialField[] Fields, string Guide, MaterialLink[]? Linked);
    private sealed record CaseList(Case[] Items);
    private sealed record Candidate(string VulnerabilityId, Exploitation Exploitation);
    private sealed record KevImport(string FileName);
    private sealed record Candidates(Candidate[] Items, KevImport? Kev, bool Truncated);

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Security, HttpClient Operator, HttpClient Viewer, Guid Product, Guid Release);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static string At(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static DateTimeOffset Second(DateTimeOffset t) => new(t.Ticks - (t.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Lab> LabAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var sm = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sm, Role.SecurityManager);
        var op = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, op, Role.Operator);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        var release = (await Expect<Created>(await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;

        JsonObject Finding(string id, params string[] aliases) => new()
        {
            ["vulnerabilityId"] = id,
            ["component"] = new JsonObject { ["purl"] = "pkg:nuget/Newtonsoft.Json@12.0.3", ["name"] = "Newtonsoft.Json", ["version"] = "12.0.3" },
            ["severity"] = "high",
            ["aliases"] = new JsonArray([.. aliases.Select(a => (JsonNode)a)]),
        };
        var report = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["importId"] = "sca-cra",
            ["releaseExternalId"] = "lab-app-b101",
            ["scanner"] = new JsonObject { ["name"] = "lab-scanner", ["version"] = "1.0" },
            ["scannedAt"] = At(DateTimeOffset.UtcNow.AddMinutes(-5)),
            ["findings"] = new JsonArray(Finding("CVE-2099-0001"), Finding("GHSA-xxxx-yyyy-zzzz", "CVE-2099-0003"), Finding("CVE-2099-0002")),
        };
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"),
            new StringContent(report.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }

        return new(tenant, client, await factory.SessionAsync(sm), await factory.SessionAsync(op), await factory.SessionAsync(viewer), product.Id, release);
    }

    private static async Task LoadKevAsync(Lab lab, params string[] cves)
    {
        var kev = new JsonObject
        {
            ["title"] = "CISA Catalog of Known Exploited Vulnerabilities",
            ["catalogVersion"] = "2026.12.11",
            ["dateReleased"] = "2026-12-11T16:58:36.6011Z",
            ["count"] = cves.Length,
            ["vulnerabilities"] = new JsonArray([.. cves.Select(c => (JsonNode)new JsonObject
            {
                ["cveID"] = c,
                ["vendorProject"] = "Lab",
                ["product"] = "Lab product",
                ["vulnerabilityName"] = $"{c} lab vulnerability",
                ["dateAdded"] = "2026-12-10",
                ["shortDescription"] = "Synthetic.",
                ["requiredAction"] = "Apply updates.",
                ["dueDate"] = "2026-12-31",
                ["knownRansomwareCampaignUse"] = "Unknown",
                ["notes"] = "",
                ["cwes"] = new JsonArray(),
            })]),
        };
        var content = new StringContent(kev.ToJsonString(), Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        Assert.Equal(HttpStatusCode.Created, (await lab.Admin.PostAsync(U("/api/v1/exploit-data/kev?fileName=kev.json"), content)).StatusCode);
    }

    private static Task<HttpResponseMessage> OpenAsync(HttpClient client, string vulnerabilityId, DateTimeOffset aware, Guid? productId = null) =>
        client.PostAsJsonAsync(U("/api/v1/cra-cases"), new
        {
            vulnerabilityId,
            productId,
            awareAt = At(aware),
            awarenessSource = "customer_report",
            awarenessNote = "Customer SOC saw exploitation.",
        });

    private static Task<HttpResponseMessage> StepAsync(HttpClient client, Guid caseId, object body) =>
        client.PostAsJsonAsync(U($"/api/v1/cra-cases/{caseId}/steps"), body);

    [Fact]
    public async Task A_case_keeps_the_trail_and_runs_the_three_clocks_from_awareness_and_from_the_fix()
    {
        var lab = await LabAsync();
        // No KEV file yet: no prompt, and no claim that nothing is exploited.
        var none = await Expect<Candidates>(await lab.Viewer.GetAsync(U("/api/v1/cra-candidates")));
        Assert.Equal((0, (KevImport?)null), (none.Items.Length, none.Kev));

        await LoadKevAsync(lab, "CVE-2099-0001", "CVE-2099-0003");
        var candidates = await Expect<Candidates>(await lab.Viewer.GetAsync(U("/api/v1/cra-candidates")));
        Assert.Equal(["CVE-2099-0001", "GHSA-xxxx-yyyy-zzzz"], candidates.Items.Select(c => c.VulnerabilityId).Order());
        Assert.True(candidates.Items.Single(c => c.VulnerabilityId.StartsWith("GHSA", StringComparison.Ordinal)).Exploitation.ViaAlias);
        Assert.Equal("kev.json", candidates.Kev!.FileName);

        var aware = Second(DateTimeOffset.UtcNow.AddHours(-30));
        Assert.Equal(HttpStatusCode.Forbidden, (await OpenAsync(lab.Operator, "CVE-2099-0001", aware)).StatusCode);
        var opened = await Expect<Case>(await OpenAsync(lab.Security, "CVE-2099-0001", aware, lab.Product), HttpStatusCode.Created);
        Assert.Equal(("CVE-2099-0001", "Lab App", "customer_report", "open"), (opened.VulnerabilityId, opened.ProductName, opened.AwarenessSource,
            opened.Clock.Status));
        Assert.Equal("CVE-2099-0001", opened.Exploitation!.Cve);
        // 30 hours after awareness: the early warning is overdue, the notification is still due, the final report waits for a fix.
        Assert.Equal((aware.AddHours(24), "overdue"), (opened.Clock.EarlyWarning.DueAt!.Value, opened.Clock.EarlyWarning.State));
        Assert.Equal((aware.AddHours(72), "due"), (opened.Clock.Notification.DueAt!.Value, opened.Clock.Notification.State));
        Assert.Equal("waiting_for_corrective", opened.Clock.FinalReport.State);
        Assert.Equal(HttpStatusCode.Conflict, (await OpenAsync(lab.Admin, "CVE-2099-0001", aware, lab.Product)).StatusCode);
        Assert.Equal(["GHSA-xxxx-yyyy-zzzz"], (await Expect<Candidates>(await lab.Viewer.GetAsync(U("/api/v1/cra-candidates")))).Items.Select(c => c.VulnerabilityId));

        var id = opened.Id;
        await Expect<Case>(await StepAsync(lab.Security, id, new
        {
            type = "early_warning_sent",
            occurredAt = At(aware.AddHours(26)),
            reference = "SRP-2026-0042",
            memberStates = new[] { "pl", "DE", "PL" },
        }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Security, id, new { type = "final_report_sent", occurredAt = At(aware.AddHours(27)) })).StatusCode);
        await Expect<Case>(await StepAsync(lab.Security, id, new { type = "notification_sent", occurredAt = At(aware.AddHours(28)), reference = "SRP-2026-0042" }),
            HttpStatusCode.Created);
        await Expect<Case>(await StepAsync(lab.Admin, id, new { type = "corrective_measure_available", occurredAt = At(aware.AddHours(29)), releaseId = lab.Release }),
            HttpStatusCode.Created);
        var informed = await Expect<Case>(await StepAsync(lab.Security, id, new
        {
            type = "users_informed",
            occurredAt = At(aware.AddHours(29)),
            note = "Advisory to all customers.",
        }), HttpStatusCode.Created);
        Assert.Equal(("done_late", "done_on_time", "due"), (informed.Clock.EarlyWarning.State, informed.Clock.Notification.State, informed.Clock.FinalReport.State));
        Assert.Equal(aware.AddHours(29).AddDays(14), informed.Clock.FinalReport.DueAt);
        Assert.Equal(aware.AddHours(29).AddDays(14), informed.Clock.NextDueAt);
        Assert.Equal(aware.AddHours(29), informed.Clock.UsersInformedAt);
        Assert.Equal(["DE", "PL"], informed.Steps!.Single(s => s.Type == "early_warning_sent").MemberStates);

        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Security, id, new { type = "closed", occurredAt = At(aware.AddHours(29)), closure = "completed" })).StatusCode);
        await Expect<Case>(await StepAsync(lab.Security, id, new { type = "final_report_sent", occurredAt = At(aware.AddHours(29)), reference = "SRP-2026-0042" }),
            HttpStatusCode.Created);
        var closed = await Expect<Case>(await StepAsync(lab.Security, id, new { type = "closed", occurredAt = At(aware.AddHours(29)), closure = "completed" }),
            HttpStatusCode.Created);
        Assert.Equal(("closed", "completed", (DateTimeOffset?)null), (closed.Clock.Status, closed.Clock.Closure, closed.Clock.NextDueAt));
        Assert.Equal(HttpStatusCode.Conflict, (await StepAsync(lab.Security, id, new { type = "note", occurredAt = At(aware.AddHours(29)), note = "late" })).StatusCode);

        // Every member reads the trail; the list puts open cases first.
        var detail = await Expect<Case>(await lab.Viewer.GetAsync(U($"/api/v1/cra-cases/{id}")));
        Assert.Equal(["early_warning_sent", "notification_sent", "corrective_measure_available", "users_informed", "final_report_sent", "closed"],
            detail.Steps!.Select(s => s.Type));
        Assert.Single((await Expect<CaseList>(await lab.Viewer.GetAsync(U("/api/v1/cra-cases?status=closed")))).Items);
        Assert.Empty((await Expect<CaseList>(await lab.Viewer.GetAsync(U("/api/v1/cra-cases?status=open")))).Items);
        Assert.Null((await Expect<CaseList>(await lab.Viewer.GetAsync(U("/api/v1/cra-cases")))).Items.Single().Steps);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Viewer.GetAsync(U("/api/v1/cra-cases?status=late"))).StatusCode);
        // A closed case does not block a new one for the same vulnerability.
        await Expect<Case>(await OpenAsync(lab.Security, "CVE-2099-0001", aware.AddDays(1), lab.Product), HttpStatusCode.Created);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        async Task<long> CountAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("t", lab.Tenant);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        Assert.Equal(2, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'cra.case_opened'"));
        Assert.Equal(6, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'cra.step_recorded'"));
        foreach (var sql in new[]
        {
            "UPDATE aftory.cra_cases SET aware_at = now()",
            "DELETE FROM aftory.cra_steps",
            "UPDATE aftory.cra_steps SET occurred_at = now()",
            "TRUNCATE aftory.cra_steps",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }
    }

    [Fact]
    public async Task A_corrected_awareness_and_a_case_closed_as_not_exploited_stay_in_the_trail()
    {
        var lab = await LabAsync();
        var aware = Second(DateTimeOffset.UtcNow.AddHours(-2));
        var opened = await Expect<Case>(await OpenAsync(lab.Admin, "CVE-2099-0002", aware), HttpStatusCode.Created);
        Assert.Null(opened.Exploitation);

        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Admin, opened.Id, new { type = "awareness_corrected", occurredAt = At(aware.AddHours(-20)) })).StatusCode);
        var corrected = await Expect<Case>(await StepAsync(lab.Admin, opened.Id, new
        {
            type = "awareness_corrected",
            occurredAt = At(aware.AddHours(-20)),
            note = "The first customer ticket was earlier.",
        }), HttpStatusCode.Created);
        Assert.Equal((aware.AddHours(-20), aware.AddHours(4), "due"), (corrected.Clock.AwareAt, corrected.Clock.EarlyWarning.DueAt!.Value,
            corrected.Clock.EarlyWarning.State));

        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Admin, opened.Id, new { type = "closed", occurredAt = At(aware), closure = "not_actively_exploited" })).StatusCode);
        var closed = await Expect<Case>(await StepAsync(lab.Admin, opened.Id, new
        {
            type = "closed",
            occurredAt = At(aware),
            closure = "not_actively_exploited",
            note = "Proof of concept only, no exploitation seen.",
        }), HttpStatusCode.Created);
        Assert.Equal(("not_required", "not_required", "not_required"), (closed.Clock.EarlyWarning.State, closed.Clock.Notification.State,
            closed.Clock.FinalReport.State));
        Assert.Equal(2, closed.Steps!.Length);
    }

    private static object Incident(Lab lab, DateTimeOffset aware, string title = "Build server access", bool? malicious = null) => new
    {
        kind = "severe_incident",
        title,
        criterion = "malicious_code",
        maliciousSuspected = malicious,
        productId = lab.Product,
        awareAt = At(aware),
        awarenessSource = "internal_monitoring",
        awarenessNote = "Unknown sign-in to the build server.",
    };

    [Fact]
    public async Task A_severe_incident_runs_its_own_clock_one_month_from_the_notification()
    {
        var lab = await LabAsync();
        var aware = Second(DateTimeOffset.UtcNow.AddHours(-30));
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Operator.PostAsJsonAsync(U("/api/v1/cra-cases"), Incident(lab, aware))).StatusCode);
        var opened = await Expect<Case>(await lab.Security.PostAsJsonAsync(U("/api/v1/cra-cases"), Incident(lab, aware, malicious: true)), HttpStatusCode.Created);
        Assert.Equal(("severe_incident", null, "Build server access", "malicious_code", true),
            (opened.Kind, opened.VulnerabilityId, opened.Title, opened.Criterion, opened.MaliciousSuspected));
        Assert.Equal(("overdue", "due", "waiting_for_notification"), (opened.Clock.EarlyWarning.State, opened.Clock.Notification.State, opened.Clock.FinalReport.State));
        Assert.Null(opened.Exploitation);
        // A second click opens no second case; another name or a vulnerability is another case.
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U("/api/v1/cra-cases"), Incident(lab, aware, " build SERVER access "))).StatusCode);
        await Expect<Case>(await OpenAsync(lab.Security, "CVE-2099-0001", aware, lab.Product), HttpStatusCode.Created);

        var id = opened.Id;
        // A fix alone does not start the final report: only the notification does.
        var measured = await Expect<Case>(await StepAsync(lab.Security, id, new { type = "corrective_measure_available", occurredAt = At(aware.AddHours(3)), releaseId = lab.Release }),
            HttpStatusCode.Created);
        Assert.Equal("waiting_for_notification", measured.Clock.FinalReport.State);
        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Security, id, new { type = "final_report_sent", occurredAt = At(aware.AddHours(4)) })).StatusCode);
        await Expect<Case>(await StepAsync(lab.Security, id, new { type = "early_warning_sent", occurredAt = At(aware.AddHours(4)), memberStates = new[] { "PL" } }),
            HttpStatusCode.Created);
        var notified = await Expect<Case>(await StepAsync(lab.Security, id, new { type = "notification_sent", occurredAt = At(aware.AddHours(5)) }), HttpStatusCode.Created);
        Assert.Equal((aware.AddHours(5).AddMonths(1), "due"), (notified.Clock.FinalReport.DueAt!.Value, notified.Clock.FinalReport.State));

        // What art. 14(4) asks for, per stage: the case's facts are recorded, what happened and why a person writes.
        async Task<Material> MaterialAsync(string stage) => await Expect<Material>(await lab.Viewer.GetAsync(U($"/api/v1/cra-cases/{id}/report-material/{stage}")));
        var early = await MaterialAsync("early_warning");
        Assert.Equal(("severe_incident", null), (early.Kind, early.VulnerabilityId));
        Assert.Contains("14(4)", early.Guide, StringComparison.Ordinal);
        Assert.Equal(["incident", "product", "malicious_suspected", "member_states", "aware_at"], early.Fields.Select(f => f.Key));
        Assert.All(early.Fields, f => Assert.Equal("recorded", f.State));
        Assert.Equal(["suspected"], early.Fields.Single(f => f.Key == "malicious_suspected").Values);
        var notification = await MaterialAsync("notification");
        Assert.Equal(["incident_nature", "initial_assessment", "user_measures", "sensitivity"], notification.Fields.Where(f => f.State == "by_person").Select(f => f.Key));
        Assert.Equal("recorded", notification.Fields.Single(f => f.Key == "corrective_measure").State);
        var final = await MaterialAsync("final_report");
        Assert.Equal(["incident_description", "impact", "root_cause", "ongoing_mitigation"], final.Fields.Where(f => f.State == "by_person").Select(f => f.Key));
        Assert.Equal("missing", final.Fields.Single(f => f.Key == "users_informed").State);

        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Security, id,
            new { type = "closed", occurredAt = At(aware.AddHours(6)), closure = "not_actively_exploited", note = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Security, id, new { type = "closed", occurredAt = At(aware.AddHours(6)), closure = "completed" })).StatusCode);
        await Expect<Case>(await StepAsync(lab.Security, id, new { type = "final_report_sent", occurredAt = At(aware.AddHours(6)) }), HttpStatusCode.Created);
        var closed = await Expect<Case>(await StepAsync(lab.Security, id, new { type = "closed", occurredAt = At(aware.AddHours(6)), closure = "completed" }),
            HttpStatusCode.Created);
        Assert.Equal(("closed", "done_on_time"), (closed.Clock.Status, closed.Clock.FinalReport.State));

        // Both kinds stand in one list, and the name a person typed stays out of the audit log.
        var all = (await Expect<CaseList>(await lab.Viewer.GetAsync(U("/api/v1/cra-cases")))).Items;
        Assert.Equal(["vulnerability", "severe_incident"], all.Select(c => c.Kind));
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var audit = new NpgsqlCommand("SELECT count(*) FILTER (WHERE details::text ILIKE '%build server%'), count(*) FROM aftory.audit_events WHERE tenant_id = @t AND object_id = @id", connection);
        audit.Parameters.AddWithValue("t", lab.Tenant);
        audit.Parameters.AddWithValue("id", id.ToString());
        await using (var reader = await audit.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal((0L, 6L), (reader.GetInt64(0), reader.GetInt64(1)));
        }

        // The database holds the line too: an incident never carries a vulnerability, nor lacks a name.
        await using var broken = new NpgsqlCommand("""
            INSERT INTO aftory.cra_cases (id, tenant_id, kind, aware_at, awareness_source, opened_at)
            VALUES (gen_random_uuid(), @t, 'severe_incident', now(), 'other', now())
            """, connection);
        broken.Parameters.AddWithValue("t", lab.Tenant);
        Assert.Equal("CK_cra_cases_subject", (await Assert.ThrowsAsync<PostgresException>(() => broken.ExecuteNonQueryAsync())).ConstraintName);
    }

    [Fact]
    public async Task An_incident_needs_a_name_and_a_reason_and_can_end_as_not_severe()
    {
        var lab = await LabAsync();
        var other = await LabAsync();
        var aware = Second(DateTimeOffset.UtcNow.AddHours(-1));
        async Task<HttpStatusCode> StatusAsync(object body) => (await lab.Admin.PostAsJsonAsync(U("/api/v1/cra-cases"), body)).StatusCode;

        foreach (var body in new object[]
        {
            new { kind = "outage", title = "x", criterion = "malicious_code", awareAt = At(aware), awarenessSource = "other" },
            new { kind = "severe_incident", title = " ", criterion = "malicious_code", awareAt = At(aware), awarenessSource = "other" },
            new { kind = "severe_incident", title = new string('x', 201), criterion = "malicious_code", awareAt = At(aware), awarenessSource = "other" },
            new { kind = "severe_incident", title = "x", awareAt = At(aware), awarenessSource = "other" },
            new { kind = "severe_incident", title = "x", criterion = "malicious_code", awareAt = At(aware), awarenessSource = "kev_catalogue" },
            new { kind = "severe_incident", title = "x", criterion = "malicious_code", vulnerabilityId = "CVE-2099-0001", awareAt = At(aware), awarenessSource = "other" },
            new { vulnerabilityId = "CVE-2099-0001", title = "x", awareAt = At(aware), awarenessSource = "other" },
            Incident(lab, DateTimeOffset.UtcNow.AddHours(1)),
            Incident(other, aware),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(body));
        }

        var opened = await Expect<Case>(await lab.Admin.PostAsJsonAsync(U("/api/v1/cra-cases"), Incident(lab, aware)), HttpStatusCode.Created);
        var early = await Expect<Material>(await lab.Admin.GetAsync(U($"/api/v1/cra-cases/{opened.Id}/report-material/early_warning")));
        Assert.Equal("by_person", early.Fields.Single(f => f.Key == "malicious_suspected").State);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync(U($"/api/v1/cra-cases/{opened.Id}/report-material/early_warning"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Admin, opened.Id, new { type = "closed", occurredAt = At(aware), closure = "not_severe" })).StatusCode);
        var closed = await Expect<Case>(await StepAsync(lab.Admin, opened.Id, new { type = "closed", occurredAt = At(aware), closure = "not_severe", note = "A test account of our own." }),
            HttpStatusCode.Created);
        Assert.Equal(("not_severe", "not_required"), (closed.Clock.Closure, closed.Clock.FinalReport.State));

        var vulnerability = await Expect<Case>(await OpenAsync(lab.Admin, "CVE-2099-0002", aware), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Admin, vulnerability.Id, new { type = "closed", occurredAt = At(aware), closure = "not_severe", note = "x" })).StatusCode);
    }

    [Fact]
    public async Task Inputs_are_checked_and_another_organisations_case_is_not_found()
    {
        var lab = await LabAsync();
        var other = await LabAsync();
        var now = DateTimeOffset.UtcNow;

        Assert.Equal(HttpStatusCode.BadRequest, (await OpenAsync(lab.Admin, "CVE-2099-9999", now)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await OpenAsync(lab.Admin, "CVE-2099-0001", now.AddHours(1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await OpenAsync(lab.Admin, "CVE-2099-0001", now, other.Product)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/cra-cases"),
            new { vulnerabilityId = "CVE-2099-0001", awareAt = At(now), awarenessSource = "rumour" })).StatusCode);
        var created = await Expect<Case>(await OpenAsync(lab.Admin, "CVE-2099-0001", now.AddHours(-1), lab.Product), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Admin, created.Id, new
        {
            type = "early_warning_sent",
            occurredAt = At(now),
            memberStates = new[] { "US" },
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Admin, created.Id, new { type = "early_warning_sent", occurredAt = At(now.AddHours(2)) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Admin, created.Id, new
        {
            type = "corrective_measure_available",
            occurredAt = At(now),
            releaseId = other.Release,
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await StepAsync(lab.Admin, created.Id, new { type = "notification_sent", occurredAt = At(now), releaseId = lab.Release })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await StepAsync(lab.Viewer, created.Id, new { type = "note", occurredAt = At(now), note = "x" })).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync(U($"/api/v1/cra-cases/{created.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await StepAsync(other.Admin, created.Id, new { type = "note", occurredAt = At(now), note = "x" })).StatusCode);
        Assert.Empty((await Expect<CaseList>(await other.Viewer.GetAsync(U("/api/v1/cra-cases")))).Items);
    }

    [Fact]
    public async Task The_material_names_releases_without_a_decision_so_the_list_of_versions_is_not_taken_for_a_complete_one()
    {
        const string Ghsa = "GHSA-xxxx-yyyy-zzzz", Cve = "CVE-2099-0003";
        var lab = await LabAsync();
        var later = (await Expect<Created>(await lab.Admin.PostAsync(U($"/api/v1/products/{lab.Product}/releases"),
            new StringContent(Fixture("releases", "lab-app-b102.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;

        async Task DecideAsync(Guid release, string vulnerability, string outcome)
        {
            var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release}/assessments/{vulnerability}"))
            {
                Content = JsonContent.Create(new { outcome, reason = "Checked in the build for this test.", evidenceRefs = new[] { "SEC-1" } }),
            };
            put.Headers.IfMatch.ParseAdd("\"0\"");
            var draft = await Expect<Created>(await lab.Security.SendAsync(put));
            var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft.Id}/approve"));
            approve.Headers.IfMatch.ParseAdd("\"1\"");
            await Expect<Created>(await lab.Security.SendAsync(approve));
        }

        var aware = Second(DateTimeOffset.UtcNow.AddHours(-5));
        var id = (await Expect<Case>(await OpenAsync(lab.Security, Ghsa, aware, lab.Product), HttpStatusCode.Created)).Id;
        async Task<MaterialField> FieldAsync(string key) => (await Expect<Material>(await lab.Viewer.GetAsync(
            U($"/api/v1/cra-cases/{id}/report-material/notification")))).Fields.Single(f => f.Key == key);

        // The scanner reported the first release; nobody decided.
        var versions = await FieldAsync("versions");
        Assert.Equal(("missing", 0), (versions.State, versions.Values.Length));
        Assert.Equal(["1.4.0"], versions.ToCheck!);

        // The second one is known as affected only under the identifier the advisory gives as an alias.
        await DecideAsync(lab.Release, Ghsa, "affected");
        await DecideAsync(later, Cve, "affected");
        versions = await FieldAsync("versions");
        Assert.Equal(["1.4.0"], versions.Values);
        Assert.Equal(["1.4.1"], versions.ToCheck!);
        var material = await Expect<Material>(await lab.Viewer.GetAsync(U($"/api/v1/cra-cases/{id}/report-material/early_warning")));
        Assert.Equal([new MaterialLink(Cve, 1)], material.Linked!);

        // A corrective release counts as fixed only by an approved decision.
        await Expect<Case>(await StepAsync(lab.Security, id, new { type = "corrective_measure_available", occurredAt = At(aware.AddHours(1)), releaseId = later }),
            HttpStatusCode.Created);
        Assert.Equal(["1.4.1"], (await FieldAsync("corrective_measure")).ToCheck!);
        await DecideAsync(later, Ghsa, "fixed");
        Assert.Null((await FieldAsync("corrective_measure")).ToCheck);
        Assert.Empty((await FieldAsync("versions")).ToCheck!);
    }
}
