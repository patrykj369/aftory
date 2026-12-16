// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Observation;

namespace Aftory.Measure;

/// <summary>
/// Signed offline reports (FR-047, docs/60): an ECDSA P-256 key pair made on the operator's machine, and the envelope
/// contracts/schemas/signed-report.v1.schema.json. The private key never leaves the file the operator chose; Aftory only
/// learns the public key, which an Administrator registers for the source.
/// </summary>
public static class OfflineSigning
{
    public const string Format = "aftory-signed-report-v1";
    public const string Algorithm = "ecdsa-p256-sha256";
    public const string OfflineKind = "offline-runtime";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static (string PrivatePem, string PublicPem) NewKeyPair()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportPkcs8PrivateKeyPem(), key.ExportSubjectPublicKeyInfoPem());
    }

    /// <summary>The bytes the signature covers: a context line with the format and key id, then the exact payload bytes.</summary>
    public static byte[] SignedBytes(Guid keyId, ReadOnlySpan<byte> payload)
    {
        var context = Encoding.UTF8.GetBytes($"{Format}\n{keyId:D}\n");
        var all = new byte[context.Length + payload.Length];
        context.CopyTo(all, 0);
        payload.CopyTo(all.AsSpan(context.Length));
        return all;
    }

    /// <summary>
    /// Signs the payload as it is, byte for byte. Only an offline-runtime event is signed: a live runtime event signed by an
    /// offline key would claim a channel it did not use.
    /// </summary>
    public static string Sign(byte[] payload, string privatePem, Guid keyId)
    {
        JsonNode? evt;
        try
        {
            evt = JsonNode.Parse(payload);
        }
        catch (JsonException)
        {
            throw new MeasurementException("The event is not JSON.");
        }

        if (evt is not JsonObject obj || obj["kind"]?.GetValueKind() != JsonValueKind.String || obj["kind"]!.GetValue<string>() != OfflineKind)
        {
            throw new MeasurementException("Only an offline-runtime event is signed (aftory-measure --sign-key writes one).");
        }

        using var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(privatePem);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            throw new MeasurementException("The key file is not an EC private key in PEM.");
        }

        if (key.KeySize != 256 || key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        {
            throw new MeasurementException("The key must be ECDSA P-256 (aftory-measure keygen).");
        }

        var signature = key.SignData(SignedBytes(keyId, payload), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var envelope = new JsonObject
        {
            ["format"] = Format,
            ["keyId"] = keyId.ToString("D"),
            ["algorithm"] = Algorithm,
            ["payload"] = Convert.ToBase64String(payload),
            ["signature"] = Convert.ToBase64String(signature),
        };
        return envelope.ToJsonString(Indented) + "\n";
    }

    /// <summary>Writes a new file only: a key or report is never overwritten, and a private key is readable by its owner only.</summary>
    public static void WriteNew(string path, string text, bool secret)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (secret && !OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var stream = new FileStream(path, options);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(text);
    }
}
