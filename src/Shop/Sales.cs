// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using Aftory.Domain.Licensing;

namespace Aftory.Shop;

/// <summary>Signs licence keys. In test mode the pair is made up at the start, so no real Aftory accepts its keys.</summary>
internal sealed class Signer : IDisposable
{
    private readonly ECDsa _key;

    public Signer(ShopOptions options)
    {
        _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (!options.IsTest)
        {
            try
            {
                _key.ImportFromEncryptedPem(File.ReadAllText(options.SigningKeyPath), options.SigningPassphrase);
            }
            catch (Exception ex) when (ex is ArgumentException or CryptographicException)
            {
                throw new InvalidOperationException("The signing key could not be opened: wrong passphrase, or not a file from aftory-license keygen.", ex);
            }
        }
    }

    public string PublicKey => _key.ExportSubjectPublicKeyInfoPem();

    public string Sign(LicenseTerms terms) => LicenseKey.Sign(terms, _key);

    public void Dispose() => _key.Dispose();
}

internal enum Refusal
{
    /// <summary>The price on the page is not the price here: one of the two is out of date.</summary>
    Price,
    /// <summary>The order would pass the owner's limit for this quarter.</summary>
    Closed,
    /// <summary>The licence to be extended is unknown or still has a long time to run.</summary>
    NotRenewable,
}

/// <summary>Orders, payments and the keys they buy (docs/110 §2).</summary>
internal sealed partial class Sales(OrderStore orders, IPaymentOperator payments, Signer signer, Mailer mailer, ShopOptions options, TimeProvider time, ILogger<Sales> logger) : IDisposable
{
    /// <summary>The key outlives the paid period by this much: a card is retried for some days and Aftory asks once a day.</summary>
    public const int SpareDays = 7;

    /// <summary>A paid year can be extended this long before its end, and the buyer is told about it then.</summary>
    public const int RenewableDays = 30;

    private static readonly TimeSpan CheckoutOpen = TimeSpan.FromHours(2);
    private static readonly TimeSpan KeepUnpaid = TimeSpan.FromDays(3);
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");

    /// <summary>One change at a time: a notice, the hourly round and a buyer coming back can all report the same payment.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<(string? Url, Refusal? Refusal)> OrderAsync(int installations, bool yearly, int total, Buyer buyer, string lang, string terms, string? renews, CancellationToken ct)
    {
        var net = Plans.Net(installations, yearly);
        var vat = buyer.Country == "PL" ? Plans.Vat(net, options.VatPercent) : 0;
        if (net + vat != total)
        {
            return (null, Refusal.Price);
        }

        var now = time.GetUtcNow();
        var number = LicenseKey.NewNumber();
        if (renews is not null)
        {
            if (orders.Find(renews) is not { } before || !CanRenew(before))
            {
                return (null, Refusal.NotRenewable);
            }

            number = before.Number;
        }

        var order = new Order(Order.NewToken(), number, installations, yearly, net, vat, buyer, lang, terms, now);
        await _gate.WaitAsync(ct);
        try
        {
            if (!HasRoom(net))
            {
                return (null, Refusal.Closed);
            }

            await orders.SaveAsync(order);
        }
        finally
        {
            _gate.Release();
        }

        // Outside the gate: Stripe may take seconds. The order without a checkout is forgotten like every unpaid one.
        var (checkout, url) = await payments.StartAsync(order, now + CheckoutOpen, ct);
        await orders.SaveAsync(order with { Checkout = checkout });
        return (url, null);
    }

    /// <summary>Whether the order can be followed by a new one for the same licence.</summary>
    public bool CanRenew(Order order)
    {
        var last = orders.OfLicense(order.Number).Where(o => o.PaidUntil is not null).MaxBy(o => o.PaidUntil);
        // A running monthly subscription renews itself; only when it has ended is there something to extend.
        return last is not null && Today >= last.PaidUntil!.Value.AddDays(last.Yearly ? -RenewableDays : 1);
    }

    /// <summary>Whether an order of this value fits under the owner's limit, counting payment pages that are still open.</summary>
    public bool HasRoom(int net)
    {
        var openSince = time.GetUtcNow() - CheckoutOpen;
        return options.MaxSalesPerQuarter == 0
            || SoldThisQuarter() + orders.All.Where(o => o.Payments.Count == 0 && o.CreatedAt > openSince).Sum(o => (long)o.Net) + net <= options.MaxSalesPerQuarter * 100L;
    }

    /// <summary>Net grosze received in the current calendar quarter in Poland.</summary>
    public long SoldThisQuarter()
    {
        var quarter = Quarter(time.GetUtcNow());
        return orders.All.SelectMany(o => o.Payments).Where(p => Quarter(p.PaidAt) == quarter).Sum(p => (long)p.Net);
    }

    /// <summary>The newest key of a licence, while it is still worth anything.</summary>
    public string? NewestKey(string number)
    {
        var newest = orders.OfLicense(number).SelectMany(o => o.Payments).MaxBy(p => p.IssuedAt);
        return newest is not null && newest.PaidUntil.AddDays(SpareDays) >= Today ? newest.Key : null;
    }

    /// <summary>Asks the operator what has been paid and issues a key for every payment that has none yet.</summary>
    public async Task<Order> CatchUpAsync(string token, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var order = orders.Find(token) ?? throw new KeyNotFoundException();
            if (order.Checkout is null)
            {
                return order;
            }

            var state = await payments.StateAsync(order, ct);
            var changed = order with { Subscription = state.Subscription ?? order.Subscription, Customer = state.Customer ?? order.Customer };
            foreach (var received in state.Received.Where(r => order.Payments.All(p => p.Id != r.Id)).OrderBy(r => r.PaidUntil))
            {
                changed = changed with { Payments = [.. changed.Payments, Issue(changed, received)] };
            }

            if (changed != order)
            {
                await orders.SaveAsync(changed);
                if (changed.Payments.Count > order.Payments.Count)
                {
                    LogPaid(logger, changed.Number, changed.Installations, changed.PaidUntil!.Value);
                }
            }

            return changed;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Sends what has not been sent. A letter that does not leave is tried again in the next round.</summary>
    public async Task TellAsync(string token, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (orders.Find(token) is not { } order)
            {
                return;
            }

            foreach (var payment in order.Payments.Where(p => p.BuyerToldAt is null || p.OwnerToldAt is null))
            {
                if (payment.BuyerToldAt is null && await mailer.TryKeyAsync(order, payment, ct))
                {
                    order = await MarkAsync(order, payment.Id, p => p with { BuyerToldAt = time.GetUtcNow() });
                }

                if (payment.OwnerToldAt is null && await mailer.TryNoticeAsync(order, payment, SoldThisQuarter(), ct))
                {
                    order = await MarkAsync(order, payment.Id, p => p with { OwnerToldAt = time.GetUtcNow() });
                }
            }

            if (order is { Yearly: true, RemindedAt: null } && CanRenew(order) && order.PaidUntil >= Today
                && orders.OfLicense(order.Number).All(o => o.PaidUntil is null || o.PaidUntil <= order.PaidUntil)
                && await mailer.TryReminderAsync(order, ct))
            {
                await orders.SaveAsync(order with { RemindedAt = time.GetUtcNow() });
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// The round that makes up for lost notices: asks about payment pages opened lately and about months near their end, sends
    /// letters that wait and forgets orders nobody paid for.
    /// </summary>
    public async Task RoundAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        foreach (var order in orders.All)
        {
            var unpaid = order.Payments.Count == 0;
            var monthEnds = !order.Yearly && order.PaidUntil is { } until && Today >= until.AddDays(-1) && Today <= until.AddDays(30);
            if (unpaid || monthEnds)
            {
                try
                {
                    var asked = await CatchUpAsync(order.Token, ct);
                    if (asked.Payments.Count == 0 && now > order.CreatedAt + KeepUnpaid)
                    {
                        orders.Forget(asked);
                        continue;
                    }
                }
                catch (OperatorException ex)
                {
                    LogOperator(logger, order.Number, ex.Message);
                }
            }

            await TellAsync(order.Token, ct);
        }
    }

    public void Dispose() => _gate.Dispose();

    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    private static (int Year, int Quarter) Quarter(DateTimeOffset at)
    {
        var local = TimeZoneInfo.ConvertTime(at, Warsaw);
        return (local.Year, (local.Month - 1) / 3);
    }

    private Payment Issue(Order order, Received received)
    {
        var now = time.GetUtcNow();
        var ofLicense = orders.OfLicense(order.Number).SelectMany(o => o.Payments).Concat(order.Payments).ToList();
        DateOnly until;
        if (received.PaidUntil is { } end)
        {
            until = DateOnly.FromDateTime(end.UtcDateTime);
        }
        else
        {
            // A year paid early starts where the last one ends, so nobody loses days by being early.
            var running = ofLicense.Count == 0 ? Today : ofLicense.Max(p => p.PaidUntil);
            until = (running > Today ? running : Today).AddYears(1);
        }

        // Aftory takes only a key issued later than the one it has, and keys are issued to the second.
        var issued = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        if (ofLicense.Count > 0 && ofLicense.Max(p => p.IssuedAt) is var last && issued <= last)
        {
            issued = last.AddSeconds(1);
        }

        var key = signer.Sign(new LicenseTerms(order.Number, order.Buyer.Company, order.Installations, until.AddDays(SpareDays), issued));
        return new Payment(received.Id, order.Net, received.PaidAt ?? now, until, issued, key);
    }

    private async Task<Order> MarkAsync(Order order, string id, Func<Payment, Payment> change)
    {
        var marked = order with { Payments = [.. order.Payments.Select(p => p.Id == id ? change(p) : p)] };
        await orders.SaveAsync(marked);
        return marked;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Licence {Number} for {Installations} installations is paid until {Until}")]
    private static partial void LogPaid(ILogger logger, string number, int installations, DateOnly until);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not ask about licence {Number}: {Reason}")]
    private static partial void LogOperator(ILogger logger, string number, string reason);
}

/// <summary>Runs the round every quarter of an hour.</summary>
internal sealed partial class SalesWorker(Sales sales, TimeProvider time, ILogger<SalesWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15), time);
        do
        {
            try
            {
                await sales.RoundAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The round over orders failed; trying again in 15 minutes")]
    private static partial void LogFailed(ILogger logger, Exception ex);
}
