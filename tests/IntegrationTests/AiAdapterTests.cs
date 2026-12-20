// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Infrastructure.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// The test host with the operator's adapter profiles (docs/72 §2) instead of scripted adapters: an Ollama answered by an
/// in-memory fake, an Ollama that is down (a real refused connection), a LAN OpenAI-compatible server outside the
/// operator's networks (the real network guard), an external service whose transport only counts calls, and a profile
/// with a mistake. Every key here is synthetic.
/// </summary>
public sealed class AiAdaptersFactory : PostgresApiFactory
{
    // Synthetic keys, new on every run, so a leak check cannot pass by accident.
    public static readonly string OllamaKey = Synthetic("olk");
    public static readonly string CloudKey = Synthetic("cloud");
    public static readonly string LanKey = Synthetic("lan");
    public static readonly string BrokenKey = Synthetic("broken");

    private static string Synthetic(string prefix) => $"{prefix}-synthetic-{Guid.NewGuid():N}";

    /// <summary>What the fake Ollama answers next; with nothing queued it answers like a model that follows the schema.</summary>
    public ConcurrentQueue<Func<HttpRequestMessage, HttpResponseMessage>> OllamaScript { get; } = new();

    public ConcurrentQueue<(HttpRequestMessage Request, string Body)> OllamaCalls { get; } = new();

    public ConcurrentQueue<HttpRequestMessage> CloudCalls { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:Enabled", "true");
        builder.UseSetting("Ai:FakeProvider", "false");
        builder.UseSetting("Ai:TimeoutSeconds", "5");
        builder.UseSetting("Ai:MaxAttempts", "2");
        builder.UseSetting("Ai:RetryBaseSeconds", "1");
        builder.UseSetting("Ai:LocalNetworks:0", "127.0.0.0/8");
        Profile(builder, 0, "lab-ollama", "ollama", "http://127.0.0.1:11434", "qwen2.5:0.5b", OllamaKey);
        Profile(builder, 1, "ollama-down", "ollama", "http://127.0.0.1:1", "qwen2.5:0.5b", null);
        Profile(builder, 2, "lan-vllm", "openai_compatible", "http://10.9.8.7:8000/v1", "lan-model", LanKey);
        Profile(builder, 3, "cloud", "openai", "https://api.openai.example.test/v1", "cloud-model", CloudKey);
        Profile(builder, 4, "broken", "anthropic", "http://api.anthropic.example.test", "broken-model", BrokenKey);
        builder.ConfigureServices(services => services.AddSingleton(new AiTransport(profile => profile.Name switch
        {
            "lab-ollama" => new Handler(request =>
            {
                OllamaCalls.Enqueue((request, request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()));
                return OllamaScript.TryDequeue(out var step)
                    ? step(request)
                    : Json(HttpStatusCode.OK, """{"model":"qwen2.5:0.5b","message":{"role":"assistant","content":"{\"text\":\"ok\"}"},"done":true,"prompt_eval_count":34,"eval_count":7}""");
            }),
            "cloud" => new Handler(request =>
            {
                CloudCalls.Enqueue(request);
                return Json(HttpStatusCode.OK, """{"choices":[{"message":{"content":"{\"text\":\"ok\"}"}}]}""");
            }),
            _ => null,
        })));
    }

    private static void Profile(IWebHostBuilder builder, int i, string name, string type, string url, string model, string? key)
    {
        builder.UseSetting($"Ai:Providers:{i}:Name", name);
        builder.UseSetting($"Ai:Providers:{i}:Type", type);
        builder.UseSetting($"Ai:Providers:{i}:BaseUrl", url);
        builder.UseSetting($"Ai:Providers:{i}:Model", model);
        if (key is not null)
        {
            builder.UseSetting($"Ai:Providers:{i}:ApiKey", key);
        }
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }
}

/// <summary>
/// PSCP-094 acceptance (docs/67 §7, docs/72 §7). T-AI-02: a failing local adapter ends as a failure of that adapter and
/// nothing reaches the external one (no implicit cloud fallback). T-AI-05: a local adapter outside the operator's networks
/// is never connected to. T-AI-06: keys and addresses never appear in the status, the task rows, the audit trail or the
/// logs; a profile with a mistake is reported without its key and never called.
/// </summary>
public class AiAdapterTests(AiAdaptersFactory factory) : IClassFixture<AiAdaptersFactory>, IAsyncLifetime
{
    private static readonly string[] Secrets = [AiAdaptersFactory.OllamaKey, AiAdaptersFactory.CloudKey, AiAdaptersFactory.LanKey, AiAdaptersFactory.BrokenKey];
    private static readonly string[] Addresses = ["127.0.0.1:11434", "127.0.0.1:1", "10.9.8.7", "example.test"];

    private sealed record ProblemDto(string? Code);
    private sealed record TaskDto(Guid Id, string State, string? Reason, string Provider, string? Model, int Attempts, int? InputTokens, int? OutputTokens);
    private sealed record DetailDto(TaskDto Task, JsonObject? Result);

    public async Task InitializeAsync()
    {
        await factory.EnsureMigratedAsync();
        await factory.ExecuteAsOwnerAsync("UPDATE aftory.ai_tasks SET state = 'cancelled', reason = 'test_reset', lease_owner = NULL WHERE state IN ('queued', 'running')");
        factory.OllamaScript.Clear();
        factory.OllamaCalls.Clear();
        factory.CloudCalls.Clear();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode} (expected {status}): {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<(Guid Tenant, HttpClient Admin)> OrgAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        return (tenant, await factory.SessionAsync(admin, tenant));
    }

    private static async Task<JsonObject> StatusAsync(HttpClient admin) => await Expect<JsonObject>(await admin.GetAsync(U("/api/v1/ai/status")));

    private static async Task<HttpResponseMessage> UseAsync(HttpClient admin, string provider)
    {
        var revision = (await StatusAsync(admin))["revision"]!.GetValue<int>();
        return await admin.PutAsJsonAsync(U("/api/v1/ai/settings"), new { mode = "local_only", provider, features = new[] { AiFeatureKeys.ConnectionTest }, revision });
    }

    private static async Task<TaskDto> TestConnectionAsync(HttpClient admin) =>
        await Expect<TaskDto>(await admin.PostAsJsonAsync(U("/api/v1/ai/tasks"), new { feature = AiFeatureKeys.ConnectionTest, language = "en" }), HttpStatusCode.Accepted);

    /// <summary>Runs due tasks; a retry is made due at once, as if its wait had passed.</summary>
    private async Task RunAsync()
    {
        var runner = factory.Services.GetRequiredService<AiTaskRunner>();
        for (var round = 0; round < 5; round++)
        {
            while (await runner.RunOneAsync(CancellationToken.None))
            {
            }

            await factory.ExecuteAsOwnerAsync("UPDATE aftory.ai_tasks SET run_after = now() - interval '1 second' WHERE state = 'queued'");
        }
    }

    private static async Task<TaskDto> TaskAsync(HttpClient admin, Guid id) => (await Expect<DetailDto>(await admin.GetAsync(U($"/api/v1/ai/tasks/{id}")))).Task;

    private async Task<long> RowsContainingAsync(string table, Guid tenant, string text)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM aftory.{table} r WHERE r.tenant_id = @t AND row_to_json(r)::text LIKE '%' || @x || '%'", connection);
        command.Parameters.AddWithValue("t", tenant);
        command.Parameters.AddWithValue("x", text);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task T_AI_06_the_status_names_adapters_and_problems_without_keys_or_addresses()
    {
        var (_, admin) = await OrgAsync();
        var response = await admin.GetAsync(U("/api/v1/ai/status"));
        var raw = await response.Content.ReadAsStringAsync();
        var status = JsonNode.Parse(raw)!;

        var providers = status["providers"]!.AsArray().ToDictionary(p => p!["kind"]!.GetValue<string>(), p => p!);
        Assert.Equal(["cloud", "lab-ollama", "lan-vllm", "ollama-down"], providers.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(("ollama", "qwen2.5:0.5b", "validated", "local", false), Row(providers["lab-ollama"]));
        Assert.Equal(("openai_compatible", "lan-model", "validated_with_ollama", "local", false), Row(providers["lan-vllm"]));
        Assert.Equal(("openai", "cloud-model", "contract", "external", false), Row(providers["cloud"]));

        var problem = Assert.Single(status["providerProblems"]!.AsArray())!;
        Assert.Equal("broken", problem["name"]!.GetValue<string>());
        Assert.Equal("baseUrl: external adapters need https", problem["problem"]!.GetValue<string>());

        Assert.All(Secrets.Concat(Addresses), s => Assert.DoesNotContain(s, raw, StringComparison.Ordinal));
        Assert.Equal("provider_missing", (await Expect<ProblemDto>(await UseAsync(admin, "broken"), HttpStatusCode.BadRequest)).Code);
        Assert.Equal("provider_not_local", (await Expect<ProblemDto>(await UseAsync(admin, "cloud"), HttpStatusCode.BadRequest)).Code);

        static (string, string?, string, string, bool) Row(JsonNode p) => (p["type"]!.GetValue<string>(), p["model"]?.GetValue<string>(),
            p["support"]!.GetValue<string>(), p["location"]!.GetValue<string>(), p["synthetic"]!.GetValue<bool>());
    }

    [Fact]
    public async Task T_AI_06_a_local_model_answers_through_the_gateway_and_its_key_stays_out_of_rows_audit_and_logs()
    {
        var (tenant, admin) = await OrgAsync();
        await Expect<JsonObject>(await UseAsync(admin, "lab-ollama"));
        factory.Logs.Recording = true;
        try
        {
            var ok = await TestConnectionAsync(admin);
            await RunAsync();
            var done = await TaskAsync(admin, ok.Id);
            Assert.Equal(("completed", "lab-ollama", "qwen2.5:0.5b", 34, 7), (done.State, done.Provider, done.Model, done.InputTokens, done.OutputTokens));

            var (request, body) = Assert.Single(factory.OllamaCalls);
            Assert.Equal("http://127.0.0.1:11434/api/chat", request.RequestUri!.ToString());
            Assert.Equal($"Bearer {AiAdaptersFactory.OllamaKey}", request.Headers.Authorization!.ToString());
            Assert.Equal("qwen2.5:0.5b", JsonNode.Parse(body)!["model"]!.GetValue<string>());

            // The server refuses the key and echoes it, as some do: the task fails for good, and the echo goes nowhere.
            factory.OllamaScript.Enqueue(_ => AiAdaptersFactory.Json(HttpStatusCode.Unauthorized, $"{{\"error\":\"invalid key {AiAdaptersFactory.OllamaKey}\"}}"));
            var refused = await TestConnectionAsync(admin);
            await RunAsync();
            Assert.Equal(("failed", "auth_failed", 1), ((await TaskAsync(admin, refused.Id)).State, (await TaskAsync(admin, refused.Id)).Reason,
                (await TaskAsync(admin, refused.Id)).Attempts));
        }
        finally
        {
            factory.Logs.Recording = false;
        }

        var logs = string.Join('\n', factory.Logs.Entries);
        Assert.Contains("ai", logs, StringComparison.OrdinalIgnoreCase);
        foreach (var secret in Secrets)
        {
            Assert.DoesNotContain(secret, logs, StringComparison.Ordinal);
            Assert.Equal(0, await RowsContainingAsync("ai_tasks", tenant, secret));
            Assert.Equal(0, await RowsContainingAsync("audit_events", tenant, secret));
        }

        Assert.Empty(factory.CloudCalls);
    }

    [Fact]
    public async Task T_AI_02_and_05_a_failing_local_adapter_never_falls_back_to_the_cloud()
    {
        var (tenant, admin) = await OrgAsync();

        // Down: a refused connection is retried, then the task fails on that adapter.
        await Expect<JsonObject>(await UseAsync(admin, "ollama-down"));
        var down = await TestConnectionAsync(admin);
        await RunAsync();
        var downDone = await TaskAsync(admin, down.Id);
        Assert.Equal(("failed", "provider_error", "ollama-down", 2), (downDone.State, downDone.Reason, downDone.Provider, downDone.Attempts));

        // Outside the operator's networks: refused before any connection, and not retried.
        await Expect<JsonObject>(await UseAsync(admin, "lan-vllm"));
        var lan = await TestConnectionAsync(admin);
        await RunAsync();
        var lanDone = await TaskAsync(admin, lan.Id);
        Assert.Equal(("failed", "egress_refused", "lan-vllm", 1), (lanDone.State, lanDone.Reason, lanDone.Provider, lanDone.Attempts));

        Assert.Empty(factory.CloudCalls);
        Assert.Empty(factory.OllamaCalls);
        Assert.Equal(0, await RowsContainingAsync("ai_tasks", tenant, "\"provider\":\"cloud\""));
    }
}
