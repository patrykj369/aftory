// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Connect;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-165, T-CON-01: aftory-connect takes a fresh project to its first measurement against a real Aftory (Kestrel,
/// PostgreSQL). The projects are built and started with the dotnet, node and npm of this machine; npm and NuGet need the network.
/// </summary>
public sealed class ConnectTests : IClassFixture<PostgresApiFactory>, IAsyncLifetime, IDisposable
{
    private const string NodeMethod = "collector-sdk-node-v1";

    private readonly PostgresApiFactory _factory;
    private readonly ITestOutputHelper _output;
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aftory-connect-test-");
    private Uri _aftory = null!;
    private HttpClient _admin = null!;
    private Guid _product;

    public ConnectTests(PostgresApiFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _output = output;
        try
        {
            _factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        }
        catch (InvalidOperationException)
        {
            // The tests of this class share one server, and the first of them has started it.
        }
    }

    /// <summary>Answers yes, or what the test says, and keeps what the person would have read.</summary>
    private sealed class Script(string code, params string[] answers) : ITerminal
    {
        private readonly Queue<string> _answers = new(answers);
        private readonly StringBuilder _text = new();

        public string Text => _text.ToString();

        public void Line(string text = "") => _text.AppendLine(text);

        public string? Ask(string question)
        {
            _text.AppendLine(question);
            return _answers.TryDequeue(out var a) ? a : "y";
        }

        public string? AskSecret(string question) => code;
    }

    public async Task InitializeAsync()
    {
        await _factory.EnsureMigratedAsync();
        _aftory = new Uri(_factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        var user = await _factory.UserAsync("admin");
        await _factory.TenantAsync(user);
        _admin = await CollectorLab.SessionAsync(_aftory, user);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        _admin?.Dispose();
        _dir.Delete(recursive: true);
    }

    private static Uri U(string path) => new(path, UriKind.Relative);

    private async Task<JsonNode> PostAsync(string path, object? body, HttpStatusCode status = HttpStatusCode.Created) =>
        await CollectorLab.Json(await _admin.PostAsJsonAsync(U(path), body), status);

    private async Task<Guid> CreateAsync(string path, object body) => (await PostAsync(path, body))["id"]!.GetValue<Guid>();

    /// <summary>What the Connect screen does with the session of an administrator.</summary>
    private async Task<string> CodeAsync(string language = "en")
    {
        _product = await CreateAsync("/api/v1/products", new { externalId = "shop", name = "Shop" });
        var customer = await CreateAsync("/api/v1/customers", new { externalId = "own", name = "Own test environment" });
        var installation = await CreateAsync("/api/v1/installations", new { externalId = "own-shop-test", customerId = customer, productId = _product, environment = "test" });
        await CreateAsync($"/api/v1/installations/{installation}/nodes", new { externalId = "my-computer", nodeType = "workstation" });
        var build = await SourceAsync("Shop builds", "pipeline", "pipeline", installation);
        var runtime = await SourceAsync("Shop test", "collector", "runtime", installation);
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            url = _aftory.GetLeftPart(UriPartial.Authority),
            product = "shop",
            installation = "own-shop-test",
            node = "my-computer",
            build,
            runtime,
            lang = language,
        });
        return SetupCode.Prefix + Convert.ToBase64String(json).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private async Task<string> SourceAsync(string name, string type, string kind, Guid installation)
    {
        var id = (await PostAsync("/api/v1/sources", new { name, type, allowedKinds = new[] { kind } }))["source"]!["id"]!.GetValue<Guid>();
        await CollectorLab.Json(await _admin.PutAsJsonAsync(U($"/api/v1/sources/{id}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await PostAsync($"/api/v1/sources/{id}/activate", null, HttpStatusCode.OK);
        return (await PostAsync($"/api/v1/sources/{id}/credentials", new { expiresInDays = 90 }))["token"]!.GetValue<string>();
    }

    private async Task<(int Exit, string Text)> ConnectAsync(string code, params string[] answers)
    {
        var terminal = new Script(code, answers);
        var exit = await Cli.RunAsync([_dir.FullName], terminal, _ => null, CancellationToken.None);
        _output.WriteLine(terminal.Text);
        return (exit, terminal.Text);
    }

    private void Write(string name, string content)
    {
        var path = Path.Combine(_dir.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(_dir.FullName, name));

    private SortedDictionary<string, string> Snapshot() => new(Directory.EnumerateFiles(_dir.FullName, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(_dir.FullName, f).Replace('\\', '/')).Where(f => !f.Split('/').Any(p => p is "bin" or "obj" or "node_modules"))
        .ToDictionary(f => f, Read), StringComparer.Ordinal);

    private async Task<JsonArray> ReleasesAsync() =>
        (await CollectorLab.Json(await _admin.GetAsync(U($"/api/v1/products/{_product}/releases"))))["items"]!.AsArray();

    /// <summary>Libraries Aftory knows from the SBOM, once the worker has read it.</summary>
    private async Task<string> ComponentsAsync(string search)
    {
        var runner = _factory.Services.GetRequiredService<JobRunner>();
        var outbox = _factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }

        return (await CollectorLab.Json(await _admin.GetAsync(U($"/api/v1/drill/components?search={search}")))).ToJsonString();
    }

    private void WebApplication(string program)
    {
        // Its own package directory: another build of the collector with this version may sit in the shared one.
        Write("nuget.config", """<configuration><config><add key="globalPackagesFolder" value="obj/packages" /></config></configuration>""");
        Write("src/Shop/Shop.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Version>1.4.0</Version></PropertyGroup>
              <ItemGroup><PackageReference Include="Humanizer.Core" Version="2.14.1" /></ItemGroup>
            </Project>
            """);
        Write("src/Shop/Program.cs", program);
        Write("src/Library/Library.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>""");
    }

    [Fact]
    public async Task A_new_dotnet_project_is_measured_and_running_it_again_changes_nothing()
    {
        WebApplication("var builder = WebApplication.CreateBuilder(args);\nvar app = builder.Build();\napp.MapGet(\"/\", () => Humanizer.StringHumanizeExtensions.Humanize(\"AbC\"));\napp.Run();\n");
        var code = await CodeAsync();

        var (exit, text) = await ConnectAsync(code);
        Assert.True(exit == 0, text);
        Assert.Contains("really runs here", text, StringComparison.Ordinal);
        Assert.DoesNotContain("aft_src_", text, StringComparison.Ordinal);
        var release = Assert.Single(await ReleasesAsync())!;
        Assert.Equal("1.4.0", release["versionLabel"]!.GetValue<string>());
        Assert.Contains("Humanizer.Core", await ComponentsAsync("humanizer"), StringComparison.OrdinalIgnoreCase);

        var after = Snapshot();
        Assert.DoesNotContain(after.Values, f => f.Contains("aft_src_", StringComparison.Ordinal));
        (exit, text) = await ConnectAsync(code);
        Assert.True(exit == 0, text);
        Assert.Contains("connected already", text, StringComparison.Ordinal);
        Assert.Equal(after, Snapshot());
        Assert.Single(await ReleasesAsync());
    }

    [Fact]
    public async Task A_dotnet_project_without_a_place_for_the_collector_is_measured_once_and_left_alone()
    {
        WebApplication("""
            Host.CreateDefaultBuilder(args).ConfigureWebHostDefaults(w => w.Configure(a => a.Run(c => c.Response.WriteAsync("hello")))).Build().Run();
            """);
        var before = Snapshot();
        var (exit, text) = await ConnectAsync(await CodeAsync("pl"));
        Assert.True(exit == 0, text);
        Assert.Contains("z zewnątrz", text, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task A_no_and_a_build_that_fails_leave_the_project_as_it_was()
    {
        WebApplication("var builder = WebApplication.CreateBuilder(args);\nthis does not compile;\n");
        var before = Snapshot();
        var code = await CodeAsync();
        Assert.Equal(4, (await ConnectAsync(code, "n")).Exit);
        Assert.Equal(before, Snapshot());

        var (exit, text) = await ConnectAsync(code);
        Assert.Equal(3, exit);
        Assert.Contains("CS1002", text, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
        Assert.Empty(await ReleasesAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_node_project_waits_for_the_policy_and_is_then_measured(bool typescript)
    {
        if (typescript)
        {
            Write("package.json", """
                { "name": "shop", "version": "2.3.0", "type": "module", "scripts": { "start": "node --enable-source-maps dist/main", "build": "tsc" },
                  "dependencies": { "ms": "2.1.3" }, "devDependencies": { "typescript": "5.9.2", "@types/node": "22.10.0", "@types/ms": "2.1.0" } }
                """);
            Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "target": "es2022", "strict": true, "outDir": "dist", "rootDir": "src" } }""");
            Write("src/main.ts", "import http from 'node:http';\nimport ms from 'ms';\nhttp.createServer((_q, r) => r.end(String(ms('1d')))).listen(Number(process.env.PORT));\n");
        }
        else
        {
            Write("package.json", """{ "name": "shop", "version": "2.3.0", "scripts": { "start": "node server.js" }, "dependencies": { "ms": "2.1.3" }, "devDependencies": { "is-odd": "3.0.1" } }""");
            Write("server.js", "#!/usr/bin/env node\n'use strict';\nconst http = require('node:http');\nhttp.createServer((q, r) => r.end(String(require('ms')('1d')))).listen(process.env.PORT);\n");
        }

        var code = await CodeAsync();
        var (exit, text) = await ConnectAsync(code);
        Assert.Equal(3, exit);
        Assert.Contains("an administrator still has to allow", text, StringComparison.Ordinal);
        Assert.StartsWith(typescript ? "import { start as startAftory }" : "#!/usr/bin/env node\n'use strict';\nconst { start: startAftory }",
            Read(typescript ? "src/main.ts" : "server.js"), StringComparison.Ordinal);

        var policy = await _admin.GetAsync(U("/api/v1/evidence-policy"));
        var p = (await CollectorLab.Json(policy))["current"]!;
        using var put = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/evidence-policy"))
        {
            Content = JsonContent.Create(new
            {
                runtimeValidityHours = p["runtimeValidityHours"]!.GetValue<int>(),
                futureToleranceSeconds = p["futureToleranceSeconds"]!.GetValue<int>(),
                conflictWindowMinutes = p["conflictWindowMinutes"]!.GetValue<int>(),
                runtimeMethods = p["runtimeMethods"]!.AsArray().Select(m => m!.GetValue<string>()).Append(NodeMethod).ToArray(),
                note = "Node.js",
            }),
        };
        put.Headers.IfMatch.Add(policy.Headers.ETag!);
        await CollectorLab.Json(await _admin.SendAsync(put));

        (exit, text) = await ConnectAsync(code);
        Assert.True(exit == 0, text);
        Assert.Single(await ReleasesAsync());
        Assert.Contains("\"ms\"", await ComponentsAsync("ms"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_withdrawn_code_is_refused_before_anything_changes()
    {
        WebApplication("var builder = WebApplication.CreateBuilder(args);\nbuilder.Build().Run();\n");
        var code = await CodeAsync();
        foreach (var source in (await CollectorLab.Json(await _admin.GetAsync(U("/api/v1/sources"))))["items"]!.AsArray())
        {
            await PostAsync($"/api/v1/sources/{source!["id"]}/revoke", new { reason = "test" }, HttpStatusCode.OK);
        }

        var before = Snapshot();
        Assert.Equal(1, (await ConnectAsync(code)).Exit);
        Assert.Equal(before, Snapshot());
    }
}
