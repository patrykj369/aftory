// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// T-SEC-05 over every path (PSCP-050): each route that takes a body is sent broken JSON, JSON nested far past any
/// sensible depth, a body of the wrong type and a value of the wrong type. Every one of them is refused as a client
/// error; none ends in a server error, which would mean input reached code that did not expect it. CSV formulas,
/// HTML escaping and size limits of the import routes have their own tests next to each module.
/// </summary>
public class MaliciousInputTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static readonly string Nested = new string('[', 5000) + new string(']', 5000);

    private static IEnumerable<(string Name, Func<HttpContent> Body)> Bodies() =>
    [
        ("broken JSON", () => new StringContent("{\"name\": \"x\", ", Encoding.UTF8, "application/json")),
        ("nested 5000 deep", () => new StringContent(Nested, Encoding.UTF8, "application/json")),
        ("nested object", () => new StringContent(string.Concat(Enumerable.Repeat("{\"a\":", 5000)) + "1" + new string('}', 5000), Encoding.UTF8, "application/json")),
        ("wrong types", () => new StringContent("""{"name": {"$where": "1"}, "roles": 7, "externalId": ["<script>"], "id": "../../etc/passwd"}""", Encoding.UTF8, "application/json")),
        ("form instead of JSON", () => new StringContent("name=x&roles=admin", Encoding.UTF8, "application/x-www-form-urlencoded")),
        ("NUL bytes", () => new StringContent("{\"name\": \"a\\u0000b\", \"reason\": \"\\u0000\"}", Encoding.UTF8, "application/json")),
        ("half of a character", () => new StringContent("{\"name\": \"a\\ud800b\", \"reason\": \"\\ud800\"}", Encoding.UTF8, "application/json")),
        ("nothing", () => new StringContent("", Encoding.UTF8, "application/json")),
    ];

    [Fact]
    public async Task No_body_on_any_route_ends_in_a_server_error()
    {
        var adminUser = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var source = (await (await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "pipeline", type = "pipeline", allowedKinds = new[] { "pipeline" } })).Content.ReadFromJsonAsync<JsonNode>())!["source"]!["id"]!.GetValue<Guid>();
        var token = (await (await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null)).Content.ReadFromJsonAsync<JsonNode>())!["token"]!.GetValue<string>();
        var bearer = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.NotEqual(Guid.Empty, tenant);

        var routes = RouteSecurityTests.Routes(factory.Services).Where(r => r.Writes && r.Access != "anonymous").ToList();
        Assert.True(routes.Count > 60, $"Only {routes.Count} write routes found.");
        var failures = new List<string>();
        foreach (var route in routes)
        {
            foreach (var (name, body) in Bodies())
            {
                using var request = new HttpRequestMessage(new HttpMethod(route.Method), U(route.Path())) { Content = body() };
                request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"1\""));
                using var response = await (route.Access == "source" ? bearer : admin).SendAsync(request);
                if ((int)response.StatusCode >= 500)
                {
                    failures.Add($"{route.Key} with {name} -> {(int)response.StatusCode}");
                }
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public async Task Html_and_script_in_names_come_back_as_plain_json_text()
    {
        var adminUser = await factory.UserAsync("admin");
        await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        const string Name = "<script>alert(1)</script><img src=x onerror=alert(2)>";

        var created = await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "xss-app", name = Name });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("application/json", created.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", string.Join(",", created.Headers.TryGetValues("X-Content-Type-Options", out var v) ? v : []));
        Assert.Equal(Name, (await created.Content.ReadFromJsonAsync<JsonNode>())!["name"]!.GetValue<string>());
    }

    /// <summary>PSCP-194: a zero character in a search or a filter, and an empty entry in a list, are the caller's mistake.</summary>
    [Fact]
    public async Task Zero_characters_in_an_address_and_empty_entries_in_a_list_are_refused()
    {
        var adminUser = await factory.UserAsync("admin");
        await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);

        foreach (var path in new[] { "/api/v1/customers?q=a%00b", "/api/v1/products?q=%00", "/api/v1/vulnerabilities?q=%00" })
        {
            Assert.NotEqual(HttpStatusCode.InternalServerError, (await admin.GetAsync(U(path))).StatusCode);
        }

        var name = await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "nul", name = "a\0b" });
        Assert.Equal(HttpStatusCode.BadRequest, name.StatusCode);
        var nobody = await admin.PostAsync(U("/api/v1/alert-rules"),
            new StringContent("""{"name":"x","channels":["in_app",null],"escalation":[null]}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, nobody.StatusCode);
    }

    [Fact]
    public async Task A_form_that_breaks_off_is_refused()
    {
        var adminUser = await factory.UserAsync("admin");
        await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var body = new StringContent("--b\r\nContent-Disposition: form-data; name=\"file\"", Encoding.UTF8);
        body.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/form-data; boundary=b");

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(U("/api/v1/installation-imports"), body)).StatusCode);
    }
}
