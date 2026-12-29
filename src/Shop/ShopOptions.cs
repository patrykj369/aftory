// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Shop;

/// <summary>Settings of the shop (section <c>Shop</c>, docs/110 §5). Secrets come from files in the secrets directory.</summary>
internal sealed class ShopOptions
{
    /// <summary><c>stripe</c>, or <c>test</c>: payments are pretended and the keys open nothing in a real Aftory.</summary>
    public string Operator { get; init; } = "";

    /// <summary>The address of this service as buyers reach it, also with a path.</summary>
    public string PublicUrl { get; init; } = "";

    /// <summary>The address of the marketing site.</summary>
    public string SiteUrl { get; init; } = "";

    public string DataPath { get; init; } = "/data";

    public string StripeApiKey { get; init; } = "";

    public string StripeWebhookSecret { get; init; } = "";

    /// <summary>Changed only by tests.</summary>
    public string StripeUrl { get; init; } = "https://api.stripe.com";

    /// <summary>The shop's own key pair from <c>aftory-license keygen</c>, not the one the owner signs with by hand.</summary>
    public string SigningKeyPath { get; init; } = "/run/secrets/signing.private.pem";

    public string SigningPassphrase { get; init; } = "";

    /// <summary>Countries of buyers, two letters each, separated by commas. Every other country writes to the owner.</summary>
    public string Countries { get; init; } = "PL";

    /// <summary>VAT added for buyers in Poland; 0: none is added. Companies elsewhere settle the tax themselves.</summary>
    public int VatPercent { get; init; }

    /// <summary>Net PLN a calendar quarter above which the shop takes no further orders, so that sales do not outrun support; 0: no such limit. Months that renew themselves are not stopped, only counted.</summary>
    public int MaxSalesPerQuarter { get; init; }

    public string SellerName { get; init; } = "";

    public string SellerAddress { get; init; } = "";

    public string SellerTaxId { get; init; } = "";

    /// <summary>Where buyers write to, and where the notice of every payment goes.</summary>
    public string SellerEmail { get; init; } = "";

    public string SmtpHost { get; init; } = "";

    public int SmtpPort { get; init; } = 587;

    public bool SmtpStartTls { get; init; } = true;

    public string SmtpUser { get; init; } = "";

    public string SmtpPassword { get; init; } = "";

    public string MailFrom { get; init; } = "";

    public int OrdersPerAddressPerHour { get; init; } = 20;

    /// <summary>Take the client address from X-Forwarded-For. Only behind a proxy that sets it itself.</summary>
    public bool TrustForwardedHeaders { get; init; }

    public bool IsTest => Operator == "test";

    public string[] CountryList => Countries.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public string At(string path) => $"{PublicUrl.TrimEnd('/')}/{path}";

    /// <summary>The page of the site where a plan is bought, in the buyer's language.</summary>
    public string BuyPage(string lang) => $"{SiteUrl.TrimEnd('/')}/{(lang == "pl" ? "pl/kup.html" : "buy.html")}";

    /// <summary>A half configured shop would take money and give nothing, so it does not start.</summary>
    public ShopOptions Validated()
    {
        var wrong = new List<string>();
        void Need(bool ok, string what)
        {
            if (!ok)
            {
                wrong.Add(what);
            }
        }

        Need(Operator is "stripe" or "test", "Operator must be stripe or test");
        Need(IsAddress(PublicUrl), "PublicUrl must be a full https address");
        Need(IsAddress(SiteUrl), "SiteUrl must be a full https address");
        Need(CountryList.Length > 0 && CountryList.All(c => c.Length == 2 && c.All(char.IsAsciiLetterUpper)), "Countries must be codes such as PL,DE");
        Need(VatPercent is >= 0 and <= 30, "VatPercent is out of range");
        Need(MaxSalesPerQuarter >= 0, "MaxSalesPerQuarter is out of range");
        Need(SellerName.Length > 0 && SellerAddress.Length > 0 && SellerEmail.Contains('@', StringComparison.Ordinal), "SellerName, SellerAddress and SellerEmail are shown to the buyer and must be set");
        if (!IsTest)
        {
            Need(StripeApiKey.StartsWith("sk_", StringComparison.Ordinal) || StripeApiKey.StartsWith("rk_", StringComparison.Ordinal), "StripeApiKey is missing");
            Need(StripeWebhookSecret.StartsWith("whsec_", StringComparison.Ordinal), "StripeWebhookSecret is missing");
            Need(File.Exists(SigningKeyPath) && SigningPassphrase.Length > 0, "SigningKeyPath and SigningPassphrase are missing");
            Need(SmtpHost.Length > 0, "SmtpHost is missing: the key goes out by e-mail");
        }

        Need(SmtpHost.Length == 0 || MailFrom.Contains('@', StringComparison.Ordinal), "MailFrom is missing");
        return wrong.Count == 0 ? this : throw new InvalidOperationException($"The shop is not configured (docs/110 §5): {string.Join("; ", wrong)}.");
    }

    private bool IsAddress(string value) => Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Query.Length == 0 && url.Fragment.Length == 0
        && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && (IsTest || url.IsLoopback)));
}
