// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;

namespace Aftory.Shop;

/// <summary>One payment that arrived and the licence key it bought.</summary>
internal sealed record Payment(string Id, int Net, DateTimeOffset PaidAt, DateOnly PaidUntil, DateTimeOffset IssuedAt, string Key)
{
    /// <summary>When the buyer's and the owner's e-mail left; null while they still have to.</summary>
    public DateTimeOffset? BuyerToldAt { get; init; }

    public DateTimeOffset? OwnerToldAt { get; init; }
}

/// <summary>Who buys, as it goes on the invoice and into the key.</summary>
internal sealed record Buyer(string Company, string TaxId, string Street, string PostalCode, string City, string Country, string Email);

/// <summary>
/// An order with everything paid on it. <see cref="Token"/> is random and opens the order for whoever has the link from the
/// e-mail. Amounts are in grosze.
/// </summary>
internal sealed record Order(string Token, string Number, int Installations, bool Yearly, int Net, int Vat, Buyer Buyer, string Lang, string Terms, DateTimeOffset CreatedAt)
{
    /// <summary>The operator's names for the checkout, the subscription and the customer.</summary>
    public string? Checkout { get; init; }

    public string? Subscription { get; init; }

    public string? Customer { get; init; }

    public IReadOnlyList<Payment> Payments { get; init; } = [];

    /// <summary>When the buyer was told that the paid year ends.</summary>
    public DateTimeOffset? RemindedAt { get; init; }

    public int Total => Net + Vat;

    public DateOnly? PaidUntil => Payments.Count == 0 ? null : Payments.Max(p => p.PaidUntil);

    public static string NewToken() => RandomNumberGenerator.GetHexString(32, lowercase: true);

    public static bool IsToken(string? value) => value is { Length: 32 } && value.All(char.IsAsciiHexDigitLower);
}

/// <summary>
/// Orders as one JSON file each, all of them in memory: there are few, and a copy of the directory is the whole backup. One
/// process owns the directory. A file is written whole or not at all, before anybody hears of the change.
/// </summary>
internal sealed class OrderStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _root;
    private readonly ConcurrentDictionary<string, Order> _orders = new(StringComparer.Ordinal);

    public OrderStore(ShopOptions options)
    {
        _root = Path.Combine(options.DataPath, "orders");
        Directory.CreateDirectory(_root);
        foreach (var file in Directory.EnumerateFiles(_root, "*.json"))
        {
            // An unreadable order stops the start: selling on without it could issue a key twice or forget one.
            var order = JsonSerializer.Deserialize<Order>(File.ReadAllBytes(file), Json) ?? throw new InvalidDataException($"{file} is empty.");
            _orders[order.Token] = order;
        }
    }

    public ICollection<Order> All => _orders.Values;

    public Order? Find(string token) => _orders.GetValueOrDefault(token);

    public IEnumerable<Order> OfLicense(string number) => _orders.Values.Where(o => o.Number == number);

    /// <summary>Not cancellable, for the same reason.</summary>
    public async Task SaveAsync(Order order)
    {
        var file = Path.Combine(_root, $"{order.Token}.json");
        var temp = file + ".tmp";
        await using (var stream = new FileStream(temp, Options(FileMode.Create)))
        {
            await JsonSerializer.SerializeAsync(stream, order, Json);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, file, overwrite: true);
        _orders[order.Token] = order;
    }

    public void Forget(Order order)
    {
        File.Delete(Path.Combine(_root, $"{order.Token}.json"));
        _orders.TryRemove(order.Token, out _);
    }

    private static FileStreamOptions Options(FileMode mode)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }
}
