// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Aftory.Shop;

/// <summary>
/// Money the operator has received for an order. PaidUntil is the end of the paid month; null for a payment made once, whose
/// end the shop works out itself.
/// </summary>
internal sealed record Received(string Id, DateTimeOffset? PaidAt, DateTimeOffset? PaidUntil);

/// <summary>What the operator knows about an order: the money received and its names for things.</summary>
internal sealed record OperatorState(IReadOnlyList<Received> Received, string? Subscription, string? Customer);

/// <summary>The operator did not answer, or refused. The order stays as it is and is asked about again.</summary>
internal sealed class OperatorException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The company that takes the money. The shop asks it what has been paid and believes nothing else: a notice from the
/// operator or a buyer coming back from the payment page is only a reason to ask.
/// </summary>
internal interface IPaymentOperator
{
    /// <summary>Opens a payment page for the order. A month renews itself; a year is paid once (agreement §8).</summary>
    Task<(string Checkout, string Url)> StartAsync(Order order, DateTimeOffset closesAt, CancellationToken ct);

    Task<OperatorState> StateAsync(Order order, CancellationToken ct);

    /// <summary>The operator's page where the buyer changes the card or ends the subscription.</summary>
    Task<string> ManageAsync(Order order, CancellationToken ct);
}

/// <summary>
/// Stripe over its REST API, without its library: four calls. The version is fixed, so a change at Stripe waits for a change
/// here.
/// </summary>
internal sealed class StripeOperator(HttpClient http, ShopOptions options) : IPaymentOperator
{
    public const string ApiVersion = "2026-09-30.endive";

    /// <summary>How old a notice may be; Stripe's own libraries use the same.</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    public async Task<(string Checkout, string Url)> StartAsync(Order order, DateTimeOffset closesAt, CancellationToken ct)
    {
        var pl = order.Lang == "pl";
        var form = new Dictionary<string, string>
        {
            ["mode"] = order.Yearly ? "payment" : "subscription",
            ["client_reference_id"] = order.Token,
            ["customer_email"] = order.Buyer.Email,
            ["locale"] = pl ? "pl" : "en",
            ["expires_at"] = closesAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            // The buyer agreed to an amount in PLN; Stripe would otherwise offer it converted to another currency.
            ["adaptive_pricing[enabled]"] = "false",
            ["line_items[0][quantity]"] = "1",
            ["line_items[0][price_data][currency]"] = "pln",
            ["line_items[0][price_data][unit_amount]"] = order.Total.ToString(CultureInfo.InvariantCulture),
            ["line_items[0][price_data][product_data][name]"] = pl ? $"Aftory, licencja do {order.Installations} aktywnych instalacji" : $"Aftory, license for up to {order.Installations} active installations",
            ["success_url"] = $"{options.BuyPage(order.Lang)}#order={order.Token}",
            ["cancel_url"] = $"{options.BuyPage(order.Lang)}?plan={order.Installations}&period={(order.Yearly ? "year" : "month")}",
        };
        if (order.Yearly)
        {
            form["payment_intent_data[description]"] = $"Aftory {order.Number}";
        }
        else
        {
            form["line_items[0][price_data][recurring][interval]"] = "month";
            form["subscription_data[description]"] = $"Aftory {order.Number}";
        }

        // The same order never opens two payment pages, also when the answer to the first question got lost.
        var session = await CallAsync(HttpMethod.Post, "checkout/sessions", form, order.Token, ct);
        return (Text(session, "id")!, Text(session, "url") ?? throw new OperatorException("Stripe opened no payment page."));
    }

    public async Task<OperatorState> StateAsync(Order order, CancellationToken ct)
    {
        var session = await CallAsync(HttpMethod.Get, $"checkout/sessions/{order.Checkout}", null, null, ct);
        var customer = Text(session, "customer");
        if (order.Yearly)
        {
            return new(Text(session, "payment_status") == "paid" ? [new(order.Checkout!, null, null)] : [], null, customer);
        }

        if (Text(session, "subscription") is not { } subscription)
        {
            return new([], null, customer);
        }

        // Paid invoices and not the period of the subscription: that one moves on before the money arrives.
        var paid = new List<Received>();
        var page = "";
        while (true)
        {
            var answer = await CallAsync(HttpMethod.Get, $"invoices?subscription={subscription}&status=paid&limit=100{page}", null, null, ct);
            var invoices = answer.GetProperty("data").EnumerateArray().ToList();
            paid.AddRange(invoices.Select(i => new Received(
                Text(i, "id")!,
                At(i.GetProperty("status_transitions").GetProperty("paid_at")),
                i.GetProperty("lines").GetProperty("data").EnumerateArray().Max(l => At(l.GetProperty("period").GetProperty("end"))))));
            if (invoices.Count == 0 || !answer.GetProperty("has_more").GetBoolean())
            {
                return new(paid, subscription, customer);
            }

            page = $"&starting_after={paid[^1].Id}";
        }
    }

    public async Task<string> ManageAsync(Order order, CancellationToken ct)
    {
        var form = new Dictionary<string, string> { ["customer"] = order.Customer!, ["return_url"] = $"{options.BuyPage(order.Lang)}#order={order.Token}" };
        return Text(await CallAsync(HttpMethod.Post, "billing_portal/sessions", form, null, ct), "url") ?? throw new OperatorException("Stripe opened no page.");
    }

    /// <summary>Whether Stripe sent this: HMAC-SHA256 over the time and the exact bytes, and not long ago.</summary>
    public static bool IsGenuine(string header, byte[] body, string secret, DateTimeOffset now)
    {
        var parts = header.Split(',').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToList();
        var time = parts.FirstOrDefault(p => p[0] == "t")?[1];
        if (!long.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out var sent) || Math.Abs(now.ToUnixTimeSeconds() - sent) > Tolerance.TotalSeconds)
        {
            return false;
        }

        byte[] signed = [.. Encoding.ASCII.GetBytes($"{time}."), .. body];
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signed);
        return parts.Any(p => p[0] == "v1" && p[1].Length == 64 && p[1].All(char.IsAsciiHexDigit) && CryptographicOperations.FixedTimeEquals(Convert.FromHexString(p[1]), expected));
    }

    /// <summary>
    /// The order a notice is about, or null. Only names are read from it, wherever the version of the sender puts them; what
    /// has been paid is asked for separately.
    /// </summary>
    public static Order? OrderOf(byte[] body, OrderStore orders)
    {
        try
        {
            using var notice = JsonDocument.Parse(body);
            var about = notice.RootElement.GetProperty("data").GetProperty("object");
            if (Text(about, "object") == "checkout.session")
            {
                return Text(about, "client_reference_id") is { } token ? orders.Find(token) : null;
            }

            var subscription = Text(about, "object") == "subscription" ? Text(about, "id") : Text(about, "subscription")
                ?? (about.TryGetProperty("parent", out var parent) && parent.ValueKind == JsonValueKind.Object
                    && parent.TryGetProperty("subscription_details", out var details) && details.ValueKind == JsonValueKind.Object ? Text(details, "subscription") : null);
            return subscription is null ? null : orders.All.FirstOrDefault(o => o.Subscription == subscription);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private async Task<JsonElement> CallAsync(HttpMethod method, string path, Dictionary<string, string>? form, string? once, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, new Uri($"{options.StripeUrl}/v1/{path}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.StripeApiKey);
            request.Headers.Add("Stripe-Version", ApiVersion);
            if (once is not null)
            {
                request.Headers.Add("Idempotency-Key", once);
            }

            request.Content = form is null ? null : new FormUrlEncodedContent(form);
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (response.IsSuccessStatusCode)
            {
                return body;
            }

            // The code and the parameter; the message of Stripe could repeat what the buyer typed.
            var error = body.TryGetProperty("error", out var e) ? e : default;
            throw new OperatorException($"Stripe answered {(int)response.StatusCode} to {path.Split('?')[0]}: {Text(error, "type")} {Text(error, "code")} {Text(error, "param")}".TrimEnd());
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new OperatorException("Stripe did not answer.", ex);
        }
    }

    private static string? Text(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static DateTimeOffset? At(JsonElement value) => value.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeSeconds(value.GetInt64()) : null;
}

/// <summary>
/// Pretends to be an operator, so that the whole purchase can be tried without an account and without money. A month can be
/// paid again on the same page, as if it had passed. Forgets everything on a restart, except what the shop wrote down.
/// </summary>
internal sealed class TestOperator(ShopOptions options, TimeProvider time) : IPaymentOperator
{
    private readonly ConcurrentDictionary<string, List<Received>> _paid = new(StringComparer.Ordinal);

    public Task<(string Checkout, string Url)> StartAsync(Order order, DateTimeOffset closesAt, CancellationToken ct) =>
        Task.FromResult(($"test_{order.Token}", options.At($"test-pay/{order.Token}")));

    public Task<OperatorState> StateAsync(Order order, CancellationToken ct) =>
        Task.FromResult(new OperatorState(_paid.TryGetValue(order.Token, out var paid) ? [.. paid] : [], order.Yearly ? null : $"sub_{order.Token}", $"cus_{order.Token}"));

    public Task<string> ManageAsync(Order order, CancellationToken ct) => Task.FromResult(options.At($"test-pay/{order.Token}"));

    public void Pay(Order order) => _paid.AddOrUpdate(order.Token, _ => [Next(order)], (_, list) => order.Yearly ? list : [.. list, Next(order)]);

    private Received Next(Order order)
    {
        var from = order.PaidUntil is { } until ? new DateTimeOffset(until, TimeOnly.MinValue, TimeSpan.Zero) : time.GetUtcNow();
        return new($"test_{order.Token}_{order.Payments.Count + 1}", time.GetUtcNow(), order.Yearly ? null : from.AddMonths(1));
    }
}
