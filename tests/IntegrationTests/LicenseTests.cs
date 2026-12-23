// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Domain.Licensing;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Licensing;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>An instance whose build trusts a test owner, asks a renewal service in memory and can look 90 days ahead.</summary>
public sealed class LicenseApiFactory : PostgresApiFactory
{
    public const string RenewalUrl = "https://licences.example.test/renew";

    public sealed class ShiftedClock : IClock
    {
        public TimeSpan Ahead { get; set; }

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow + Ahead;
    }

    public sealed class Service : HttpMessageHandler
    {
        public ConcurrentQueue<(string Request, string Body)> Asked { get; } = new();

        public Func<HttpResponseMessage> Answer { get; set; } = () => new(HttpStatusCode.NoContent);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Everything that leaves, headers included.
            Asked.Enqueue(($"{request}\n{request.Content?.Headers}", request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return Answer();
        }
    }

    public ECDsa Owner { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public ShiftedClock Clock { get; } = new();

    public Service Renewals { get; } = new();

    /// <summary>False: a build without an owner key, like the ones before the owner made one.</summary>
    public bool Trusting { get; set; } = true;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.AddTransient(_ => Trusting ? new LicenseTrust([Owner.ExportSubjectPublicKeyInfoPem()], new Uri(RenewalUrl)) : LicenseTrust.ThisBuild);
            services.AddSingleton(new LicenseTransport(Renewals));
            services.AddScoped(sp => new Licenses(sp.GetRequiredService<AftoryDbContext>(), sp.GetRequiredService<TenantScope>(), sp.GetRequiredService<AuditLog>(),
                Clock, sp.GetRequiredService<LicenseTrust>()));
        });
    }

    public string Key(int installations, int days = 365, string? number = null, string company = "Firma Testowa", ECDsa? signer = null, int issuedMinutesAgo = 0) =>
        LicenseKey.Sign(new(number ?? LicenseKey.NewNumber(), company, installations, DateOnly.FromDateTime(Clock.UtcNow.UtcDateTime.AddDays(days)),
            Clock.UtcNow.AddMinutes(-issuedMinutesAgo)), signer ?? Owner);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Owner.Dispose();
            Renewals.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// PSCP-113 (ADR-034, ADR-035, docs/91): keys are checked without a network, the daily question carries the licence number
/// only, and after 90 days over the limit nothing stops but adding production installations.
/// </summary>
public sealed class LicenseTests(LicenseApiFactory factory) : IClassFixture<LicenseApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record KeyView(string Number, string Company, int Installations, string ValidUntil, bool Expired, DateTimeOffset AddedAt, string Source);
    private sealed record Renewal(bool Available, bool On, DateTimeOffset? TriedAt, string? Outcome);
    private sealed record License(string Status, int? Limit, int ActiveInstallations, DateTimeOffset? OverSince, DateTimeOffset? BlocksAt,
        DateTimeOffset? NonCommercialAt, KeyView? Key, Renewal Renewal);
    private sealed record Problem(string? Detail, string? Code);
    private sealed record ImportError(string File, int Row, string Column, string Code);
    private sealed record Import(Guid Id, string Status, ImportError[] Errors);

    /// <summary>Every test starts with an instance that has no licence and no installations.</summary>
    public async Task InitializeAsync()
    {
        factory.Trusting = true;
        factory.Clock.Ahead = TimeSpan.Zero;
        factory.Renewals.Asked.Clear();
        factory.Renewals.Answer = () => new(HttpStatusCode.NoContent);
        await factory.EnsureMigratedAsync();
        // The guards refuse to forget keys, as they should; only a test may lift them.
        await factory.ExecuteAsOwnerAsync("""
            SET session_replication_role = replica;
            DELETE FROM aftory.license_keys;
            UPDATE aftory.installations SET status = 'decommissioned';
            SET session_replication_role = origin;
            UPDATE aftory.license_state SET renewal_on = true, non_commercial_at = NULL, non_commercial_by = NULL, over_since = NULL, renewal_tried_at = NULL, renewal_outcome = NULL;
            """);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new($"/api/v1{path}", UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed record Org(HttpClient Admin, Guid Tenant, Guid Customer, Guid Product);

    private async Task<Org> OrgAsync()
    {
        var user = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(user);
        var admin = await factory.SessionAsync(user);
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/customers"), new { externalId = "c-1", name = "Customer" }), HttpStatusCode.Created);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/products"), new { externalId = "app", name = "App" }), HttpStatusCode.Created);
        return new(admin, tenant, customer.Id, product.Id);
    }

    private static Task<HttpResponseMessage> AddAsync(Org org, string environment = "production") =>
        org.Admin.PostAsJsonAsync(U("/installations"),
            new { externalId = $"i-{Guid.NewGuid():N}", customerId = org.Customer, productId = org.Product, environment });

    private static async Task FillAsync(Org org, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await Expect<Created>(await AddAsync(org), HttpStatusCode.Created);
        }
    }

    private static async Task<License> LicenseAsync(HttpClient admin) => await Expect<License>(await admin.GetAsync(U("/license")));

    private static Task<HttpResponseMessage> PasteAsync(HttpClient admin, string key, bool? replaceOther = null) =>
        admin.PutAsJsonAsync(U("/license/key"), new { key, replaceOther });

    private Task<LicenseRenewalOutcome?> RoundAsync() => factory.Services.GetRequiredService<LicenseRenewal>().RunDueAsync(CancellationToken.None);

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    [Fact]
    public async Task After_90_days_over_the_limit_only_adding_production_installations_stops()
    {
        var org = await OrgAsync();
        await FillAsync(org, 10);
        await RoundAsync();
        Assert.Equal(("within_limit", 10, 10), ((await LicenseAsync(org.Admin)).Status, (await LicenseAsync(org.Admin)).Limit, (await LicenseAsync(org.Admin)).ActiveInstallations));

        // The eleventh starts the 90 days; adding goes on.
        var eleventh = await Expect<Created>(await AddAsync(org), HttpStatusCode.Created);
        await RoundAsync();
        factory.Clock.Ahead = TimeSpan.FromDays(89);
        var warned = await LicenseAsync(org.Admin);
        Assert.Equal("over_limit", warned.Status);
        Assert.Equal(TimeSpan.FromDays(90), warned.BlocksAt - warned.OverSince);
        await FillAsync(org, 1);

        factory.Clock.Ahead = TimeSpan.FromDays(91);
        Assert.Equal("blocked", (await LicenseAsync(org.Admin)).Status);
        var refused = await Expect<Problem>(await AddAsync(org), HttpStatusCode.Conflict);
        Assert.Equal("license_limit", refused.Code);

        // Everything else goes on: other environments, changes, nodes, reading, decommissioning and taking that back.
        await Expect<Created>(await AddAsync(org, "test"), HttpStatusCode.Created);
        await Expect<JsonObject>(await org.Admin.PatchAsJsonAsync(U($"/installations/{eleventh.Id}"), new { processOwnerRef = "ops" }));
        await Expect<Created>(await org.Admin.PostAsJsonAsync(U($"/installations/{eleventh.Id}/nodes"), new { externalId = "n1", nodeType = "server" }), HttpStatusCode.Created);
        foreach (var path in new[] { "/installations", "/customers", "/products", "/fleet", "/license" })
        {
            await Expect<JsonObject>(await org.Admin.GetAsync(U(path)));
        }

        await Expect<JsonObject>(await org.Admin.PostAsJsonAsync(U($"/installations/{eleventh.Id}/decommission"), new { reason = "gone", evidence = "ticket 1" }));
        await Expect<JsonObject>(await org.Admin.PostAsJsonAsync(U($"/installations/{eleventh.Id}/reinstate"), new { reason = "still there" }));

        // A key lifts it at once.
        var licensed = await Expect<License>(await PasteAsync(org.Admin, factory.Key(50)));
        Assert.Equal(("within_limit", 50, (DateTimeOffset?)null), (licensed.Status, licensed.Limit, licensed.OverSince));
        await FillAsync(org, 1);
    }

    [Fact]
    public async Task Coming_back_within_the_limit_ends_the_block()
    {
        var org = await OrgAsync();
        await FillAsync(org, 10);
        var last = await Expect<Created>(await AddAsync(org), HttpStatusCode.Created);
        await RoundAsync();
        factory.Clock.Ahead = TimeSpan.FromDays(100);
        Assert.Equal(HttpStatusCode.Conflict, (await AddAsync(org)).StatusCode);

        await Expect<JsonObject>(await org.Admin.PostAsJsonAsync(U($"/installations/{last.Id}/decommission"), new { reason = "gone", evidence = "ticket 1" }));
        Assert.Equal("within_limit", (await LicenseAsync(org.Admin)).Status);
        await RoundAsync();
        await FillAsync(org, 1);
        Assert.Equal("over_limit", (await LicenseAsync(org.Admin)).Status); // the count starts again
    }

    [Fact]
    public async Task An_import_names_the_rows_the_licence_does_not_cover_and_takes_the_rest()
    {
        var org = await OrgAsync();
        await FillAsync(org, 11);
        await RoundAsync();
        const string header = "installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source\n";
        async Task<Import> PreviewAsync(string rows)
        {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(Encoding.UTF8.GetBytes(header + rows));
            file.Headers.ContentType = new("text/csv");
            form.Add(file, "installations", "installations.csv");
            return await Expect<Import>(await org.Admin.PostAsync(U("/installation-imports"), form), HttpStatusCode.Created);
        }

        // Previewed in time, committed too late: the commit looks again and adds nothing.
        var early = await PreviewAsync("late-1,c-1,app,production,,,\n");
        Assert.Empty(early.Errors);
        factory.Clock.Ahead = TimeSpan.FromDays(91);
        (await org.Admin.PostAsync(U($"/installation-imports/{early.Id}/commit"), null)).EnsureSuccessStatusCode();
        await factory.Services.GetRequiredService<JobRunner>().RunDueAsync(20, CancellationToken.None);
        var failed = await Expect<Import>(await org.Admin.GetAsync(U($"/installation-imports/{early.Id}")));
        Assert.Equal(("failed", "license_limit"), (failed.Status, Assert.Single(failed.Errors).Code));

        var mixed = await PreviewAsync("new-prod,c-1,app,production,,,\nnew-test,c-1,app,test,,,\n");
        var error = Assert.Single(mixed.Errors);
        Assert.Equal(("installations", 2, "environment", "license_limit"), (error.File, error.Row, error.Column, error.Code));
        Assert.Empty((await PreviewAsync("new-test,c-1,app,test,,,\n")).Errors);
    }

    [Fact]
    public async Task Forged_changed_expired_and_older_keys_change_nothing()
    {
        var org = await OrgAsync();
        async Task<string?> Refused(string key, HttpStatusCode status) => (await Expect<Problem>(await PasteAsync(org.Admin, key), status)).Code;

        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal("license_invalid", await Refused(factory.Key(1000, signer: stranger), HttpStatusCode.BadRequest));
        var good = factory.Key(50);
        Assert.Equal("license_invalid", await Refused(good.Replace("v1.", "v1.A", StringComparison.Ordinal), HttpStatusCode.BadRequest));
        Assert.Equal("license_invalid", await Refused("hello", HttpStatusCode.BadRequest));
        Assert.Equal("license_expired", await Refused(factory.Key(50, days: -1), HttpStatusCode.Conflict));
        Assert.Null((await LicenseAsync(org.Admin)).Key);

        var number = LicenseKey.NewNumber();
        var older = factory.Key(1000, number: number, issuedMinutesAgo: 10);
        var newer = factory.Key(50, number: number);
        await Expect<License>(await PasteAsync(org.Admin, newer));
        await Expect<License>(await PasteAsync(org.Admin, $" {newer[..80]}\n{newer[80..]} ")); // the same key again changes nothing
        Assert.Equal("license_older", await Refused(older, HttpStatusCode.Conflict));

        // Another licence replaces it only when the administrator says so.
        var other = factory.Key(200, company: "Inna Firma");
        var asked = await Expect<Problem>(await PasteAsync(org.Admin, other), HttpStatusCode.Conflict);
        Assert.Equal("license_other", asked.Code);
        Assert.Contains("Inna Firma", asked.Detail, StringComparison.Ordinal);
        Assert.Equal(50, (await LicenseAsync(org.Admin)).Limit);
        Assert.Equal(("Inna Firma", 200, "pasted"), Shown(await Expect<License>(await PasteAsync(org.Admin, other, replaceOther: true))));

        // A row edited in the database is no licence either.
        await factory.ExecuteAsOwnerAsync("""
            SET session_replication_role = replica;
            UPDATE aftory.license_keys SET key_text = replace(key_text, 'v1.', 'v1.A');
            SET session_replication_role = origin;
            """);
        Assert.Equal((10, true), ((await LicenseAsync(org.Admin)).Limit, (await LicenseAsync(org.Admin)).Key is null));
    }

    private static (string, int, string) Shown(License license) => (license.Key!.Company, license.Key.Installations, license.Key.Source);

    [Fact]
    public async Task Once_a_day_the_instance_asks_for_a_newer_key_and_sends_the_licence_number_only()
    {
        var org = await OrgAsync();
        Assert.Null(await RoundAsync()); // no key: nothing to ask, nothing is sent
        Assert.Empty(factory.Renewals.Asked);

        var number = LicenseKey.NewNumber();
        await Expect<License>(await PasteAsync(org.Admin, factory.Key(50, days: 20, number: number)));
        Assert.Equal(LicenseRenewalOutcome.UpToDate, await RoundAsync());
        Assert.Null(await RoundAsync()); // once a day
        factory.Clock.Ahead = TimeSpan.FromDays(1.1);
        var renewed = factory.Key(200, days: 380, number: number);
        factory.Renewals.Answer = () => Json(new { key = renewed });
        Assert.Equal(LicenseRenewalOutcome.Renewed, await RoundAsync());

        var view = await LicenseAsync(org.Admin);
        Assert.Equal((200, "renewed", "renewed"), (view.Limit, view.Key!.Source, view.Renewal.Outcome));
        Assert.Equal(2, factory.Renewals.Asked.Count);
        Assert.All(factory.Renewals.Asked, a =>
        {
            Assert.Equal($$"""{"number":"{{number}}"}""", a.Body);
            Assert.Contains($"'{LicenseApiFactory.RenewalUrl}'", a.Request, StringComparison.Ordinal);
            Assert.DoesNotContain("User-Agent", a.Request, StringComparison.Ordinal);
            Assert.DoesNotContain("Aftory", a.Request, StringComparison.Ordinal);
            Assert.DoesNotContain("Firma", a.Request, StringComparison.Ordinal);
        });

        // Switched off: no question, however long it takes.
        factory.Renewals.Asked.Clear();
        var off = await Expect<License>(await org.Admin.PatchAsJsonAsync(U("/license"), new { renewalOn = false }));
        Assert.False(off.Renewal.On);
        factory.Clock.Ahead = TimeSpan.FromDays(30);
        Assert.Null(await RoundAsync());
        Assert.Empty(factory.Renewals.Asked);
    }

    [Fact]
    public async Task An_unavailable_or_lying_service_changes_nothing()
    {
        var org = await OrgAsync();
        var number = LicenseKey.NewNumber();
        await Expect<License>(await PasteAsync(org.Admin, factory.Key(50, days: 5, number: number)));
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var day = 0;
        async Task Round(LicenseRenewalOutcome expected, Func<HttpResponseMessage> answer)
        {
            factory.Clock.Ahead = TimeSpan.FromDays(1.1 * day++);
            factory.Renewals.Answer = answer;
            Assert.Equal(expected, await RoundAsync());
            Assert.Equal((50, number), ((await LicenseAsync(org.Admin)).Key!.Installations, (await LicenseAsync(org.Admin)).Key!.Number));
        }

        await Round(LicenseRenewalOutcome.Unavailable, () => throw new HttpRequestException("no route"));
        await Round(LicenseRenewalOutcome.Unavailable, () => throw new TaskCanceledException("timeout"));
        await Round(LicenseRenewalOutcome.Unavailable, () => new(HttpStatusCode.InternalServerError));
        await Round(LicenseRenewalOutcome.Unavailable, () => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://elsewhere.example.test/") } });
        await Round(LicenseRenewalOutcome.Unavailable, () => new(HttpStatusCode.OK) { Content = new StringContent("<html>welcome</html>") });
        await Round(LicenseRenewalOutcome.Unavailable, () => Json(new { key = new string('x', 20_000) }));
        await Round(LicenseRenewalOutcome.Refused, () => Json(new { key = factory.Key(1000, number: number, signer: stranger) }));
        await Round(LicenseRenewalOutcome.Refused, () => Json(new { key = factory.Key(1000) })); // another company's licence
        await Round(LicenseRenewalOutcome.Refused, () => Json(new { key = factory.Key(1000, number: number, issuedMinutesAgo: 60 * 24 * 60) })); // older
        await Round(LicenseRenewalOutcome.Refused, () => Json(new { key = factory.Key(1000, days: -1, number: number) }));

        // The key has ended meanwhile and nobody answered: ten installations or fewer notice nothing.
        var ended = await LicenseAsync(org.Admin);
        Assert.Equal(("within_limit", 10, true), (ended.Status, ended.Limit, ended.Key!.Expired));
        await FillAsync(org, 3);
    }

    [Fact]
    public async Task Declared_non_commercial_use_has_no_limit_until_it_is_withdrawn_or_a_licence_comes()
    {
        var org = await OrgAsync();
        await FillAsync(org, 11);
        await RoundAsync();
        factory.Clock.Ahead = TimeSpan.FromDays(91);
        Assert.Equal(HttpStatusCode.Conflict, (await AddAsync(org)).StatusCode);

        var declared = await Expect<License>(await org.Admin.PatchAsJsonAsync(U("/license"), new { nonCommercial = true }));
        Assert.Equal(("non_commercial", (int?)null, true), (declared.Status, declared.Limit, declared.NonCommercialAt is not null));
        await FillAsync(org, 1);

        // Withdrawn: the 90 days start again, they are not carried over from before.
        var withdrawn = await Expect<License>(await org.Admin.PatchAsJsonAsync(U("/license"), new { nonCommercial = false }));
        Assert.Equal("over_limit", withdrawn.Status);
        Assert.True(withdrawn.OverSince > DateTimeOffset.UtcNow.AddDays(90));

        await org.Admin.PatchAsJsonAsync(U("/license"), new { nonCommercial = true });
        var licensed = await Expect<License>(await PasteAsync(org.Admin, factory.Key(50)));
        Assert.Equal(("within_limit", (DateTimeOffset?)null), (licensed.Status, licensed.NonCommercialAt));
        Assert.Equal("license_active", (await Expect<Problem>(await org.Admin.PatchAsJsonAsync(U("/license"), new { nonCommercial = true }), HttpStatusCode.Conflict)).Code);
    }

    [Fact]
    public async Task A_build_without_an_owner_key_limits_nobody()
    {
        factory.Trusting = false;
        var org = await OrgAsync();
        await FillAsync(org, 11);
        await RoundAsync();
        factory.Clock.Ahead = TimeSpan.FromDays(400);
        await RoundAsync();

        var view = await LicenseAsync(org.Admin);
        Assert.Equal(("not_checked", (int?)null, 11, false), (view.Status, view.Limit, view.ActiveInstallations, view.Renewal.Available));
        await FillAsync(org, 1);
        Assert.Equal("license_unchecked", (await Expect<Problem>(await PasteAsync(org.Admin, factory.Key(50)), HttpStatusCode.Conflict)).Code);
    }

    [Fact]
    public async Task The_licence_counts_the_whole_instance_and_shows_nothing_else_of_other_organisations()
    {
        var (a, b) = (await OrgAsync(), await OrgAsync());
        await FillAsync(a, 6);
        await FillAsync(b, 6);
        await AddAsync(b, "staging");
        var view = await LicenseAsync(a.Admin);
        Assert.Equal(("over_limit", 12), (view.Status, view.ActiveInstallations));

        await Expect<License>(await PasteAsync(b.Admin, factory.Key(50)));
        Assert.Equal(50, (await LicenseAsync(a.Admin)).Limit);
    }

    [Fact]
    public async Task Only_administrators_see_and_change_the_licence_and_changes_are_audited_without_the_key()
    {
        var org = await OrgAsync();
        var manager = await factory.UserAsync("manager");
        await factory.AddMemberAsync(org.Tenant, manager, Role.SecurityManager | Role.Operator);
        var other = await factory.SessionAsync(manager);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(U("/license"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PasteAsync(other, factory.Key(50))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PatchAsJsonAsync(U("/license"), new { nonCommercial = true })).StatusCode);

        factory.Logs.Recording = true;
        var key = factory.Key(50);
        var body = await (await PasteAsync(org.Admin, key)).Content.ReadAsStringAsync();
        await org.Admin.PatchAsJsonAsync(U("/license"), new { renewalOn = false });
        Assert.DoesNotContain(key.Split('.')[2], body, StringComparison.Ordinal);
        var audit = await org.Admin.GetStringAsync(U("/tenant/audit"));
        Assert.Contains("license.key_added", audit, StringComparison.Ordinal);
        Assert.Contains("license.renewal_off", audit, StringComparison.Ordinal);
        Assert.DoesNotContain(key.Split('.')[2], audit, StringComparison.Ordinal);
        factory.Logs.Recording = false;
        Assert.DoesNotContain(factory.Logs.Entries, e => e.Contains(key.Split('.')[2], StringComparison.Ordinal));
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => factory.ExecuteAsOwnerAsync("DELETE FROM aftory.license_keys"));
    }
}
