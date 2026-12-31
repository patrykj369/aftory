// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aftory.Api.Auth;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// The invented company of the demo with three products, and one more customer who has only Halvorn Gateway. Oskar's
/// colleague may see Halvorn Desk alone: every role except the administrator's, one product.
/// </summary>
public sealed class LimitedMemberWorld : IAsyncLifetime
{
    /// <summary>A copy of the database as the story left it, for the upgrade test.</summary>
    public const string UpgradeDatabase = "aftory_upgrade";

    public DemoRecordingFactory Factory { get; } = new();

    public HttpClient Administrator { get; private set; } = null!;

    /// <summary>Security manager, operator and viewer in one person, limited to Halvorn Desk.</summary>
    public HttpClient Limited { get; private set; } = null!;

    public Guid LimitedId { get; private set; }

    public Guid Tenant { get; private set; }

    public Guid Desk { get; private set; }

    public Guid Gateway { get; private set; }

    public async Task InitializeAsync()
    {
        await Factory.InitializeAsync();
        await Factory.EnsureMigratedAsync();
        var story = new DemoRecording(Factory);
        await story.LiveAsync();
        (Tenant, Administrator, Desk, Gateway) = (story.Tenant, story.Administrator, story.Products["desk"], story.Products["gateway"]);

        // What the story has only for Desk, or not at all, exists for a hidden product too.
        var customer = Id(await PostAsync("customers", new { externalId = "zorvik", name = "Zorvik Mining" }));
        var installation = Id(await PostAsync("installations", new { externalId = "zorvik-gw", customerId = customer, productId = Gateway, environment = "production" }));
        await PostAsync($"installations/{installation}/nodes", new { externalId = "zorvik-pit-1", nodeType = "server" });
        await PostAsync("actions", new { name = "Visit the Zorvik pit", type = "customer_report", ownerRef = "field-team", resolutions = new[] { "measure_runtime" }, costMode = "once", expectedMinutes = 60, customerId = customer });
        await PostAsync("planning-constraints", new { kind = "no_customer_contact", customerId = customer, reason = "Only through Zorvik headquarters." });
        await PostAsync("fleet-report-schedules", new { name = "Zorvik every week", productId = Gateway, cadence = "weekly", dayOfWeek = 1, timeOfDay = "07:00", timeZone = "UTC" });
        await PostAsync("fleet-report-schedules", new { name = "Desk every week", productId = Desk, cadence = "weekly", dayOfWeek = 1, timeOfDay = "07:00", timeZone = "UTC" });
        foreach (var product in new[] { Gateway, Desk })
        {
            await PostAsync("fleet-reports", new { productId = product });
        }

        await story.CatchUpAsync();
        await Factory.ExecInDatabaseAsync("sh", "-c", $"createdb -U postgres {UpgradeDatabase} && pg_dump -U postgres aftory_test | psql -q -v ON_ERROR_STOP=1 -U postgres {UpgradeDatabase}");
        await FillHiddenAsync();
        LimitedId = await Factory.UserAsync("Marta Limited");
        await Factory.AddMemberAsync(Tenant, LimitedId, Role.SecurityManager | Role.Operator | Role.Viewer);
        using var put = await Administrator.PutAsJsonAsync(U($"tenant/members/{LimitedId}/products"), new { productIds = new[] { Desk } });
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        Limited = await Factory.SessionAsync(LimitedId, Tenant);
    }

    /// <summary>
    /// The story has no Gateway row in some tables. One is put there directly, without its relations: it only has to exist, because
    /// nobody who is limited to Desk may learn that it does.
    /// </summary>
    private async Task FillHiddenAsync()
    {
        foreach (var t in ProductScopes.Tables.Where(t => t.Table != "products" && t.Kind is (ProductScopeKind.Product or ProductScopeKind.Inherited)))
        {
            var columns = await SqlAsync($"""
                SELECT column_name || '|' || udt_name FROM information_schema.columns
                WHERE table_schema = 'aftory' AND table_name = '{t.Table}' AND is_nullable = 'NO' AND is_generated = 'NEVER' AND is_identity = 'NO'
                """);
            if (!columns.Contains("id|uuid") || (await SqlAsync($"SELECT 1 FROM aftory.{t.Table} WHERE product_id IS DISTINCT FROM '{Desk}' LIMIT 1")).Count > 0)
            {
                continue;
            }

            var values = columns.Select(c => c.Split('|')).Where(c => c[0] != "product_id").ToDictionary(c => c[0], c => c[0] == "tenant_id" ? $"'{Tenant}'" : c[1] switch
            {
                "uuid" => "gen_random_uuid()",
                "timestamptz" => "now()",
                "date" => "current_date",
                "bool" => "false",
                "jsonb" => "'[]'",
                "bytea" => "'\\x00'",
                "int4" or "int8" or "int2" or "numeric" or "float8" => "1",
                _ when c[1].StartsWith('_') => "'{}'",
                _ => "'x'",
            });
            values["product_id"] = $"'{Gateway}'";
            var checks = await SqlAsync($"SELECT quote_ident(conname) FROM pg_constraint WHERE conrelid = 'aftory.{t.Table}'::regclass AND contype = 'c'");
            await SqlAsync($"""
                SET session_replication_role = replica;
                {string.Concat(checks.Select(c => $"ALTER TABLE aftory.{t.Table} DROP CONSTRAINT {c};"))}
                INSERT INTO aftory.{t.Table} ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});
                """);
        }
    }

    public async Task DisposeAsync() => await ((IAsyncLifetime)Factory).DisposeAsync();

    public static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    private static Guid Id(JsonNode node) => node["id"]!.GetValue<Guid>();

    private async Task<JsonNode> PostAsync(string path, object body)
    {
        using var response = await Administrator.PostAsJsonAsync(U(path), body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    /// <summary>As the owner of the database, whom no policy limits.</summary>
    public async Task<List<string>> SqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.IsDBNull(0) ? "" : reader.GetValue(0).ToString()!);
        }

        return rows;
    }
}

/// <summary>
/// PSCP-149, docs/104: a member limited to one product asks every path of the API for everything of the others. The paths come
/// from the running application and the hidden records from the database, so a new path or table is tested the day it is added.
/// </summary>
public class ProductPermissionLeakTests(LimitedMemberWorld world) : IClassFixture<LimitedMemberWorld>
{
    /// <summary>The table a path parameter names a record of. A parameter that is not here fails the test.</summary>
    private static readonly Dictionary<string, string> TableOf = new()
    {
        ["actionId"] = "catalog_actions",
        ["alertId"] = "security_alerts",
        ["assessmentId"] = "assessments",
        ["campaignId"] = "campaigns",
        ["caseId"] = "cra_cases",
        ["constraintId"] = "planning_constraints",
        ["customerId"] = "customers",
        ["deliveryId"] = "communication_deliveries",
        ["evaluationId"] = "report_evaluations",
        ["evidenceId"] = "observations",
        ["exceptionId"] = "campaign_exceptions",
        ["installationId"] = "installations",
        ["issueId"] = "known_issues",
        ["linkId"] = "jira_links",
        ["/installations/linkId"] = "installation_links",
        ["upgradePlanId"] = "upgrade_plans",
        ["comparisonId"] = "patch_comparisons",
        ["decisionId"] = "patch_decisions",
        ["matchId"] = "advisory_matches",
        ["nodeId"] = "nodes",
        ["noticeId"] = "customer_communications",
        ["planId"] = "campaign_plans",
        ["productId"] = "products",
        ["publicAdvisoryId"] = "public_advisories",
        ["referenceId"] = "known_issue_references",
        ["releaseId"] = "releases",
        ["revisionId"] = "sbom_revisions",
        ["replyId"] = "customer_scan_replies",
        ["scanId"] = "customer_scans",
        ["scheduleId"] = "fleet_report_schedules",
        ["teamId"] = "teams",
        ["substituteId"] = "team_substitutes",
        ["technicalDocumentId"] = "technical_documents",
        ["technicalFileId"] = "technical_files",
        ["/campaign-tasks/taskId"] = "campaign_tasks",
        ["/ai/taskId"] = "ai_tasks",
        ["tokenId"] = "api_tokens",
        ["/campaign-reports/reportId"] = "campaign_reports",
        ["/fleet-reports/reportId"] = "fleet_reports",
        ["/finding-imports/importId"] = "finding_imports",
        ["/vex-imports/importId"] = "vex_imports",
        ["/exploit-data/importId"] = "exploit_data_imports",
    };

    private static readonly Dictionary<string, string[]> WordsOf = new()
    {
        ["question"] = ["affected_customers", "installation_state", "stale_evidence", "fleet_backlog", "release_assessments", "campaign_blockers", "report_review"],
        ["subject"] = ["vulnerability", "evidence_gaps", "campaign_report", "fleet_report"],
        ["stage"] = ["early_warning", "notification", "final_report"],
        ["kind"] = ["csaf", "page"],
        ["file"] = ["installations.csv"],
        ["revision"] = ["1"],
        ["number"] = ["1"],
    };

    private static readonly Regex Parameter = new(@"\{(\w+)(?::\w+)?\}");
    private static readonly Regex AnyId = new("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}");

    private sealed record Route(string Method, string Template, Role Roles, bool WithinProducts)
    {
        public string Key => $"{Method} {Template["/api/v1".Length..]}";

        public IReadOnlyList<string> Parameters => [.. Parameter.Matches(Template).Select(m => m.Groups[1].Value)];

        public string Path(Dictionary<string, string> values) => Parameter.Replace(Template, m => Uri.EscapeDataString(values[m.Groups[1].Value]));

        public string? Table(string parameter)
        {
            var specific = TableOf.Keys.FirstOrDefault(k => k.StartsWith('/') && k.EndsWith("/" + parameter, StringComparison.Ordinal)
                && Template.StartsWith("/api/v1" + k[..^parameter.Length], StringComparison.Ordinal));
            return specific is not null ? TableOf[specific] : TableOf.GetValueOrDefault(parameter);
        }
    }

    private IReadOnlyList<Route> Routes() =>
        [.. world.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<TenantRolesMetadata>() is not null)
            .SelectMany(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Select(m => new Route(m, e.RoutePattern.RawText!,
                e.Metadata.GetMetadata<TenantRolesMetadata>()!.Required, e.Metadata.GetMetadata<WithinProductsMetadata>() is not null)))
            .OrderBy(r => r.Key, StringComparer.Ordinal)];

    /// <summary>SQL that says which rows of the table the limited member may see, written here on its own, not taken from the policies.</summary>
    private string Visible(TableScope t) => t.Table switch
    {
        "products" => $"t.id = '{world.Desk}'",
        "customers" => $"EXISTS (SELECT 1 FROM aftory.installations i WHERE i.customer_id = t.id AND i.product_id = '{world.Desk}')",
        "customer_security_contacts" => $"EXISTS (SELECT 1 FROM aftory.installations i WHERE i.customer_id = t.customer_id AND i.product_id = '{world.Desk}')",
        "vulnerabilities" => string.Join(" OR ", new[] { "findings", "assessments", "campaigns", "cra_cases", "customer_communications", "public_advisories" }
            .Select(x => $"EXISTS (SELECT 1 FROM aftory.{x} x WHERE x.vulnerability_id = t.id AND x.product_id = '{world.Desk}')")),
        "catalog_actions" => $"coalesce(t.product_id, '{world.Desk}') = '{world.Desk}' AND (t.customer_id IS NULL OR EXISTS (SELECT 1 FROM aftory.installations i WHERE i.customer_id = t.customer_id AND i.product_id = '{world.Desk}'))",
        "planning_constraints" => $"EXISTS (SELECT 1 FROM aftory.installations i WHERE (i.customer_id = t.customer_id OR i.id = t.installation_id) AND i.product_id = '{world.Desk}')",
        _ when t.Kind == ProductScopeKind.Unrestricted => "false",
        _ when t.Kind == ProductScopeKind.Shared => "true",
        _ => $"coalesce(t.product_id = '{world.Desk}', false)",
    };

    private async Task<Dictionary<string, string[]>> IdsAsync(bool visible)
    {
        var withId = (await world.SqlAsync("SELECT table_name FROM information_schema.columns WHERE table_schema = 'aftory' AND column_name = 'id' AND data_type = 'uuid'")).ToHashSet();
        var found = new Dictionary<string, string[]>();
        foreach (var t in ProductScopes.Tables.Where(t => withId.Contains(t.Table) && t.Table is not ("catalog_action_revisions" or "vulnerability_identities")))
        {
            found[t.Table] = [.. await world.SqlAsync($"SELECT t.id FROM aftory.{t.Table} t WHERE t.tenant_id = '{world.Tenant}' AND ({Visible(t)}) = {visible} ORDER BY t.id DESC")];
        }

        return found;
    }

    /// <summary>What must not appear in any answer: the hidden records by number and by name.</summary>
    private async Task<(HashSet<string> Ids, string[] Names)> SecretsAsync()
    {
        var hidden = await IdsAsync(visible: false);
        async Task<List<string>> Names(string table, string column) =>
            await world.SqlAsync($"SELECT DISTINCT t.{column} FROM aftory.{table} t WHERE t.tenant_id = '{world.Tenant}' AND NOT ({Visible(ProductScopes.Of(table)!)})");
        string[] names = [.. await Names("products", "name"), .. await Names("customers", "name"), .. await Names("customers", "external_id"),
            .. await Names("installations", "external_id"), .. await Names("releases", "external_id"), .. await Names("vulnerabilities", "identifier"), .. await Names("known_issues", "external_id"),
            .. await Names("campaigns", "title"), .. await Names("fleet_report_schedules", "name"), "zorvik-pit-1", "Visit the Zorvik pit"];
        Assert.Contains("Halvorn Gateway", names);
        Assert.Contains("Zorvik Mining", names);
        Assert.Contains("CVE-2021-44228", names);
        return ([.. hidden.Values.SelectMany(v => v)], names);
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (method != "GET")
        {
            request.Content = body as HttpContent ?? JsonContent.Create(body ?? new { });
            request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        }

        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Every way to fill the parameters; the first dimension is the ids, at most <paramref name="take"/> of a table.</summary>
    private static List<Dictionary<string, string>> Fill(Route route, Dictionary<string, string[]> ids, int take, string[] vulnerabilities)
    {
        List<Dictionary<string, string>> filled = [[]];
        foreach (var p in route.Parameters)
        {
            var values = p == "vulnerabilityId" ? vulnerabilities : WordsOf.TryGetValue(p, out var words) ? words
                : route.Table(p) is { } table ? [.. ids[table].Take(take)] : throw new InvalidOperationException($"{route.Key}: say in this test which table {p} belongs to.");
            filled = [.. filled.SelectMany(f => values.Select(v => new Dictionary<string, string>(f) { [p] = v }))];
        }

        return filled;
    }

    private string[] Queries() =>
    [
        "", $"?productId={world.Gateway}", $"?productId={world.Desk}", "?q=zorvik", "?q=gateway", "?q=halvorn", "?q=CVE", "?includeArchived=true&includeRemoved=true&includeDecommissioned=true&limit=200",
        "?state=new,acknowledged,resolved&limit=200", "?state=matched,candidate,confirmed,dismissed,resolved&limit=200", "?status=all", "?sort=priority", "?filter=all", "?filter=affected",
        "?vulnerabilityId=CVE-2024-21907", "?vulnerabilityId=CVE-2021-44228", "?vulnerabilityId=CVE-2024-43485", $"?vulnerabilityId=CVE-2024-21907&productId={world.Gateway}",
        "?vulnerabilityId=CVE-2024-21907&audience=technical", $"?audience=management&productId={world.Gateway}", "?audience=operator", "?format=html&lang=pl", "?format=csv", "?format=json",
        "?ecosystem=NuGet&name=System.Text.Json", "?ecosystem=NuGet&name=Newtonsoft.Json&allowCustomerContact=true&allowOfflineReports=true", "?ecosystem=Maven&name=org.apache.logging.log4j/log4j-core", "?search=json", "?search=log4j",
        "?allowCustomerContact=true&allowOfflineReports=true", "?limit=100&backlog=true", "?all=true", "?days=90",
    ];

    private static async Task InParallelAsync<T>(IEnumerable<T> items, Func<T, Task> work) =>
        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (item, _) => await work(item));

    /// <summary>PSCP-168: the same for an AI assistant with the key of a limited member, in the wider of the two modes.</summary>
    [Fact]
    public async Task An_assistant_learns_nothing_of_a_hidden_product()
    {
        var (secretIds, secretNames) = await SecretsAsync();
        var (ids, hidden) = (await IdsAsync(visible: true), await IdsAsync(visible: false));
        var access = JsonNode.Parse(await world.Administrator.GetStringAsync(LimitedMemberWorld.U("assistant-access")))!;
        using var put = await world.Administrator.PutAsJsonAsync(LimitedMemberWorld.U("assistant-access"), new { mode = "names_shown", revision = access["revision"]!.GetValue<int>() });
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        using var issue = await world.Limited.PostAsJsonAsync(LimitedMemberWorld.U("api-tokens"), new { name = "Assistant", scope = "assistant" });
        var token = JsonNode.Parse(await issue.Content.ReadAsStringAsync())!["token"]!.GetValue<string>();
        using var assistant = world.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        assistant.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var calls = new List<(string Tool, object Arguments)> { ("what_needs_attention", new { }), ("affected_customers", new { }), ("stale_evidence", new { }), ("fleet_backlog", new { }), ("list_vulnerabilities", new { }) };
        // The words of the hidden records themselves: the answer must not repeat them, so they are left out of the question's echo below.
        calls.AddRange(new[] { "zorvik", "gateway", "halvorn", "CVE", "log4j" }.Select(q => ("find_records", (object)new { text = q })));
        foreach (var of in new[] { ids, hidden })
        {
            calls.AddRange(of["products"].Take(3).SelectMany(p => new (string, object)[]
            {
                ("affected_customers", new { productId = p }), ("stale_evidence", new { productId = p }), ("fleet_backlog", new { productId = p }), ("list_vulnerabilities", new { productId = p }),
                ("release_assessments", new { productId = p, vulnerabilityId = "CVE-2024-21907" }),
            }));
            calls.AddRange(of["customers"].Take(5).Select(c => ("affected_customers", (object)new { customerId = c })));
            calls.AddRange(of["installations"].Take(5).Select(i => ("installation_state", (object)new { installationId = i, vulnerabilityId = "CVE-2024-21907" })));
            calls.AddRange(of["campaigns"].Take(3).Select(c => ("campaign_blockers", (object)new { campaignId = c })));
        }

        Assert.True(calls.Count < 60, "One key asks at most 60 questions a minute.");
        var answered = new HashSet<string>();
        foreach (var (tool, arguments) in calls)
        {
            var (status, body) = await SendAsync(assistant, "POST", "/api/v1/mcp",
                new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments } });
            Assert.Equal(HttpStatusCode.OK, status);
            var result = JsonNode.Parse(body)!["result"]!;
            if (result["isError"] is null)
            {
                answered.Add(tool);
            }

            var text = result["content"]![0]!["text"]!.GetValue<string>();
            Assert.DoesNotContain(AnyId.Matches(text).Select(m => m.Value), secretIds.Contains);
            Assert.DoesNotContain(secretNames, n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
        }

        Assert.Equal(9, answered.Count);
    }

    [Fact]
    public async Task No_answer_names_a_record_of_a_hidden_product()
    {
        var (secretIds, secretNames) = await SecretsAsync();
        var ids = await IdsAsync(visible: true);
        var hidden = await IdsAsync(visible: false);
        var leaks = new ConcurrentBag<string>();
        var answered = new ConcurrentDictionary<string, bool>();
        var asks = new List<(Route Route, string Path)>();
        foreach (var route in Routes().Where(r => r.Method == "GET" && r.WithinProducts))
        {
            foreach (var path in Fill(route, ids, 3, ["CVE-2024-21907", "CVE-2024-0056", "CVE-2021-44228"]).Select(route.Path))
            {
                asks.AddRange(Queries().Select(q => (route, path + q)));
            }

            // The questions and briefs name records in the query.
            foreach (var (name, table) in new[] { ("installationId", "installations"), ("customerId", "customers"), ("campaignId", "campaigns"), ("scheduleId", "fleet_report_schedules"), ("releaseId", "releases"), ("targetReleaseId", "releases") })
            {
                asks.AddRange(Fill(route, ids, 1, ["CVE-2024-21907"]).SelectMany(f => new[] { ids[table].FirstOrDefault(), hidden[table].FirstOrDefault() }.OfType<string>()
                    .SelectMany(id => new[] { $"?{name}={id}", $"?{name}={id}&vulnerabilityId=CVE-2024-21907&limit=200" }).Select(q => (route, route.Path(f) + q))));
            }

            if (route.Template.Contains("{question}", StringComparison.Ordinal) || route.Template.Contains("{subject}", StringComparison.Ordinal))
            {
                foreach (var (kind, table) in new[] { ("campaign_report", "campaign_reports"), ("fleet_report", "fleet_reports"), ("finding_import", "finding_imports") })
                {
                    asks.AddRange(Fill(route, ids, 1, []).SelectMany(f => ids[table].Take(2).Concat(hidden[table].Take(3))
                        .Select(id => (route, $"{route.Path(f)}?audience=technical&reportKind={kind}&reportId={id}"))));
                }
            }
        }

        // Everybody's tokens are the administrator's question, limited or not.
        await InParallelAsync(asks.Distinct().Where(a => !a.Path.EndsWith("/api-tokens?all=true", StringComparison.Ordinal)), async ask =>
        {
            var (status, body) = await SendAsync(world.Limited, "GET", ask.Path);
            if ((int)status >= 500 || status == HttpStatusCode.Forbidden)
            {
                leaks.Add($"{ask.Path}: {(int)status} {body}");
            }

            if (status == HttpStatusCode.OK)
            {
                answered[ask.Route.Key] = true;
            }

            // The files of KEV and EPSS are public lists of vulnerabilities, the same for everybody. What was asked for may come back in a refusal.
            if (ask.Route.Template.Contains("/exploit-data/", StringComparison.Ordinal))
            {
                return;
            }

            var found = AnyId.Matches(body).Select(m => m.Value).FirstOrDefault(i => secretIds.Contains(i) && !ask.Path.Contains(i, StringComparison.Ordinal))
                ?? secretNames.FirstOrDefault(n => body.Contains(n, StringComparison.OrdinalIgnoreCase) && !ask.Path.Contains(n, StringComparison.OrdinalIgnoreCase));
            if (found is not null)
            {
                var at = body.IndexOf(found, StringComparison.OrdinalIgnoreCase);
                leaks.Add($"{ask.Path} shows {found}: …{body[Math.Max(0, at - 120)..Math.Min(body.Length, at + 80)]}…");
            }
        });

        Assert.True(leaks.IsEmpty, $"{leaks.Count} of {asks.Count}:\n" + string.Join("\n", leaks.GroupBy(l => Regex.Replace(l[..Math.Min(l.Length, 200)], @"[0-9a-f-]{36}|\?\S+", "*")).Select(g => g.First()).Order(StringComparer.Ordinal).Take(60)));
        Assert.Equal(Unanswered, Routes().Where(r => r.Method == "GET" && r.WithinProducts && !answered.ContainsKey(r.Key)).Select(r => r.Key));
    }

    /// <summary>These need a file, an issue or a publication the story has none of for Desk. Their refusal is tested below with hidden records.</summary>
    private static readonly string[] Unanswered =
    [
        "GET /ai/tasks/{taskId:guid}", "GET /jira-links/{linkId:guid}/history", "GET /public-advisories/{publicAdvisoryId:guid}/prepared/{kind}",
        "GET /public-advisories/{publicAdvisoryId:guid}/versions/{number:int}/{kind}", "GET /technical-documents/{technicalDocumentId:guid}/file",
        "GET /technical-files/{technicalFileId:guid}/download", "GET /vex-imports/{importId:guid}/document",
    ];

    /// <summary>
    /// The programs for download (PSCP-164, PSCP-165) belong to no organisation, so their paths have no product limit. That is right only as long as the
    /// answer is the same for everybody.
    /// </summary>
    [Fact]
    public async Task The_programs_for_download_are_the_same_for_a_limited_member()
    {
        Directory.CreateDirectory(world.Factory.ToolPath);
        await File.WriteAllTextAsync(Path.Combine(world.Factory.ToolPath, "aftory-measure.exe"), "the tool");
        await File.WriteAllTextAsync(Path.Combine(world.Factory.ToolPath, "aftory-connect.exe"), "the other tool");
        foreach (var path in new[] { "/api/v1/measurement-tools", "/api/v1/measurement-tools/win-x64", "/api/v1/measurement-tools/linux-x64",
                     "/api/v1/connect-tools", "/api/v1/connect-tools/win-x64", "/api/v1/connect-tools/linux-x64" })
        {
            var limited = await SendAsync(world.Limited, "GET", path);
            Assert.Equal(path.EndsWith("linux-x64", StringComparison.Ordinal) ? HttpStatusCode.NotFound : HttpStatusCode.OK, limited.Status);
            if (limited.Status == HttpStatusCode.OK)
            {
                Assert.Equal(limited, await SendAsync(world.Administrator, "GET", path));
            }
        }

        Directory.Delete(world.Factory.ToolPath, recursive: true);
    }

    [Fact]
    public async Task A_hidden_record_answers_like_one_that_never_was_and_nothing_changes()
    {
        var hidden = await IdsAsync(visible: false);
        var random = hidden.ToDictionary(h => h.Key, _ => new[] { Guid.NewGuid().ToString() });
        var before = await FingerprintAsync();
        var wrong = new ConcurrentBag<string>();
        var untested = new SortedSet<string>(StringComparer.Ordinal);
        var asks = new List<(Route Route, string Hidden, string Random, object? Body)>();
        foreach (var route in Routes().Where(r => r.WithinProducts && r.Parameters.Any(p => p.EndsWith("Id", StringComparison.Ordinal) && p != "vulnerabilityId")))
        {
            var first = route.Parameters[0];
            if (ProductScopes.Of(route.Table(first)!)!.Kind == ProductScopeKind.Shared)
            {
                continue;
            }

            var filled = Fill(route, hidden, 3, ["CVE-2024-43485", "CVE-2021-44228"]);
            if (filled.Count == 0)
            {
                untested.Add(route.Key);
            }

            var never = Fill(route, random, 1, ["CVE-2024-43485"])[0];
            foreach (var f in filled)
            {
                foreach (var body in route.Method == "GET" ? new object?[] { null } : Bodies(route))
                {
                    foreach (var q in route.Method == "GET" ? ["", "?vulnerabilityId=CVE-2024-43485"] : new[] { "" })
                    {
                        asks.Add((route, route.Path(f) + q, route.Path(f.ToDictionary(x => x.Key, x => never.TryGetValue(x.Key, out var n) && AnyId.IsMatch(x.Value) ? n : x.Value)) + q, body));
                    }
                }
            }
        }

        foreach (var ask in asks)
        {
            var real = await SendAsync(world.Limited, ask.Route.Method, ask.Hidden, ask.Body);
            var none = await SendAsync(world.Limited, ask.Route.Method, ask.Random, ask.Body);
            if (real.Status != none.Status || Plain(real.Body) != Plain(none.Body) || (int)real.Status is < 400 or >= 500)
            {
                wrong.Add($"{ask.Route.Method} {ask.Hidden}: {(int)real.Status} {real.Body} | never was: {(int)none.Status} {none.Body}");
            }
        }

        Assert.True(wrong.IsEmpty, $"{wrong.Count} of {asks.Count}:\n" + string.Join("\n", wrong.Order(StringComparer.Ordinal).Take(40)));
        Assert.Empty(untested);
        Assert.Equal(before, await FingerprintAsync());
    }

    private static string Plain(string body) => Regex.Replace(AnyId.Replace(body, "*"), "\"(correlationId|traceId)\":\"[^\"]*\"", "");

    /// <summary>An empty body, and one the path would take, so that the refusal is about the record and not about the body.</summary>
    private static object[] Bodies(Route route) => route.Key switch
    {
        "PATCH /products/{productId:guid}" => [new { name = "Taken over" }],
        "PATCH /installations/{installationId:guid}" => [new { processOwnerRef = "somebody" }],
        "PATCH /nodes/{nodeId:guid}" => [new { role = "other" }],
        "PATCH /campaigns/{campaignId:guid}" => [new { title = "Taken over" }],
        "PATCH /campaign-tasks/{taskId:guid}" => [new { status = "in_progress" }],
        "POST /security-alerts/{alertId:guid}/acknowledge" => [new { takeOwnership = true }],
        "POST /security-alerts/{alertId:guid}/resolve" => [new { note = "Nothing to see." }],
        "POST /advisory-matches/{matchId:guid}/review" => [new { decision = "dismiss", note = "Not ours.", advisoryRevision = 1 }],
        "PUT /releases/{releaseId:guid}/assessments/{vulnerabilityId}" => [new { outcome = "not_affected", reason = "Nothing to see.", evidenceRefs = new[] { "HAL-1" } }],
        "POST /customer-notices/{noticeId:guid}/approve" => [new { }, new { revision = 1 }],
        _ => [new { }, new { reason = "Nothing to see here." }],
    };

    /// <summary>Everything outside the limit, row by row. The log of refusals grows and is left out.</summary>
    private async Task<Dictionary<string, string>> FingerprintAsync()
    {
        var all = new Dictionary<string, string>();
        foreach (var t in ProductScopes.Tables.Where(t => t.Kind != ProductScopeKind.Shared && t.Table is not ("audit_events" or "catalog_action_revisions" or "vulnerability_identities")))
        {
            all[t.Table] = (await world.SqlAsync($"SELECT count(*) || ':' || coalesce(md5(string_agg(md5(t::text), '' ORDER BY md5(t::text))), '') FROM aftory.{t.Table} t WHERE t.tenant_id = '{world.Tenant}' AND NOT ({Visible(t)})")).Single();
        }

        return all;
    }

    [Fact]
    public async Task A_new_record_cannot_be_put_into_a_hidden_product_or_refer_to_one()
    {
        var hidden = await IdsAsync(visible: false);
        var before = await FingerprintAsync();
        var zorvik = hidden["customers"].Single();
        var installation = hidden["installations"][0];
        var release = hidden["releases"][0];
        var visible = await IdsAsync(visible: true);
        (string Path, object Body)[] attempts =
        [
            ("campaigns", new { productId = world.Gateway, vulnerabilityId = "CVE-2024-21907", title = "Mine", ownerRef = "me" }),
            ("campaigns", new { productId = world.Desk, vulnerabilityId = "CVE-2024-21907", title = "Mine", ownerRef = "me", targetReleaseId = release }),
            ("campaigns", new { productId = world.Desk, vulnerabilityId = "CVE-2024-43485", title = "Mine", ownerRef = "me" }),
            ("cra-cases", new { vulnerabilityId = "CVE-2021-44228", productId = world.Gateway, awareAt = DateTimeOffset.UtcNow, awarenessSource = "internal_monitoring", kind = "vulnerability" }),
            ("customer-notices", new { productId = world.Gateway, vulnerabilityId = "CVE-2024-43485" }),
            ("installations", new { externalId = "mine-1", customerId = zorvik, productId = world.Desk, environment = "production" }),
            ("installations", new { externalId = "mine-2", customerId = visible["customers"][0], productId = world.Gateway, environment = "production" }),
            ("fleet-reports", new { }),
            ("fleet-reports", new { productId = world.Gateway }),
            ("fleet-reports", new { customerId = zorvik }),
            ("fleet-reports", new { productId = world.Desk, customerId = zorvik }),
            ("fleet-report-schedules", new { name = "Mine", cadence = "daily", timeOfDay = "07:00", timeZone = "UTC" }),
            ("fleet-report-schedules", new { name = "Mine", productId = world.Gateway, cadence = "daily", timeOfDay = "07:00", timeZone = "UTC" }),
            ("planning-constraints", new { kind = "no_customer_contact", customerId = zorvik, reason = "Mine." }),
            ("planning-constraints", new { kind = "no_customer_contact", customerId = visible["customers"][0], reason = "It would hold for every product of the customer." }),
            ("planning-constraints", new { kind = "no_customer_contact", installationId = installation, reason = "Mine." }),
            ("actions", new { name = "Mine", type = "customer_report", ownerRef = "me", resolutions = new[] { "measure_runtime" }, costMode = "once", expectedMinutes = 5 }),
            ("actions", new { name = "Mine", type = "customer_report", ownerRef = "me", resolutions = new[] { "measure_runtime" }, costMode = "once", expectedMinutes = 5, productId = world.Gateway }),
            ("actions", new { name = "Mine", type = "customer_report", ownerRef = "me", resolutions = new[] { "measure_runtime" }, costMode = "once", expectedMinutes = 5, productId = world.Desk, customerId = zorvik }),
            ($"campaigns/{visible["campaigns"][0]}/tasks", new { type = "contact", title = "Mine", installationId = installation, ownerRef = "me" }),
            ($"campaigns/{visible["campaigns"][0]}/exceptions", new { installationId = installation, reason = "Mine for a good reason.", expiresAt = DateTimeOffset.UtcNow.AddDays(5) }),
            ($"campaigns/{visible["campaigns"][0]}/scope/include", new { installationIds = new[] { installation }, reason = "Mine.", scopeRevision = 1 }),
            ("products", new { externalId = "mine", name = "Mine" }),
            ("customers", new { externalId = "mine", name = "Mine" }),
        ];
        var taken = new List<string>();
        foreach (var (path, body) in attempts)
        {
            var (status, answer) = await SendAsync(world.Limited, "POST", "/api/v1/" + path, body);
            if ((int)status is < 400 or >= 500)
            {
                taken.Add($"{path} {JsonSerializer.Serialize(body)}: {(int)status} {answer}");
            }
        }

        Assert.True(taken.Count == 0, string.Join("\n", taken));
        Assert.Equal(before, await FingerprintAsync());
        Assert.Empty(await world.SqlAsync($"SELECT name FROM aftory.catalog_actions WHERE tenant_id = '{world.Tenant}' AND name = 'Mine'"));
    }

    [Fact]
    public async Task What_belongs_to_the_whole_organisation_is_closed()
    {
        var limited = world.Limited;
        var open = new List<string>();
        foreach (var route in Routes().Where(r => !r.WithinProducts))
        {
            var path = Parameter.Replace(route.Template, m => m.Groups[1].Value == "vulnerabilityId" ? "CVE-2024-21907" : Guid.NewGuid().ToString());
            var (status, _) = await SendAsync(limited, route.Method, path);
            if (status != HttpStatusCode.Forbidden)
            {
                open.Add($"{route.Key}: {(int)status}");
            }
        }

        Assert.Empty(open);
    }

    [Fact]
    public async Task The_member_still_does_their_work_in_their_product()
    {
        async Task<JsonNode> Get(HttpClient client, string path)
        {
            var (status, body) = await SendAsync(client, "GET", "/api/v1/" + path);
            Assert.True(status == HttpStatusCode.OK, $"{path}: {(int)status} {body}");
            return JsonNode.Parse(body)!;
        }

        var everything = await Get(world.Administrator, "campaigns");
        var mine = await Get(world.Limited, "campaigns");
        Assert.Equal(7, everything["items"]!.AsArray().Count);
        Assert.Equal(4, mine["items"]!.AsArray().Count);
        Assert.Equal(["Halvorn Desk"], (await Get(world.Limited, "products"))["items"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()));

        // The same campaign answers the same to both, so nothing in it was quietly left out.
        var campaign = mine["items"]![0]!["campaign"]!["id"]!.GetValue<string>();
        static string Totals(JsonNode n) => Regex.Replace(n["totals"]!.ToJsonString(), "\"evaluatedAt\":\"[^\"]*\"", "");
        Assert.Equal(Totals(await Get(world.Administrator, $"campaigns/{campaign}")), Totals(await Get(world.Limited, $"campaigns/{campaign}")));

        var overview = await Get(world.Limited, "overview");
        Assert.Null(overview["sources"]);
        Assert.Null(overview["jobs"]);
        Assert.NotNull((await Get(world.Administrator, "overview"))["sources"]);
        Assert.Null((await Get(world.Limited, "waiting"))["reports"]);

        // Work within the limit: an installation of their product, whose history starts with its creation.
        var customer = (await world.SqlAsync($"SELECT customer_id FROM aftory.installations WHERE product_id = '{world.Desk}' LIMIT 1")).Single();
        var added = await SendAsync(world.Limited, "POST", "/api/v1/installations", new { externalId = "marta-desk", customerId = customer, productId = world.Desk, environment = "production" });
        Assert.True(added.Status == HttpStatusCode.Created, added.Body);
        var installation = JsonNode.Parse(added.Body)!["id"]!.GetValue<string>();
        var node = await SendAsync(world.Limited, "POST", $"/api/v1/installations/{installation}/nodes", new { externalId = "marta-desk-1", nodeType = "server" });
        Assert.True(node.Status == HttpStatusCode.Created, node.Body);
        Assert.Equal([$"{world.Desk}"], await world.SqlAsync($"SELECT DISTINCT product_id FROM aftory.installed_base_events WHERE installation_id = '{installation}'"));

        // A vulnerability that so far only another product had may be assessed for theirs, and is then theirs to see.
        var release = (await world.SqlAsync($"SELECT id FROM aftory.releases WHERE external_id = 'desk-4.2.1' AND tenant_id = '{world.Tenant}'")).Single();
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(world.Limited, "GET", "/api/v1/vulnerabilities/CVE-2022-42889/identity")).Status);
        var assessed = await SendAsync(world.Limited, "PUT", $"/api/v1/releases/{release}/assessments/CVE-2022-42889",
            new { outcome = "not_affected", reason = "The library is not part of Halvorn Desk.", evidenceRefs = new[] { "HAL-500" } });
        Assert.True((int)assessed.Status is 200 or 201, assessed.Body);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(world.Limited, "GET", "/api/v1/vulnerabilities/CVE-2022-42889/identity")).Status);
        Assert.Equal(["1"], await world.SqlAsync($"SELECT count(*) FROM aftory.vulnerabilities WHERE tenant_id = '{world.Tenant}' AND identifier = 'CVE-2022-42889'"));
    }

    [Fact]
    public async Task Upgrading_a_database_in_use_gives_every_row_its_product()
    {
        var owner = new NpgsqlConnectionStringBuilder(world.Factory.ConnectionString) { Database = LimitedMemberWorld.UpgradeDatabase }.ConnectionString;
        await using var db = new AftoryDbContext(new DbContextOptionsBuilder<AftoryDbContext>().UseNpgsql(owner, n => n.MigrationsHistoryTable("__ef_migrations_history", AftoryDbContext.Schema)).Options);
        async Task<List<string>> Products()
        {
            var rows = new List<string>();
            foreach (var t in ProductScopes.Tables.Where(t => t.Kind == ProductScopeKind.Inherited))
            {
                // The row without the product, so that a row changed on the way shows too. What is loaded where is worked out
                // again from the observations (PSCP-166): the same facts under new ids.
                var id = t.Table is "loaded_files" or "process_watches" ? " - 'id'" : "";
                var sql = $"SELECT '{t.Table} ' || coalesce(product_id::text, 'none') || ' ' || md5((to_jsonb(t) - 'product_id'{id})::text) AS \"Value\" FROM aftory.{t.Table} t";
                rows.AddRange(await db.Database.SqlQueryRaw<string>(sql).ToListAsync());
            }

            rows.Sort(StringComparer.Ordinal);
            return rows;
        }

        // The version before the scopes knew no campaign about a known issue, so going back to it is refused while one exists
        // (T-KI-08). Here the way back is only a means to get old rows: those campaigns go first.
        await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync("20261226130327_InvitedPeopleAndMailboxes"));
        // The refusal came after younger migrations had gone; each is a step of its own.
        await db.GetService<IMigrator>().MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("""
            DO $$ DECLARE t text; BEGIN
                SET LOCAL session_replication_role = replica;
                FOR t IN SELECT c.table_name FROM information_schema.columns c JOIN information_schema.tables b USING (table_schema, table_name)
                    WHERE c.table_schema = 'aftory' AND c.column_name = 'campaign_id' AND b.table_type = 'BASE TABLE' LOOP
                    EXECUTE format('DELETE FROM aftory.%I WHERE campaign_id IN (SELECT id FROM aftory.campaigns WHERE known_issue_id IS NOT NULL)', t);
                END LOOP;
                DELETE FROM aftory.campaigns WHERE known_issue_id IS NOT NULL;
            END $$;
            """);
        var before = await Products();
        Assert.True(before.Select(r => r.Split(' ')[0]).Distinct().Count() > 25, "the story fills too few tables to prove anything");
        Assert.Contains(before, r => r.Contains(world.Gateway.ToString(), StringComparison.Ordinal));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261226130327_InvitedPeopleAndMailboxes");
        Assert.Empty(await db.Database.SqlQueryRaw<string>("SELECT policyname::text AS \"Value\" FROM pg_policies WHERE policyname = 'product_scope'").ToListAsync());
        var tables = await db.Database.SqlQueryRaw<string>("SELECT table_name::text AS \"Value\" FROM information_schema.tables WHERE table_schema = 'aftory'").ToListAsync();
        await migrator.MigrateAsync();
        // Tables younger than the scopes come back empty; they never had a row without its product.
        var younger = before.Select(r => r.Split(' ')[0]).Distinct().Where(t => !tables.Contains(t) && t is not ("loaded_files" or "process_watches")).ToList();
        Assert.All(younger, t => Assert.Matches("^(known_issue|environment_fact|upgrade_|installation_link|patch_)", t));
        Assert.Equal(before.Where(r => !younger.Contains(r.Split(' ')[0])), await Products());
    }
}
