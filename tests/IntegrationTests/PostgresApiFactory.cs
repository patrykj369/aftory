// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Aftory.IntegrationTests;

/// <summary>
/// Runs the API against a real, throw-away PostgreSQL container (docs/07: integration tests on a
/// real database, not an in-memory fake). Requires a local Docker engine.
/// </summary>
/// <remarks>
/// Tests do not run a real identity provider. A test-only endpoint issues the same session cookie
/// the OIDC callback would, so everything after login (cookie, CSRF, tenant resolution, roles) is
/// the production code path. The endpoint exists only in this factory.
/// </remarks>
public sealed class PostgresApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestSignInPath = "/test/sign-in";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("aftory_test")
        .Build();

    private readonly SemaphoreSlim _migrated = new(1, 1);
    private bool _isMigrated;

    public string ConnectionString => _db.GetConnectionString();

    public async Task InitializeAsync() => await _db.StartAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        _migrated.Dispose();
        await _db.DisposeAsync();
        await base.DisposeAsync();
    }

    public async Task EnsureMigratedAsync()
    {
        await _migrated.WaitAsync();
        try
        {
            if (!_isMigrated)
            {
                await DatabaseMigrator.MigrateAsync(Services);
                _isMigrated = true;
            }
        }
        finally
        {
            _migrated.Release();
        }
    }

    /// <summary>HTTPS client with a cookie jar: the session cookie is Secure and __Host- prefixed.</summary>
    public HttpClient CreateBrowserClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Aftory", ConnectionString);
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestSignInStartupFilter>());
    }

    private sealed class TestSignInStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map(TestSignInPath, branch => branch.Run(async ctx =>
            {
                var userId = Guid.Parse(ctx.Request.Query["userId"].ToString());
                var issued = ctx.Request.Query.TryGetValue("issued", out var i) ? DateTimeOffset.Parse(i.ToString(), System.Globalization.CultureInfo.InvariantCulture) : DateTimeOffset.UtcNow;
                var properties = new AuthenticationProperties { IssuedUtc = issued, AllowRefresh = false };
                AuthenticationSetup.InitialiseSession(properties);
                await ctx.SignInAsync(AuthenticationSetup.CookieScheme, AuthenticationSetup.CreatePrincipal(userId, "Test user"), properties);
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
            }));
            next(app);
        };
    }
}
