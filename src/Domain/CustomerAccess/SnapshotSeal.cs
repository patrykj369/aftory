// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Buffers.Text;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Aftory.Domain.CustomerAccess;

/// <summary>
/// Encrypts a customer's snapshot (docs/84 §4): a JWE in compact form (RFC 7516) with a direct key, A256GCM and DEFLATE, so
/// that any JOSE library can check the format. The key comes from the secret by HKDF-SHA256. The page that opens it is
/// src/Web/src/viewer/seal.ts; both sides are tested against the same file in contracts/fixtures/customer-view.
/// </summary>
public static class SnapshotSeal
{
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    /// <summary>Crockford's Base32: no I, L, O or U, so a code survives being read out over the phone.</summary>
    private const string CodeAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly byte[] Info = "aftory customer view v1"u8.ToArray();
    private static readonly string Header = Base64Url.EncodeToString("""{"alg":"dir","enc":"A256GCM","zip":"DEF"}"""u8);

    /// <summary>The secret of a link: 256 random bits, only ever copied.</summary>
    public static string NewLinkSecret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(KeyBytes));

    /// <summary>The code of a file: 120 random bits in six groups of four, for passing on by phone.</summary>
    public static string NewFileCode() =>
        string.Join('-', RandomNumberGenerator.GetString(CodeAlphabet, 24).Chunk(4).Select(c => new string(c)));

    /// <summary>The slot on the portal: 128 random bits in lower-case hex.</summary>
    public static string NewPortalId() => RandomNumberGenerator.GetHexString(32, lowercase: true);

    public static string Seal(string secret, ReadOnlySpan<byte> document)
    {
        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(document);
        }

        var plain = packed.GetBuffer().AsSpan(0, (int)packed.Length);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagBytes];
        using var gcm = new AesGcm(Key(secret), TagBytes);
        gcm.Encrypt(nonce, plain, cipher, tag, Encoding.ASCII.GetBytes(Header));
        return $"{Header}..{Base64Url.EncodeToString(nonce)}.{Base64Url.EncodeToString(cipher)}.{Base64Url.EncodeToString(tag)}";
    }

    /// <summary>The document, or null when the secret is another one or a single character was changed.</summary>
    public static byte[]? Open(string secret, string sealedDocument)
    {
        var parts = sealedDocument.Split('.');
        if (parts.Length != 5 || parts[0] != Header || parts[1].Length != 0)
        {
            return null;
        }

        try
        {
            var cipher = Base64Url.DecodeFromChars(parts[3]);
            var plain = new byte[cipher.Length];
            using var gcm = new AesGcm(Key(secret), TagBytes);
            gcm.Decrypt(Base64Url.DecodeFromChars(parts[2]), cipher, Base64Url.DecodeFromChars(parts[4]), plain, Encoding.ASCII.GetBytes(parts[0]));
            using var deflate = new DeflateStream(new MemoryStream(plain), CompressionMode.Decompress);
            using var document = new MemoryStream();
            deflate.CopyTo(document);
            return document.ToArray();
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static byte[] Key(string secret) => HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret), KeyBytes, info: Info);
}
