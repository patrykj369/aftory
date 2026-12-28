// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;

namespace Aftory.Connect;

/// <summary>
/// What the Connect screen hands over in one pasted text: the address of Aftory, the product and the test installation,
/// and two source credentials. One may register builds, the other may report what runs; neither can do both, so a leaked
/// build credential cannot claim that something runs (docs/38).
/// </summary>
internal sealed record SetupCode(Uri Address, string Product, string Installation, string Node, string BuildToken, string RuntimeToken, bool Polish)
{
    public const string Prefix = "aftory-setup-1.";
    public const string Variable = "AFTORY_SETUP_CODE";

    public static bool TryRead(string? text, out SetupCode? code)
    {
        code = null;
        var value = string.Concat((text ?? "").Where(c => !char.IsWhiteSpace(c)));
        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var body = value[Prefix.Length..].Replace('-', '+').Replace('_', '/');
            using var json = JsonDocument.Parse(Convert.FromBase64String(body.PadRight((body.Length + 3) / 4 * 4, '=')));
            string Get(string name) => json.RootElement.GetProperty(name).GetString() is { Length: > 0 } v ? v : throw new FormatException(name);
            var address = new Uri(Get("url"), UriKind.Absolute);
            if ((address.Scheme != Uri.UriSchemeHttps && !(address.Scheme == Uri.UriSchemeHttp && address.IsLoopback)) || address.UserInfo.Length > 0)
            {
                return false;
            }

            code = new(address, Get("product"), Get("installation"), Get("node"), Get("build"), Get("runtime"),
                json.RootElement.TryGetProperty("lang", out var lang) && lang.GetString() == "pl");
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or KeyNotFoundException or InvalidOperationException or DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Never the tokens, whoever prints it.</summary>
    public override string ToString() => $"{Address} {Product} {Installation}/{Node}";
}
