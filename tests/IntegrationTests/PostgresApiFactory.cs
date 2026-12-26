// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Infrastructure.Integrations;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
public class PostgresApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestSignInPath = "/test/sign-in";

    private readonly PostgreSqlContainer _db = DatabaseSettings(new PostgreSqlBuilder("postgres:17-alpine").WithDatabase("aftory_test")).Build();

    /// <summary>
    /// The database settings of the scale test (docs/48 §6), from AFTORY_SCALE_PG. Without it, Testcontainers' defaults for
    /// tests: fsync, full_page_writes and synchronous_commit off, which makes writes cheaper than in production.
    /// "durable" turns them on again with the image's other defaults; "tuned" also starts with deploy/postgres/aftory.conf,
    /// as the self-hosted Compose stack does (PSCP-082).
    /// </summary>
    private static PostgreSqlBuilder DatabaseSettings(PostgreSqlBuilder builder)
    {
        string[] durable = ["-c", "fsync=on", "-c", "full_page_writes=on", "-c", "synchronous_commit=on"];
        switch (Environment.GetEnvironmentVariable("AFTORY_SCALE_PG"))
        {
            case "durable":
                return builder.WithCommand(durable);
            case "tuned":
                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "deploy", "postgres", "aftory.conf")))
                {
                    dir = dir.Parent;
                }

                var config = File.ReadAllBytes(Path.Combine(dir?.FullName ?? throw new FileNotFoundException("deploy/postgres/aftory.conf not found"),
                    "deploy", "postgres", "aftory.conf"));
                // Settings given on the command line win over the file; the durable ones come after Testcontainers' own.
#pragma warning disable CS0618 // the replacement overload's path type is not public in Testcontainers 4.17
                return builder.WithResourceMapping(config, "/etc/postgresql/aftory/aftory.conf")
#pragma warning restore CS0618
                    .WithCommand(["-c", "config_file=/etc/postgresql/aftory/aftory.conf", .. durable]);
            default:
                return builder;
        }
    }

    private readonly SemaphoreSlim _migrated = new(1, 1);
    private bool _isMigrated;

    /// <summary>The owner (superuser) connection: migrations and the tests' own SQL checks, which see every tenant.</summary>
    public string ConnectionString => _db.GetConnectionString();

    /// <summary>Password of the runtime roles in this throw-away database; the API runs as aftory_api like in production (PSCP-059).</summary>
    private readonly string _rolePassword = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(18));

    /// <summary>The runtime connection the application uses: role aftory_api, bound by row-level security.</summary>
    public string RuntimeConnectionString => new Npgsql.NpgsqlConnectionStringBuilder(ConnectionString)
    {
        Username = DatabaseMigrator.ApiRole,
        Password = _rolePassword,
    }.ConnectionString;

    public string KeyEncryptionKey { get; } = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    /// <summary>Runs a command inside the database container (pg_dump, pg_restore, psql for T-NFR-02); fails on a non-zero exit.</summary>
    public async Task<string> ExecInDatabaseAsync(params string[] command)
    {
        var result = await _db.ExecAsync(command);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"{string.Join(' ', command)} exited {result.ExitCode}: {result.Stderr}");
        }

        return result.Stdout;
    }

    /// <summary>Runs SQL as the owner role, the strongest database account: the history guards must refuse even it.</summary>
    public async Task ExecuteAsOwnerAsync(string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private readonly Lazy<TestPortal> _portal = new(() => new TestPortal());

    public TestPortal Portal => _portal.Value;

    public string RawPath { get; } = Path.Combine(Path.GetTempPath(), $"aftory-raw-{Guid.NewGuid():N}");

    /// <summary>Where the API looks for the measuring tool it offers for download (PSCP-164); empty unless a test fills it.</summary>
    public string ToolPath { get; } = Path.Combine(Path.GetTempPath(), $"aftory-tools-{Guid.NewGuid():N}");

    public async Task InitializeAsync() => await _db.StartAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        _migrated.Dispose();
        if (Directory.Exists(RawPath))
        {
            foreach (var f in Directory.EnumerateFiles(RawPath, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(f, FileAttributes.Normal);
            }

            Directory.Delete(RawPath, recursive: true);
        }

        await _db.DisposeAsync();
        await base.DisposeAsync();
        if (_portal.IsValueCreated)
        {
            await Portal.DisposeAsync();
        }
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
    /// <summary>Everything the host logged, at every level (T-SEC-04).</summary>
    public LogCapture Logs { get; } = new();

    public HttpClient CreateBrowserClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Aftory", RuntimeConnectionString);
        builder.UseSetting("ConnectionStrings:AftoryMigrations", ConnectionString);
        builder.UseSetting("Database:ApiRolePassword", _rolePassword);
        builder.UseSetting("Database:WorkerRolePassword", _rolePassword);
        builder.UseSetting("DataProtection:KeyEncryptionKey", KeyEncryptionKey);
        builder.UseSetting("Storage:RawPath", RawPath);
        builder.UseSetting("Storage:MaxDocumentBytes", "1048576");
        builder.UseSetting("MeasurementTools:Directory", ToolPath);
        // Retries in milliseconds instead of minutes, so retry and dead-letter paths run in a test.
        builder.UseSetting("Jobs:BaseDelay", "00:00:00.001");
        builder.UseSetting("Jobs:MaxDelay", "00:00:00.005");
        builder.UseSetting("Outbox:BaseDelay", "00:00:00.001");
        builder.UseSetting("Outbox:MaxDelay", "00:00:00.005");
        builder.UseSetting("Outbox:MaxAttempts", "2");
        // All test clients share one address; the limit itself has a test of its own (LocalAccountTests).
        builder.UseSetting("Authentication:Local:AttemptsPerAddressPerMinute", "10000");
        // The only Dependency-Track server the tests may reach: the recorded lab answers (FakeDependencyTrack).
        builder.UseSetting("DependencyTrack:AllowedBaseUrls:0", FakeDependencyTrack.BaseUrl);
        if (FakeDependencyTrack.LiveBaseUrl is { } live)
        {
            builder.UseSetting("DependencyTrack:AllowedBaseUrls:1", live);
        }
        // The only Jira the tests may reach (FakeJira).
        builder.UseSetting("Jira:AllowedBaseUrls:0", FakeJira.BaseUrl);
        // Customer snapshots go to a portal in memory (PSCP-103), when a test runs CustomerPortalSync.
        builder.UseSetting("CustomerPortal:Url", TestPortal.Url);
        builder.UseSetting("CustomerPortal:Token", TestPortal.Token);
        // Webhooks go only to the recording receiver (FakeWebhookReceiver); three attempts keep the failure path short.
        builder.UseSetting("Webhooks:AllowedHosts", $"{FakeWebhookReceiver.Host}, *.slack.receiver.test");
        builder.UseSetting("Webhooks:PublicUrl", "https://aftory.example.test/");
        builder.UseSetting("Webhooks:MaxAttempts", "3");
        // Alerts (PSCP-091): the organisation's mail relay and SMS gateway are recording fakes; four attempts keep retries short.
        builder.UseSetting("Alerts:Smtp:Host", "127.0.0.1");
        builder.UseSetting("Alerts:Smtp:Port", FakeSmtpServer.Instance.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Alerts:Smtp:StartTls", "false");
        builder.UseSetting("Alerts:Smtp:From", "aftory@relay.test");
        // An organisation's own mailbox (PSCP-158) may point to the same relay and nowhere else.
        builder.UseSetting("Mail:AllowedHosts", $"127.0.0.1:{FakeSmtpServer.Instance.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        builder.UseSetting("Alerts:Sms:Url", FakeSmsGateway.Url);
        builder.UseSetting("Alerts:Sms:Authorization", FakeSmsGateway.Authorization);
        builder.UseSetting("Alerts:MaxAttempts", "4");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs).AddFilter<LogCapture>(null, LogLevel.Trace));
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter, TestSignInStartupFilter>();
            services.AddSingleton(new DependencyTrackTransport(FakeDependencyTrack.Instance));
            services.AddSingleton(new JiraTransport(FakeJira.Instance));
            services.AddSingleton(new Aftory.Infrastructure.Notifications.WebhookTransport(FakeWebhookReceiver.Instance));
            services.AddSingleton(new Aftory.Infrastructure.Alerts.AlertTransport(FakeSmsGateway.Instance));
            services.AddSingleton(_ => new Aftory.Infrastructure.CustomerAccess.CustomerPortalTransport(Portal.Line));
            services.AddScoped<IJobHandler, TestHandlers.Succeed>();
            services.AddScoped<IJobHandler, TestHandlers.Fail>();
            services.AddScoped<IJobHandler, TestHandlers.Flaky>();
            services.AddScoped<IJobHandler, TestHandlers.Scope>();
            services.AddScoped<IOutboxHandler, TestHandlers.EnqueueOnEvent>();
            services.AddScoped<IOutboxHandler, TestHandlers.BrokenEvent>();
        });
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
