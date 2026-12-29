// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Licensing;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Licensing;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Aftory.Shop;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>PSCP-114 (docs/110): an order, its payment, the key it buys and the newer keys after it.</summary>
public class ShopTests
{
    private static Uri U(string path) => new(path, UriKind.Relative);

    private static Dictionary<string, object?> Form(int installations = 50, bool yearly = false, int total = 299_00, string? renews = null) => new()
    {
        ["installations"] = installations,
        ["yearly"] = yearly,
        ["total"] = total,
        ["company"] = "  Przykładowa   Firma sp. z o.o. ",
        ["taxId"] = "PL 526-104-08-28",
        ["street"] = "ul. Prosta 1",
        ["postalCode"] = "00-001",
        ["city"] = "Warszawa",
        ["country"] = "PL",
        ["email"] = "biuro@example.test",
        ["lang"] = "pl",
        ["terms"] = "1.0",
        ["renews"] = renews,
    };

    private static Dictionary<string, object?> With(Dictionary<string, object?> form, string field, object? value)
    {
        form[field] = value;
        return form;
    }

    private static async Task<(HttpStatusCode Status, JsonNode? Body)> PostAsync(TestShop shop, string path, object body)
    {
        using var client = shop.Visitor();
        using var response = await client.PostAsJsonAsync(U(path), body);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length > 0 ? JsonNode.Parse(text) : null);
    }

    private static async Task<JsonNode> OrderAsync(TestShop shop, string token)
    {
        using var client = shop.Visitor();
        return (await client.GetFromJsonAsync<JsonNode>(U($"/orders/{token}")))!;
    }

    /// <summary>Orders and returns the order's token and Stripe's name of the checkout.</summary>
    private static async Task<(string Token, string Checkout)> BuyAsync(TestShop shop, Dictionary<string, object?>? form = null)
    {
        var (status, body) = await PostAsync(shop, "/orders", form ?? Form());
        Assert.True(status == HttpStatusCode.OK, body?.ToJsonString());
        return (shop.Stripe.Asked.Last(a => a.Path == "/v1/checkout/sessions").Form["client_reference_id"], ((string)body!["url"]!).Split('/')[^1]);
    }

    private static string Paid(string token) =>
        """{"type":"checkout.session.completed","data":{"object":{"object":"checkout.session","client_reference_id":"TOKEN"}}}""".Replace("TOKEN", token, StringComparison.Ordinal);

    private static LicenseTerms Terms(TestShop shop, string? key)
    {
        Assert.True(LicenseKey.TryRead(key, [shop.PublicKey], out var terms));
        return terms;
    }

    private static async Task LettersAsync(TestShop shop, int count)
    {
        for (var i = 0; i < 100 && shop.Mail.Letters.Count < count; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(count, shop.Mail.Letters.Count);
    }

    private static async Task<string?> RenewAsync(TestShop shop, string number)
    {
        var (status, body) = await PostAsync(shop, "/renew", new { number });
        Assert.Equal(body is null ? HttpStatusCode.NoContent : HttpStatusCode.OK, status);
        return (string?)body?["key"];
    }

    [Fact]
    public async Task A_month_is_paid_for_and_brings_a_key_a_letter_and_a_notice_and_the_next_month_a_newer_key()
    {
        await using var shop = new TestShop();
        var (token, checkout) = await BuyAsync(shop);

        // What Stripe was asked for: a fixed version, the amount the buyer saw, in PLN only, and no second page for one order.
        var asked = shop.Stripe.Asked.Single();
        Assert.Equal(StripeOperator.ApiVersion, asked.Version);
        Assert.Equal(token, asked.Once);
        Assert.Equal(("subscription", "29900", "pln", "month", "false", "biuro@example.test"), (asked.Form["mode"], asked.Form["line_items[0][price_data][unit_amount]"],
            asked.Form["line_items[0][price_data][currency]"], asked.Form["line_items[0][price_data][recurring][interval]"], asked.Form["adaptive_pricing[enabled]"], asked.Form["customer_email"]));
        Assert.Equal($"https://site.example.test/pl/kup.html#order={token}", asked.Form["success_url"]);

        // Coming back proves nothing, and neither does a notice that says "completed".
        Assert.Null((string?)(await OrderAsync(shop, token))["key"]);
        Assert.Equal(HttpStatusCode.OK, await shop.NoticeAsync(Paid(token)));
        Assert.False((bool)(await OrderAsync(shop, token))["paid"]!);
        Assert.Empty(shop.Mail.Letters);

        var until = shop.Time.GetUtcNow().AddMonths(1);
        shop.Stripe.PayMonth(checkout, until, shop.Time.GetUtcNow());
        Assert.Equal(HttpStatusCode.OK, await shop.NoticeAsync(Paid(token)));
        var order = await OrderAsync(shop, token);
        var first = Terms(shop, (string?)order["key"]);
        Assert.Equal(("Przykładowa Firma sp. z o.o.", 50, new DateOnly(2027, 3, 17), (string)order["number"]!), (first.Company, first.Installations, first.ValidUntil, first.Number));
        Assert.Equal("5261040828", (string?)order["buyer"]!["taxId"]);
        await LettersAsync(shop, 2);
        var (toBuyer, toOwner) = (shop.Mail.Letters.Single(l => l.To == "biuro@example.test").Text, shop.Mail.Letters.Single(l => l.To == "seller@example.test").Text);
        Assert.Contains((string)order["key"]!, toBuyer, StringComparison.Ordinal);
        Assert.Contains($"{TestShop.Url}/manage/{token}", toBuyer, StringComparison.Ordinal);
        Assert.Contains("# Regulamin zakupu Aftory przez internet", toBuyer, StringComparison.Ordinal);
        Assert.Contains("# Umowa komercyjna Aftory", toBuyer, StringComparison.Ordinal);
        Assert.Contains("5261040828", toOwner, StringComparison.Ordinal);
        Assert.DoesNotContain((string)order["key"]!, toOwner, StringComparison.Ordinal);

        // The same notice again changes nothing.
        Assert.Equal(HttpStatusCode.OK, await shop.NoticeAsync(Paid(token)));
        Assert.Equal((string)order["key"]!, await RenewAsync(shop, first.Number));

        // The next month, told about by an invoice; the order is found by its subscription, in the shape of today's Stripe.
        shop.Time.Pass(until - shop.Time.GetUtcNow());
        shop.Stripe.PayMonth(checkout, until.AddMonths(1), shop.Time.GetUtcNow());
        Assert.Equal(HttpStatusCode.OK, await shop.NoticeAsync("""{"type":"invoice.paid","data":{"object":{"object":"invoice","id":"in_2","parent":{"subscription_details":{"subscription":"sub_X"}}}}}""".Replace("sub_X", $"sub_{checkout}", StringComparison.Ordinal)));
        var second = Terms(shop, await RenewAsync(shop, first.Number));
        Assert.Equal((first.Number, new DateOnly(2027, 4, 17)), (second.Number, second.ValidUntil));
        Assert.True(second.IssuedAt > first.IssuedAt);
        await LettersAsync(shop, 4);

        using var client = shop.Visitor();
        using var manage = await client.GetAsync(U($"/manage/{token}"));
        Assert.Equal($"https://billing.stripe.test/cus_{checkout}", manage.Headers.Location?.ToString());

        // Nobody pays any more: the key stays until its last day, then there is nothing newer.
        shop.Time.Pass(TimeSpan.FromDays(37));
        Assert.NotNull(await RenewAsync(shop, first.Number));
        shop.Time.Pass(TimeSpan.FromDays(2));
        Assert.Null(await RenewAsync(shop, first.Number));
    }

    [Fact]
    public async Task A_year_is_paid_once_and_extended_only_by_the_buyer_near_its_end()
    {
        await using var shop = new TestShop(settings: ("VatPercent", "23"));
        var (token, checkout) = await BuyAsync(shop, Form(200, true, 943459));
        Assert.Equal("payment", shop.Stripe.Asked[0].Form["mode"]);
        Assert.DoesNotContain(shop.Stripe.Asked[0].Form.Keys, k => k.Contains("recurring", StringComparison.Ordinal) || k.StartsWith("subscription_data", StringComparison.Ordinal));
        shop.Stripe.PayOnce(checkout);
        await shop.NoticeAsync(Paid(token));
        await LettersAsync(shop, 2);
        var order = await OrderAsync(shop, token);
        var number = (string)order["number"]!;
        Assert.Equal("2028-02-10", (string?)order["paidUntil"]);
        Assert.False((bool)order["canRenew"]!);
        Assert.Equal("not_renewable", (string?)(await PostAsync(shop, "/orders", Form(200, true, 943459, token))).Body!["error"]);
        await shop.Sales.RoundAsync(default);
        Assert.Equal(2, shop.Mail.Letters.Count);

        // Thirty days before the end: one reminder, however often the round runs, also after a restart.
        shop.Time.Pass(new DateTimeOffset(2028, 1, 11, 9, 0, 0, TimeSpan.Zero) - shop.Time.GetUtcNow());
        await shop.Sales.RoundAsync(default);
        await shop.RestartAsync();
        await shop.Sales.RoundAsync(default);
        await LettersAsync(shop, 3);
        Assert.Contains($"#order={token}", shop.Mail.Letters.Last().Text, StringComparison.Ordinal);

        // Extended early and with a larger plan: the same licence, and no day is lost.
        var (next, nextCheckout) = await BuyAsync(shop, Form(1000, true, 2360419, token));
        shop.Stripe.PayOnce(nextCheckout);
        await shop.NoticeAsync(Paid(next));
        var terms = Terms(shop, await RenewAsync(shop, number));
        Assert.Equal((number, 1000, new DateOnly(2029, 2, 17)), (terms.Number, terms.Installations, terms.ValidUntil));
        Assert.Equal("2029-02-10", (string?)(await OrderAsync(shop, token))["paidUntil"]);
        Assert.False((bool)(await OrderAsync(shop, token))["canRenew"]!);
    }

    [Fact]
    public async Task Only_stripe_can_send_a_notice_and_what_it_says_is_not_believed()
    {
        await using var shop = new TestShop();
        var (token, checkout) = await BuyAsync(shop);
        shop.Stripe.PayMonth(checkout, shop.Time.GetUtcNow().AddMonths(1), shop.Time.GetUtcNow());
        var before = shop.Stripe.Asked.Count;
        Assert.Equal(HttpStatusCode.BadRequest, await shop.NoticeAsync(Paid(token), "whsec_other"));
        Assert.Equal(HttpStatusCode.BadRequest, await shop.NoticeAsync(Paid(token), old: TimeSpan.FromMinutes(6)));
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(shop, "/stripe", new { })).Status);
        foreach (var other in new[] { "nonsense", "{}", """{"data":{"object":[]}}""", Paid(new string('a', 32)), """{"data":{"object":{"object":"invoice","subscription":"sub_other"}}}""" })
        {
            Assert.Equal(HttpStatusCode.OK, await shop.NoticeAsync(other));
        }

        Assert.Equal(before, shop.Stripe.Asked.Count);

        // Stripe tries again when we could not ask.
        shop.Stripe.Down = true;
        Assert.Equal(HttpStatusCode.BadGateway, await shop.NoticeAsync(Paid(token)));
        shop.Stripe.Down = false;
        Assert.Equal(HttpStatusCode.OK, await shop.NoticeAsync(Paid(token)));
        Assert.True((bool)(await OrderAsync(shop, token))["paid"]!);
    }

    [Fact]
    public async Task Lost_notices_and_letters_are_made_up_for_and_unpaid_orders_forgotten()
    {
        await using var shop = new TestShop();
        var (paid, checkout) = await BuyAsync(shop);
        var (unpaid, _) = await BuyAsync(shop);
        shop.Stripe.PayMonth(checkout, shop.Time.GetUtcNow().AddMonths(1), shop.Time.GetUtcNow());
        shop.Mail.Refuses = true;
        await shop.Sales.RoundAsync(default);
        Assert.Empty(shop.Mail.Letters);
        shop.Mail.Refuses = false;
        await shop.RestartAsync();
        await shop.Sales.RoundAsync(default);
        await shop.Sales.RoundAsync(default);
        await LettersAsync(shop, 2);
        Assert.Equal(2, Directory.GetFiles(shop.Orders).Length);

        shop.Time.Pass(TimeSpan.FromDays(4));
        await shop.Sales.RoundAsync(default);
        Assert.Equal([$"{paid}.json"], Directory.GetFiles(shop.Orders).Select(Path.GetFileName));
        using var client = shop.Visitor();
        using var gone = await client.GetAsync(U($"/orders/{unpaid}"));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        // The next month without any notice.
        shop.Time.Pass(TimeSpan.FromDays(24));
        shop.Stripe.PayMonth(checkout, shop.Time.GetUtcNow().AddMonths(1), shop.Time.GetUtcNow());
        await shop.Sales.RoundAsync(default);
        await LettersAsync(shop, 4);
    }

    [Fact]
    public async Task Passing_the_owners_quarter_threshold_warns_at_once_and_stops_no_order()
    {
        await using var shop = new TestShop(settings: ("QuarterAlert", "11137.50"));
        async Task<string> PaidNoticeAsync(int letters)
        {
            var (token, checkout) = await BuyAsync(shop, Form(200, true, 767040));
            shop.Stripe.PayOnce(checkout);
            await shop.NoticeAsync(Paid(token));
            await LettersAsync(shop, letters);
            return shop.Mail.Letters.Last(l => l.To == "seller@example.test").Text;
        }

        Assert.DoesNotContain("Próg", await PaidNoticeAsync(2), StringComparison.Ordinal);
        shop.Time.Pass(TimeSpan.FromHours(1));
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(shop.Time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw")).DateTime);
        var warning = $"15 340,80 zł. Próg 11 137,50 zł przekroczony {day:yyyy-MM-dd}.";
        Assert.Contains(warning, await PaidNoticeAsync(4), StringComparison.Ordinal);

        // The next order goes through too and names the same day.
        shop.Time.Pass(TimeSpan.FromDays(2));
        Assert.Contains($"23 011,20 zł. Próg 11 137,50 zł przekroczony {day:yyyy-MM-dd}.", await PaidNoticeAsync(6), StringComparison.Ordinal);

        // A new quarter in Poland starts from zero.
        shop.Time.Pass(TimeSpan.FromDays(92));
        await shop.Sales.RoundAsync(default);
        Assert.Equal((0L, null), shop.Sales.QuarterOf(shop.Time.GetUtcNow()));
        Assert.Equal((0L, null), shop.Sales.QuarterOf(new DateTimeOffset(2027, 3, 31, 22, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public async Task An_order_with_wrong_details_or_another_price_is_refused_before_stripe_hears_of_it()
    {
        await using var shop = new TestShop();
        foreach (var (field, value) in new (string, object?)[]
        {
            ("company", " "), ("company", new string('x', 201)), ("company", "a\u0007b"), ("street", null), ("city", ""), ("postalCode", ""), ("country", "DE"), ("country", "pl"),
            ("taxId", "5261040827"), ("taxId", "0000000000"), ("taxId", "526104082"), ("email", "biuro"), ("email", "Firma <biuro@example.test>"), ("email", "a@b.test,c@d.test"), ("terms", null), ("terms", "0.9"),
        })
        {
            var (status, body) = await PostAsync(shop, "/orders", With(Form(), field, value));
            Assert.True(status == HttpStatusCode.BadRequest && body!["fields"]!.AsArray().Any(f => (string?)f == field), $"{field}={value}: {status} {body?.ToJsonString()}");
        }

        foreach (var (field, value) in new (string, object?)[] { ("installations", 51), ("installations", 0), ("lang", "de"), ("renews", "../../etc/passwd") })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(shop, "/orders", With(Form(), field, value))).Status);
        }

        Assert.Equal("price", (string?)(await PostAsync(shop, "/orders", Form(total: 1))).Body!["error"]);
        Assert.Equal("price", (string?)(await PostAsync(shop, "/orders", Form(yearly: true))).Body!["error"]);
        Assert.Equal("not_renewable", (string?)(await PostAsync(shop, "/orders", Form(renews: new string('a', 32)))).Body!["error"]);
        Assert.Empty(shop.Stripe.Asked);
        Assert.Empty(Directory.GetFiles(shop.Orders));

        shop.Stripe.Down = true;
        Assert.Equal(HttpStatusCode.BadGateway, (await PostAsync(shop, "/orders", Form())).Status);
    }

    [Fact]
    public async Task Numbers_say_nothing_and_pages_answer_only_to_the_site()
    {
        await using var shop = new TestShop();
        foreach (var number in new[] { LicenseKey.NewNumber(), "1", "", null })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(shop, "/renew", new { number })).Status);
        }

        using var client = shop.Visitor();
        foreach (var (origin, allowed) in new[] { ("https://site.example.test", true), ("https://evil.example.test", false) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, U("/offer"));
            request.Headers.Add("Origin", origin);
            using var response = await client.SendAsync(request);
            Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
        }

        foreach (var path in new[] { "/orders", $"/orders/{new string('a', 32)}", "/orders/..%2F..%2Fshop", $"/manage/{new string('a', 32)}", $"/test-pay/{new string('a', 32)}" })
        {
            using var response = await client.GetAsync(U(path));
            Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, path);
        }
    }

    [Fact]
    public async Task Test_mode_goes_the_whole_way_without_stripe_and_its_keys_open_nothing()
    {
        await using var shop = new TestShop("test");
        var (_, body) = await PostAsync(shop, "/orders", Form());
        var page = new Uri((string)body!["url"]!).AbsolutePath;
        var token = page.Split('/')[^1];
        using var client = shop.Visitor();
        Assert.Contains("299,00 zł", await client.GetStringAsync(U(page)), StringComparison.Ordinal);
        for (var month = 1; month <= 2; month++)
        {
            using var paid = await client.PostAsync(U(page), null);
            Assert.Equal($"https://site.example.test/pl/kup.html#order={token}", paid.Headers.Location?.ToString());
            Assert.Equal($"2027-0{2 + month}-10", (string?)(await OrderAsync(shop, token))["paidUntil"]);
        }

        Assert.False(LicenseKey.TryRead((string?)(await OrderAsync(shop, token))["key"], [shop.PublicKey], out _));
        Assert.Empty(shop.Stripe.Asked);
        Assert.Equal(4, Directory.GetFiles(Path.Combine(shop.Orders, "..", "mail")).Length);
        using var notice = await client.PostAsync(U("/stripe"), null);
        Assert.Equal(HttpStatusCode.NotFound, notice.StatusCode);
    }

    [Theory]
    [InlineData("Operator", "")]
    [InlineData("StripeApiKey", "")]
    [InlineData("StripeWebhookSecret", "")]
    [InlineData("SigningPassphrase", "")]
    [InlineData("SigningPassphrase", "not the passphrase")]
    [InlineData("SmtpHost", "")]
    [InlineData("SellerAddress", "")]
    [InlineData("PublicUrl", "http://shop.example.test")]
    [InlineData("Countries", "Polska")]
    public void A_half_configured_shop_does_not_start(string setting, string value) =>
        Assert.ThrowsAny<InvalidOperationException>(() => new TestShop("stripe", (setting, value)));

    [Fact]
    public void Prices_are_the_ones_in_the_price_list()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Aftory.slnx")))
        {
            root = root.Parent!;
        }

        var list = File.ReadAllText(Path.Combine(root.FullName, "docs", "79_COMMERCIAL_TERMS.md")).Replace('\u00a0', ' ');
        foreach (var plan in Plans.Monthly.Keys)
        {
            var year = Mailer.Money(Plans.Net(plan, true), true);
            Assert.Contains($"| do {plan} | {Plans.Net(plan, false) / 100} zł | {(plan < 1000 ? year.Replace(" ", "", StringComparison.Ordinal).Replace("zł", " zł", StringComparison.Ordinal) : year)} |", list, StringComparison.Ordinal);
        }
    }
}

/// <summary>An Aftory whose build trusts the shop's key and asks the shop itself for newer ones.</summary>
public sealed class ShopApiFactory : PostgresApiFactory
{
    private sealed class ShopClock(TimeProvider time) : IClock
    {
        public DateTimeOffset UtcNow => time.GetUtcNow();
    }

    internal TestShop Shop { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.AddSingleton(new LicenseTrust([Shop.PublicKey], new Uri($"{TestShop.Url}/renew")));
            services.AddSingleton(new LicenseTransport(Shop.Wire));
            services.AddScoped(sp => new Licenses(sp.GetRequiredService<AftoryDbContext>(), sp.GetRequiredService<TenantScope>(), sp.GetRequiredService<AuditLog>(),
                new ShopClock(Shop.Time), sp.GetRequiredService<LicenseTrust>()));
        });
    }
}

/// <summary>PSCP-114 end to end: the key bought in the shop is pasted into a real Aftory once, and the next one arrives by itself.</summary>
public sealed class ShopRenewalTests(ShopApiFactory factory) : IClassFixture<ShopApiFactory>
{
    [Fact]
    public async Task Aftory_takes_the_bought_key_and_fetches_the_next_one_itself()
    {
        var shop = factory.Shop;
        await factory.EnsureMigratedAsync();
        var user = await factory.UserAsync("admin");
        await factory.TenantAsync(user);
        var admin = await factory.SessionAsync(user);
        var renewal = factory.Services.GetRequiredService<LicenseRenewal>();

        using var visitor = shop.Visitor();
        using var ordered = await visitor.PostAsJsonAsync(new Uri("/orders", UriKind.Relative), new
        {
            installations = 50,
            yearly = false,
            total = 299_00,
            company = "Firma",
            taxId = "5261040828",
            street = "Prosta 1",
            postalCode = "00-001",
            city = "Warszawa",
            country = "PL",
            email = "biuro@example.test",
            lang = "pl",
            terms = "1.0",
        });
        ordered.EnsureSuccessStatusCode();
        var token = shop.Stripe.Asked[0].Form["client_reference_id"];
        shop.Stripe.PayMonth("cs_1", shop.Time.GetUtcNow().AddMonths(1), shop.Time.GetUtcNow());
        var key = (string?)(await visitor.GetFromJsonAsync<JsonNode>(new Uri($"/orders/{token}", UriKind.Relative)))!["key"];

        using var pasted = await admin.PutAsJsonAsync(new Uri("/api/v1/license/key", UriKind.Relative), new { key });
        Assert.True(pasted.IsSuccessStatusCode, await pasted.Content.ReadAsStringAsync());
        Assert.Equal(LicenseRenewalOutcome.UpToDate, await renewal.RunDueAsync(default));

        shop.Time.Pass(TimeSpan.FromDays(28));
        shop.Stripe.PayMonth("cs_1", shop.Time.GetUtcNow().AddMonths(1), shop.Time.GetUtcNow());
        await shop.Sales.RoundAsync(default);
        Assert.Equal(LicenseRenewalOutcome.Renewed, await renewal.RunDueAsync(default));
        var license = (await admin.GetFromJsonAsync<JsonNode>(new Uri("/api/v1/license", UriKind.Relative)))!;
        Assert.Equal(("2027-04-17", "renewed"), ((string?)license["key"]!["validUntil"], (string?)license["key"]!["source"]));
    }
}
