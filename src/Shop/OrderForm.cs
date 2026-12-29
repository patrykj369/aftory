// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net.Mail;

namespace Aftory.Shop;

/// <summary>What the page sends. <c>Total</c> is the amount in grosze the buyer saw; <c>Renews</c> the order being extended.</summary>
internal sealed record OrderForm(int Installations, bool Yearly, int Total, string? Company, string? TaxId, string? Street, string? PostalCode, string? City, string? Country, string? Email, string? Lang, string? Terms, string? Renews)
{
    /// <summary>The version of the purchase terms and the agreement in force; the page names the one it showed.</summary>
    public const string TermsInForce = "1.0";

    /// <summary>The buyer with spaces tidied, or the names of the fields that are wrong.</summary>
    public (Buyer? Buyer, List<string> Wrong) Read(ShopOptions options)
    {
        var wrong = new List<string>();
        string Field(string name, string? value, int max)
        {
            var text = string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (text.Length is 0 || text.Length > max || text.Any(char.IsControl))
            {
                wrong.Add(name);
            }

            return text;
        }

        var buyer = new Buyer(Field("company", Company, 200), Field("taxId", TaxId, 30), Field("street", Street, 200), Field("postalCode", PostalCode, 20), Field("city", City, 100), Field("country", Country, 2), Field("email", Email, 200));
        if (!options.CountryList.Contains(buyer.Country, StringComparer.Ordinal))
        {
            wrong.Add("country");
        }

        if (buyer.Country == "PL")
        {
            buyer = buyer with { TaxId = Nip(buyer.TaxId) ?? "" };
            if (buyer.TaxId.Length == 0)
            {
                wrong.Add("taxId");
            }
        }

        if (!MailAddress.TryCreate(buyer.Email, out var address) || address.Address != buyer.Email || buyer.Email.Any(c => c is <= ' ' or > '~'))
        {
            wrong.Add("email");
        }

        if (!IsPlan)
        {
            wrong.Add("plan");
        }

        if (Terms != TermsInForce)
        {
            wrong.Add("terms");
        }

        return wrong.Count == 0 ? (buyer, wrong) : (null, [.. wrong.Distinct()]);
    }

    private bool IsPlan => Plans.Monthly.ContainsKey(Installations) && (Lang is "pl" or "en") && (Renews is null || Order.IsToken(Renews));

    /// <summary>Ten digits of a Polish tax number with a right check digit, or null.</summary>
    public static string? Nip(string text)
    {
        var digits = text.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (digits.StartsWith("PL", StringComparison.OrdinalIgnoreCase))
        {
            digits = digits[2..];
        }

        ReadOnlySpan<int> weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];
        if (digits.Length != 10 || !digits.All(char.IsAsciiDigit) || digits.All(c => c == '0'))
        {
            return null;
        }

        var sum = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            sum += weights[i] * (digits[i] - '0');
        }

        return sum % 11 == digits[9] - '0' ? digits : null;
    }
}
