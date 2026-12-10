// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// The secret that encrypts the data-protection keys stored in the database (PSCP-059, docs/17 §2). The keys protect
/// session cookies and the stored integration API keys; with them in the database unencrypted, a database copy alone
/// would be enough to forge a session or read an integration key. The secret lives outside the database
/// (<c>DataProtection:KeyEncryptionKey</c>, 32 random bytes in Base64, in the instance's .env) and is backed up
/// separately from the database.
/// </summary>
/// <remarks>
/// Rotation: put the new secret in <c>KeyEncryptionKey</c> and the old one in <c>PreviousKeyEncryptionKeys:0</c>, then
/// run <c>Aftory.Api migrate</c>, which encrypts every stored key again with the new secret. Keys encrypted with a
/// secret that is in neither setting cannot be read: sessions end and integration keys must be entered again.
/// </remarks>
public sealed class KeyEncryptionKeys
{
    public const string Section = "DataProtection";

    private readonly List<(string Id, byte[] Key)> _keys;

    private KeyEncryptionKeys(List<(string Id, byte[] Key)> keys) => _keys = keys;

    public bool Configured => _keys.Count > 0;

    public (string Id, byte[] Key) Current => _keys[0];

    public byte[]? Find(string id) => _keys.FirstOrDefault(k => k.Id == id).Key;

    public static KeyEncryptionKeys From(IConfiguration configuration)
    {
        var section = configuration.GetSection(Section);
        var values = new List<string>();
        if (section["KeyEncryptionKey"] is { Length: > 0 } current)
        {
            values.Add(current);
        }

        values.AddRange(section.GetSection("PreviousKeyEncryptionKeys").GetChildren().Select(c => c.Value).OfType<string>().Where(v => v.Length > 0));
        return new KeyEncryptionKeys([.. values.Select(Parse)]);
    }

    private static (string Id, byte[] Key) Parse(string value)
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(value.Trim());
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("DataProtection:KeyEncryptionKey is not Base64 (generate one with: openssl rand -base64 32).");
        }

        if (key.Length != 32)
        {
            throw new InvalidOperationException("DataProtection:KeyEncryptionKey must be 32 bytes (generate one with: openssl rand -base64 32).");
        }

        return (Convert.ToHexStringLower(SHA256.HashData(key))[..16], key);
    }
}

/// <summary>AES-256-GCM over the key's secret element; the key id travels with it so an old secret can still decrypt.</summary>
public sealed class SecretXmlEncryptor(KeyEncryptionKeys keys) : IXmlEncryptor
{
    internal static readonly XName Root = "aftoryEncryptedKey";

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);
        var (id, key) = keys.Current;
        var plaintext = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        using (var aes = new AesGcm(key, tag.Length))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Encoding.ASCII.GetBytes(id));
        }

        CryptographicOperations.ZeroMemory(plaintext);
        var element = new XElement(Root,
            new XAttribute("keyId", id),
            new XAttribute("algorithm", "AES-256-GCM"),
            new XElement("nonce", Convert.ToBase64String(nonce)),
            new XElement("tag", Convert.ToBase64String(tag)),
            new XElement("value", Convert.ToBase64String(ciphertext)));
        return new EncryptedXmlInfo(element, typeof(SecretXmlDecryptor));
    }
}

/// <summary>Created by the data-protection system from the type name stored next to each encrypted key.</summary>
public sealed class SecretXmlDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);
        var keys = services.GetRequiredService<KeyEncryptionKeys>();
        var id = (string?)encryptedElement.Attribute("keyId") ?? throw new CryptographicException("The encrypted data-protection key has no keyId.");
        var key = keys.Find(id) ?? throw new CryptographicException(
            $"The data-protection key was encrypted with key encryption key {id}, which is not configured (DataProtection:KeyEncryptionKey or PreviousKeyEncryptionKeys).");
        var nonce = Convert.FromBase64String((string)encryptedElement.Element("nonce")!);
        var tag = Convert.FromBase64String((string)encryptedElement.Element("tag")!);
        var ciphertext = Convert.FromBase64String((string)encryptedElement.Element("value")!);
        var plaintext = new byte[ciphertext.Length];
        using (var aes = new AesGcm(key, tag.Length))
        {
            aes.Decrypt(nonce, ciphertext, tag, plaintext, Encoding.ASCII.GetBytes(id));
        }

        try
        {
            return XElement.Parse(Encoding.UTF8.GetString(plaintext));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}

/// <summary>Brings the stored keys under the current secret: plaintext ones from before PSCP-059, and ones under a previous secret.</summary>
public static class KeyEncryption
{
    private static readonly XNamespace Ns = "http://schemas.asp.net/2015/03/dataProtection";
    private static readonly XName EncryptedSecret = Ns + "encryptedSecret";
    private static readonly XName RequiresEncryption = Ns + "requiresEncryption";

    public static async Task<int> EncryptStoredKeysAsync(IServiceProvider services, string connectionString, CancellationToken ct)
    {
        var keys = services.GetRequiredService<KeyEncryptionKeys>();
        if (!keys.Configured)
        {
            return 0;
        }

        var encryptor = new SecretXmlEncryptor(keys);
        var decryptor = new SecretXmlDecryptor(services);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        var rows = new List<(int Id, string Xml)>();
        await using (var read = new NpgsqlCommand("SELECT id, xml FROM aftory.data_protection_keys ORDER BY id", connection))
        await using (var reader = await read.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                rows.Add((reader.GetInt32(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1)));
            }
        }

        var changed = 0;
        foreach (var (id, xml) in rows)
        {
            if (xml.Length == 0 || Reencrypt(XElement.Parse(xml), encryptor, decryptor, keys.Current.Id) is not { } updated)
            {
                continue;
            }

            await using var write = new NpgsqlCommand("UPDATE aftory.data_protection_keys SET xml = @xml WHERE id = @id", connection);
            write.Parameters.AddWithValue("xml", updated.ToString(SaveOptions.DisableFormatting));
            write.Parameters.AddWithValue("id", id);
            await write.ExecuteNonQueryAsync(ct);
            changed++;
        }

        return changed;
    }

    /// <summary>The key with every secret under the current key encryption key, or null when nothing had to change.</summary>
    internal static XElement? Reencrypt(XElement key, IXmlEncryptor encryptor, SecretXmlDecryptor decryptor, string currentId)
    {
        var changed = false;
        foreach (var wrapper in key.Descendants(EncryptedSecret).ToList())
        {
            var inner = wrapper.Elements().Single();
            if (inner.Name != SecretXmlEncryptor.Root)
            {
                throw new InvalidOperationException("A stored data-protection key is encrypted by another mechanism; it is left to the data-protection system.");
            }

            if ((string?)inner.Attribute("keyId") == currentId)
            {
                continue;
            }

            wrapper.ReplaceWith(Wrap(encryptor.Encrypt(decryptor.Decrypt(inner))));
            changed = true;
        }

        foreach (var secret in key.Descendants().Where(e => (string?)e.Attribute(RequiresEncryption) == "true").ToList())
        {
            secret.ReplaceWith(Wrap(encryptor.Encrypt(new XElement(secret))));
            changed = true;
        }

        return changed ? key : null;
    }

    // The layout XmlEncryptionExtensions writes and reads (Microsoft.AspNetCore.DataProtection).
    private static XElement Wrap(EncryptedXmlInfo info) =>
        new(EncryptedSecret, new XAttribute("decryptorType", info.DecryptorType.AssemblyQualifiedName!), info.EncryptedElement);
}
