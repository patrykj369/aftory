// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-111: events that the collector for C and C++ sent on a real Windows 11, given to a real Aftory. They were recorded
/// with lab/native-windows/record.mjs; expectations were written first: lab/EXPECTED.md, "Collector SDK dla C i C++ na
/// Windows". Only their dates are moved, all by the same time, so that the evidence is not out of date.
/// </summary>
public class WindowsCollectorTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Old = "lab-windows-w101";
    private const string New = "lab-windows-w102";

    private static readonly string[] Dates = ["observedAt", "processStartedAt"];

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task What_the_collector_saw_on_Windows_is_recognised_as_written_in_EXPECTED()
    {
        var user = await factory.UserAsync("admin");
        await factory.TenantAsync(user);
        var admin = await factory.SessionAsync(user);
        var product = await CreateAsync(admin, "/api/v1/products", new { externalId = "lab-windows", name = "Windows lab app" });
        foreach (var release in new[] { Old, New })
        {
            await CreateAsync(admin, $"/api/v1/products/{product}/releases", JsonNode.Parse(Fixture("releases", release))!);
        }

        var customer = await CreateAsync(admin, "/api/v1/customers", new { externalId = "lab-windows-customer", name = "Windows customer" });
        var installation = await CreateAsync(admin, "/api/v1/installations",
            new { externalId = "lab-windows-prod", customerId = customer, productId = product, environment = "production" });
        await CreateAsync(admin, $"/api/v1/installations/{installation}/nodes", new { externalId = "w1", nodeType = "server" });
        var source = (await Json(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Windows collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created))["source"]!["id"]!.GetValue<Guid>();
        await Json(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await Json(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Json(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created))["token"]!.GetValue<string>();
        await AllowMethodAsync(admin);
        using var collector = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        string[] steps = ["1-start", "2-heartbeat", "3-library-replaced", "4-restart", "5-start", "6-directory-replaced", "7-restart"];
        var events = steps.Select(s => JsonNode.Parse(Fixture("events", s))!.AsObject()).ToList();
        var shift = DateTimeOffset.UtcNow.AddMinutes(-1) - Date(events[^1], "observedAt");
        foreach (var e in events)
        {
            foreach (var name in Dates)
            {
                e[name] = (Date(e, name) + shift).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            }

            using var content = new StringContent(e.ToJsonString(), Encoding.UTF8, "application/json");
            var receipt = await Json(await collector.PostAsync(U("/api/v1/ingest/events"), content), HttpStatusCode.Accepted);
            Assert.Equal("accepted", receipt["validation"]!.GetValue<string>());
        }

        Assert.Equal(events[0]["processStartedAt"]!.GetValue<string>(), events[1]["processStartedAt"]!.GetValue<string>());
        Assert.NotEqual(events[0]["eventId"]!.GetValue<string>(), events[1]["eventId"]!.GetValue<string>());

        var seen = (await Json(await admin.GetAsync(U($"/api/v1/sources/{source}/observations?limit=100"))))["items"]!.AsArray()
            .ToDictionary(o => o!["eventId"]!.GetValue<string>(), o => o!["recognition"]!);
        var actual = steps.Zip(events, (step, e) => $"{step}: {Describe(seen[e["eventId"]!.GetValue<string>()])}");
        Assert.Equal(
        [
            $"1-start: verified_observation {Old} []",
            $"2-heartbeat: verified_observation {Old} []",
            $"3-library-replaced: review_required {Old} [conformance.dll]",
            $"4-restart: verified_observation {New} []",
            $"5-start: verified_observation {Old} []",
            $"6-directory-replaced: review_required {Old} [conformance.dll]",
            $"7-restart: verified_observation {New} []",
        ], actual);
    }

    private static string Describe(JsonNode r) =>
        $"{r["quality"]} {r["releaseExternalId"]} [{string.Join(",", r["flaggedArtifacts"]!.AsArray().Select(a => a!.GetValue<string>()))}]";

    private static DateTimeOffset Date(JsonObject e, string name) => DateTimeOffset.Parse(e[name]!.GetValue<string>(), CultureInfo.InvariantCulture);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"windows-{dir}", $"{name}.json"));

    private static async Task AllowMethodAsync(HttpClient admin)
    {
        var policy = await admin.GetAsync(U("/api/v1/evidence-policy"));
        var current = (await Json(policy))["current"]!;
        using var put = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/evidence-policy"));
        put.Content = JsonContent.Create(new
        {
            runtimeValidityHours = current["runtimeValidityHours"]!.GetValue<int>(),
            futureToleranceSeconds = current["futureToleranceSeconds"]!.GetValue<int>(),
            conflictWindowMinutes = current["conflictWindowMinutes"]!.GetValue<int>(),
            runtimeMethods = current["runtimeMethods"]!.AsArray().Select(m => m!.GetValue<string>()).Append("collector-sdk-native-v1").ToArray(),
            note = "The collector for C and C++ is allowed for this organisation.",
        });
        put.Headers.IfMatch.Add(policy.Headers.ETag!);
        await Json(await admin.SendAsync(put));
    }

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<Guid> CreateAsync(HttpClient client, string path, object body) =>
        (await Json(await client.PostAsJsonAsync(U(path), body), HttpStatusCode.Created))["id"]!.GetValue<Guid>();

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return JsonNode.Parse(body)!;
    }
}
