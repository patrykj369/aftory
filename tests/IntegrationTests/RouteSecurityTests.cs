// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Aftory.Api.Auth;
using Aftory.Domain.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-050, the review of every path: the routes are read from the running application, not from a list, so a new route
/// is covered the day it is added. Each route has exactly one kind of access, the matrix in docs/47 is the code's, and
/// anonymous callers, missing CSRF tokens, roles outside a route's set and source credentials on user routes are refused
/// on every route (T-SEC-01, T-SEC-02, T-SEC-07).
/// </summary>
public class RouteSecurityTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    /// <summary>
    /// Routes anyone may call: login starts the OIDC flow, logout only ends one's own session, system info is tenant-free.
    /// The public report form (PSCP-099, docs/81 §4) answers 404 unless the operator and the organisation both open it.
    /// </summary>
    private static readonly string[] Anonymous = ["GET /api/v1/auth/login", "POST /api/v1/auth/logout", "GET /api/v1/system/info",
        // Local accounts (PSCP-155): what the sign-in page offers, and proving who one is with a password, invitation or one-time link.
        "GET /api/v1/auth/methods", "POST /api/v1/auth/password/sign-in", "POST /api/v1/auth/invitation", "POST /api/v1/auth/password/register", "POST /api/v1/auth/password/reset",
        "GET /api/v1/public/vulnerability-form/{formKey}", "POST /api/v1/public/vulnerability-form/{formKey}"];

    /// <summary>
    /// Routes for a signed-in person before any tenant is chosen: the CSRF token, one's own memberships, accepting an
    /// invitation, the instance's version and release notes (PSCP-081) and its programs for download (PSCP-164, PSCP-165), neither with tenant data.
    /// </summary>
    private static readonly string[] SessionOnly = ["GET /api/v1/auth/csrf", "GET /api/v1/me", "GET /api/v1/system/release-notes",
        // aftory-measure (PSCP-164) and aftory-connect (PSCP-165) of this build: the same files for everybody, no tenant data.
        "GET /api/v1/measurement-tools", "GET /api/v1/measurement-tools/{platform}", "GET /api/v1/connect-tools", "GET /api/v1/connect-tools/{platform}",
        "POST /api/v1/invitations/accept", "POST /api/v1/me/domain", "POST /api/v1/me/password", "POST /api/v1/system/release-notes/seen",
        // A person's own alert addresses (PSCP-091), the same in every organisation they belong to.
        "GET /api/v1/me/alert-contacts", "PUT /api/v1/me/alert-contacts/{channel}", "POST /api/v1/me/alert-contacts/{channel}/confirm",
        "POST /api/v1/me/alert-contacts/{channel}/test", "DELETE /api/v1/me/alert-contacts/{channel}"];


    internal sealed record Route(string Method, string Template, string Access, Role Roles, bool Token = false, bool WithinProducts = false, bool Assistant = false)
    {
        public string Key => $"{Method} {Template}";

        public bool Writes => Method is not "GET";

        /// <summary>A concrete path: every parameter filled with a value that names nothing.</summary>
        public string Path(Func<string, string, string>? value = null) =>
            System.Text.RegularExpressions.Regex.Replace(Template, @"\{(\w+)(:\w+)?\}", m =>
                value?.Invoke(Template, m.Groups[1].Value) ?? Placeholder(m.Groups[1].Value, m.Groups[2].Value));

        private static string Placeholder(string name, string constraint) => constraint == ":guid" ? Guid.NewGuid().ToString() : constraint == ":int" ? "1" : name switch
        {
            "file" => "installations.csv",
            "vulnerabilityId" => "CVE-2026-0001",
            _ => "no-such-" + name.ToLowerInvariant(),
        };
    }

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    internal static IReadOnlyList<Route> Routes(IServiceProvider services) =>
        [.. services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/v1/", StringComparison.Ordinal) == true)
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m =>
            {
                var roles = e.Metadata.GetMetadata<TenantRolesMetadata>()?.Required ?? Role.None;
                var access = roles != Role.None ? "tenant"
                    : e.Metadata.GetMetadata<SourceAccessMetadata>() is not null ? "source"
                    : e.Metadata.GetMetadata<IAllowAnonymous>() is null && e.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0 ? "session"
                    : "anonymous";
                return new Route(m, e.RoutePattern.RawText!, access, roles, ApiTokenScopes.Reachable(m, e), e.Metadata.GetMetadata<WithinProductsMetadata>() is not null,
                    e.Metadata.GetMetadata<AssistantRouteMetadata>() is not null);
            }))
            .OrderBy(r => r.Template, StringComparer.Ordinal).ThenBy(r => r.Method, StringComparer.Ordinal)];

    private static string RoleNames(Role roles) => roles == Roles.All ? "all roles" : string.Join(", ", Roles.Names(roles));

    internal static string Matrix(IReadOnlyList<Route> routes)
    {
        var md = new StringBuilder();
        md.Append("| Metoda | Ścieżka | Dostęp | Ograniczony do produktów | Token API |\n|---|---|---|---|---|\n");
        foreach (var r in routes)
        {
            var access = r.Access switch
            {
                "tenant" => RoleNames(r.Roles),
                "source" => "poświadczenie źródła (Bearer)",
                "session" => "sesja, bez tenanta",
                _ => "anonimowo",
            };
            md.Append(System.Globalization.CultureInfo.InvariantCulture, $"| {r.Method} | `{r.Template}` | {access} | {(r.Access != "tenant" ? "—" : r.WithinProducts ? "w swoich produktach" : "nie")} | {(r.Token ? "odczyt" : r.Assistant ? "asystent AI" : "—")} |\n");
        }

        return md.ToString();
    }

    internal static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Aftory.slnx")))
        {
            dir = dir.Parent;
        }

        return System.IO.Path.Combine([dir?.FullName ?? throw new InvalidOperationException("Repository root not found."), .. parts]);
    }

    /// <summary>
    /// Compares a generated section of docs/47 (between <c>&lt;!-- name:begin --&gt;</c> and <c>&lt;!-- name:end --&gt;</c>) with what the code says.
    /// With AFTORY_WRITE_DOCS=1 it rewrites the section instead, so the change shows up in review.
    /// </summary>
    internal static void AssertGeneratedSection(string name, string expected)
    {
        var doc = RepoFile("docs", "47_THREAT_MODEL.md");
        var text = File.ReadAllText(doc);
        var beginMarker = $"<!-- {name}:begin -->";
        var begin = text.IndexOf(beginMarker, StringComparison.Ordinal);
        var end = text.IndexOf($"<!-- {name}:end -->", StringComparison.Ordinal);
        Assert.True(begin >= 0 && end > begin, $"docs/47 has no {name} markers.");
        var current = text[(begin + beginMarker.Length)..end].Trim('\n') + "\n";
        if (current != expected && Environment.GetEnvironmentVariable("AFTORY_WRITE_DOCS") == "1")
        {
            File.WriteAllText(doc, text[..(begin + beginMarker.Length)] + "\n" + expected + text[end..]);
            return;
        }

        Assert.True(current == expected, $"The {name} section of docs/47 differs from the code. Run the test with AFTORY_WRITE_DOCS=1 and review the diff.");
    }

    [Fact]
    public void Every_route_has_one_kind_of_access_and_the_matrix_in_docs_47_is_the_codes()
    {
        var routes = Routes(factory.Services);

        Assert.True(routes.Count > 140, $"Only {routes.Count} routes found.");
        Assert.Equal(Anonymous.Order(), routes.Where(r => r.Access == "anonymous").Select(r => r.Key).Order());
        Assert.Equal(SessionOnly.Order(), routes.Where(r => r.Access == "session").Select(r => r.Key).Order());
        Assert.All(routes.Where(r => r.Access == "source"), r => Assert.Matches("^(GET|POST) /api/v1/(ingest|integration)/", r.Key));

        AssertGeneratedSection("route-matrix", Matrix(routes));
    }

    private static HttpRequestMessage Request(Route route, string? path = null)
    {
        var request = new HttpRequestMessage(new HttpMethod(route.Method), new Uri(path ?? route.Path(), UriKind.Relative));
        if (route.Writes)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        }

        return request;
    }

    private static async Task<List<string>> UnexpectedAsync(HttpClient client, IEnumerable<Route> routes, params HttpStatusCode[] allowed)
    {
        var unexpected = new List<string>();
        foreach (var route in routes)
        {
            using var request = Request(route);
            using var response = await client.SendAsync(request);
            if (!allowed.Contains(response.StatusCode))
            {
                unexpected.Add($"{route.Key}: {(int)response.StatusCode}");
            }
        }

        return unexpected;
    }

    [Fact]
    public async Task Anonymous_callers_reach_no_tenant_session_or_source_route()
    {
        var client = factory.CreateBrowserClient();

        var routes = Routes(factory.Services);
        var unexpected = await UnexpectedAsync(client, routes.Where(r => r.Access is not "anonymous"), HttpStatusCode.Unauthorized);

        Assert.Empty(unexpected);
    }

    [Fact]
    public async Task A_session_write_without_the_csrf_token_is_refused_on_every_route()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var client = factory.CreateBrowserClient();
        (await client.GetAsync(new Uri($"{PostgresApiFactory.TestSignInPath}?userId={admin}", UriKind.Relative))).EnsureSuccessStatusCode();

        // Logout is anonymous by design, but with a session cookie it is a write and needs the token too.
        var unexpected = await UnexpectedAsync(client, Routes(factory.Services).Where(r => r.Writes && r.Access is not "source"), HttpStatusCode.Forbidden);

        Assert.Empty(unexpected);
    }

    [Theory]
    [InlineData(Role.Viewer)]
    [InlineData(Role.Operator)]
    [InlineData(Role.SecurityManager)]
    public async Task A_role_outside_a_routes_set_is_refused_on_every_route(Role role)
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var user = await factory.UserAsync(role.ToString().ToLowerInvariant());
        await factory.AddMemberAsync(tenant, user, role);
        var client = await factory.SessionAsync(user);

        var unexpected = await UnexpectedAsync(client, Routes(factory.Services).Where(r => r.Access == "tenant" && (r.Roles & role) == 0), HttpStatusCode.Forbidden);

        Assert.Empty(unexpected);
    }

    [Fact]
    public async Task A_source_credential_opens_no_user_route_and_a_session_opens_no_source_route()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var session = await factory.SessionAsync(admin);
        var source = (await (await session.PostAsJsonAsync(new Uri("/api/v1/sources", UriKind.Relative),
            new { name = "Route review", type = "collector", allowedKinds = new[] { "runtime" } })).Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>())!;
        var id = source["source"]!["id"]!.GetValue<Guid>();
        await session.PostAsync(new Uri($"/api/v1/sources/{id}/activate", UriKind.Relative), null);
        var issued = (await (await session.PostAsync(new Uri($"/api/v1/sources/{id}/credentials", UriKind.Relative), null)).Content
            .ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>())!;
        var bearer = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued["token"]!.GetValue<string>());
        var routes = Routes(factory.Services);

        var userRoutes = await UnexpectedAsync(bearer, routes.Where(r => r.Access is "tenant" or "session"), HttpStatusCode.Unauthorized);
        var sourceRoutes = await UnexpectedAsync(session, routes.Where(r => r.Access == "source"), HttpStatusCode.Unauthorized);

        Assert.Empty(userRoutes);
        Assert.Empty(sourceRoutes);
    }

    [Fact]
    public async Task A_personal_api_token_reads_and_nothing_else()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var session = await factory.SessionAsync(admin);
        var issued = (await (await session.PostAsJsonAsync(new Uri("/api/v1/api-tokens", UriKind.Relative), new { name = "Route review" }))
            .Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>())!;
        var bearer = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued["token"]!.GetValue<string>());
        var routes = Routes(factory.Services);

        // Token routes are only GETs of the organisation, never the token routes themselves.
        Assert.All(routes.Where(r => r.Token), r => Assert.True(r.Method == "GET" && r.Access == "tenant" && !r.Template.StartsWith("/api/v1/api-tokens", StringComparison.Ordinal), r.Key));
        Assert.Contains(routes, r => r.Token && r.Template == "/api/v1/products");

        var refused = await UnexpectedAsync(bearer, routes.Where(r => (r.Access is "tenant" or "session") && !r.Token), HttpStatusCode.Forbidden);
        var sourceRoutes = await UnexpectedAsync(bearer, routes.Where(r => r.Access == "source"), HttpStatusCode.Unauthorized);
        var admitted = new List<string>();
        foreach (var route in routes.Where(r => r.Token))
        {
            using var request = Request(route);
            using var response = await bearer.SendAsync(request);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                admitted.Add($"{route.Key}: {(int)response.StatusCode}");
            }
        }

        Assert.Empty(refused);
        Assert.Empty(sourceRoutes);
        Assert.Empty(admitted);
    }

    [Fact]
    public async Task A_key_for_an_assistant_reaches_one_route_and_nobody_else_reaches_that_one()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var session = await factory.SessionAsync(admin);
        (await session.PutAsJsonAsync(new Uri("/api/v1/assistant-access", UriKind.Relative), new { mode = "names_hidden", revision = 0 })).EnsureSuccessStatusCode();
        var issued = (await (await session.PostAsJsonAsync(new Uri("/api/v1/api-tokens", UriKind.Relative), new { name = "Route review", scope = "assistant" }))
            .Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>())!;
        var bearer = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued["token"]!.GetValue<string>());
        var routes = Routes(factory.Services);
        var assistant = Assert.Single(routes, r => r.Assistant);
        Assert.Equal("POST /api/v1/mcp", assistant.Key);

        // An administrator's key: still not one other route, reading or writing.
        Assert.Empty(await UnexpectedAsync(bearer, routes.Where(r => (r.Access is "tenant" or "session") && !r.Assistant), HttpStatusCode.Forbidden));
        Assert.Empty(await UnexpectedAsync(bearer, routes.Where(r => r.Access == "source"), HttpStatusCode.Unauthorized));
        Assert.Empty(await UnexpectedAsync(bearer, [assistant], HttpStatusCode.BadRequest));
        Assert.Empty(await UnexpectedAsync(session, [assistant], HttpStatusCode.Forbidden));
    }
}
