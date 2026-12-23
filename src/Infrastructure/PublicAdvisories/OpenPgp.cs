// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Crypto.Parameters;

namespace Aftory.Infrastructure.PublicAdvisories;

/// <summary>What a public key says about itself.</summary>
public sealed record OpenPgpKey(string Fingerprint, IReadOnlyList<string> UserIds, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt);

/// <summary>
/// Checks detached OpenPGP signatures (docs/82 §5). Only public keys and signatures are read: anything that holds a
/// private key is refused before it is parsed, so one pasted by mistake is neither stored nor logged.
/// </summary>
public static class OpenPgp
{
    public const int MaxKeyLength = 64 * 1024;
    public const int MaxSignatureLength = 16 * 1024;

    private const int MinRsaBits = 2048;

    private static readonly HashAlgorithmTag[] Hashes =
        [HashAlgorithmTag.Sha256, HashAlgorithmTag.Sha384, HashAlgorithmTag.Sha512, HashAlgorithmTag.Sha3_256, HashAlgorithmTag.Sha3_512];

    public static (OpenPgpKey? Key, string? Problem) ReadKey(string? armoured, DateTimeOffset now)
    {
        var (ring, problem) = Ring(armoured);
        if (ring is null)
        {
            return (null, problem);
        }

        var master = ring.GetPublicKey();
        var key = Describe(master);
        if (master.HasRevocation())
        {
            return (null, "This key is revoked.");
        }

        if (key.ExpiresAt is { } expires && expires <= now)
        {
            return (null, "This key has expired.");
        }

        return ring.GetPublicKeys().Any(k => MaySign(ring, k, now)) ? (key, null) : (null, "This key has no current signing key: RSA of at least 2048 bits, ECDSA or EdDSA.");
    }

    /// <summary>Null when <paramref name="signature"/> is a good signature of exactly these bytes by the organisation's key.</summary>
    public static string? SignatureProblem(string armouredKey, byte[] document, string? signature, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(document);
        var (ring, keyProblem) = Ring(armouredKey);
        if (ring is null)
        {
            return keyProblem;
        }

        if (ring.GetPublicKey() is var master && (master.HasRevocation() || Describe(master).ExpiresAt <= now))
        {
            return "The organisation's signing key is revoked or has expired.";
        }

        if (signature is null || signature.Length > MaxSignatureLength || !signature.TrimStart().StartsWith("-----BEGIN PGP SIGNATURE-----", StringComparison.Ordinal))
        {
            return "Not a detached OpenPGP signature. Use gpg --armor --detach-sign.";
        }

        try
        {
            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(Encoding.ASCII.GetBytes(signature.Trim() + "\n")));
            if (new PgpObjectFactory(input).NextPgpObject() is not PgpSignatureList { Count: > 0 } list)
            {
                return "Not a detached OpenPGP signature. Use gpg --armor --detach-sign.";
            }

            for (var i = 0; i < list.Count; i++)
            {
                var candidate = list[i];
                if (ring.GetPublicKey(candidate.KeyId) is not { } key)
                {
                    continue;
                }

                if (candidate.SignatureType != PgpSignature.BinaryDocument)
                {
                    return "The signature is not one of a file. Use gpg --armor --detach-sign.";
                }

                if (!Hashes.Contains(candidate.HashAlgorithm))
                {
                    return "The signature uses an outdated hash. SHA-256 or stronger is needed.";
                }

                if (!MaySign(ring, key, now))
                {
                    return "The key that made this signature may not sign: it is revoked, expired or too weak.";
                }

                candidate.InitVerify(key);
                candidate.Update(document);
                return candidate.Verify() ? null : "The signature does not match the prepared file. Sign exactly the file you downloaded.";
            }

            return "The signature was made with a different key than the organisation's.";
        }
        catch (Exception e) when (e is not OutOfMemoryException) // The library has many ways to say it cannot read something.
        {
            return "The signature cannot be read.";
        }
    }

    private static (PgpPublicKeyRing? Ring, string? Problem) Ring(string? armoured)
    {
        const string Expected = "Not an OpenPGP public key. Use gpg --armor --export.";
        if (string.IsNullOrWhiteSpace(armoured) || armoured.Length > MaxKeyLength)
        {
            return (null, Expected);
        }

        if (armoured.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "This is a private key. Aftory never needs it; it was not stored. Export only the public key: gpg --armor --export.");
        }

        if (!armoured.TrimStart().StartsWith("-----BEGIN PGP PUBLIC KEY BLOCK-----", StringComparison.Ordinal))
        {
            return (null, Expected);
        }

        try
        {
            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(Encoding.ASCII.GetBytes(armoured.Trim() + "\n")));
            var rings = new PgpPublicKeyRingBundle(input).GetKeyRings().ToList();
            return rings.Count == 1 ? (rings[0], null) : (null, "Exactly one public key is needed.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) // The library has many ways to say it cannot read something.
        {
            return (null, Expected);
        }
    }

    private static OpenPgpKey Describe(PgpPublicKey key) => new(Convert.ToHexString(key.GetFingerprint()), [.. key.GetUserIds()],
        new DateTimeOffset(DateTime.SpecifyKind(key.CreationTime, DateTimeKind.Utc)), Expiry(key));

    private static DateTimeOffset? Expiry(PgpPublicKey key) => key.GetValidSeconds() is > 0 and var seconds
        ? new DateTimeOffset(DateTime.SpecifyKind(key.CreationTime, DateTimeKind.Utc)).AddSeconds(seconds)
        : null;

    /// <summary>A key of the ring that may sign files now. A subkey counts only when the main key itself vouches for it.</summary>
    private static bool MaySign(PgpPublicKeyRing ring, PgpPublicKey key, DateTimeOffset now)
    {
        if (key.HasRevocation() || Expiry(key) <= now || !Strong(key))
        {
            return false;
        }

        var master = ring.GetPublicKey();
        var statements = key.IsMasterKey
            ? key.GetSignatures().Where(s => s.KeyId == master.KeyId && s.SignatureType is PgpSignature.PositiveCertification or PgpSignature.CasualCertification
                or PgpSignature.NoCertification or PgpSignature.DefaultCertification or PgpSignature.DirectKey)
            : key.GetSignaturesOfType(PgpSignature.SubkeyBinding).Where(s => s.KeyId == master.KeyId && Vouched(master, key, s));
        var latest = statements.OrderByDescending(s => s.CreationTime).FirstOrDefault();
        if (latest is null)
        {
            return false;
        }

        // Without key flags the algorithm alone decides, as older keys have none.
        var flags = latest.GetHashedSubPackets()?.GetKeyFlags() ?? 0;
        return flags == 0 ? key.IsMasterKey : (flags & PgpKeyFlags.CanSign) != 0;
    }

    private static bool Vouched(PgpPublicKey master, PgpPublicKey key, PgpSignature binding)
    {
        binding.InitVerify(master);
        return binding.VerifyCertification(master, key);
    }

    private static bool Strong(PgpPublicKey key) => key.Algorithm switch
    {
        PublicKeyAlgorithmTag.RsaGeneral or PublicKeyAlgorithmTag.RsaSign => key.GetKey() is RsaKeyParameters rsa && rsa.Modulus.BitLength >= MinRsaBits,
        PublicKeyAlgorithmTag.ECDsa or PublicKeyAlgorithmTag.EdDsa_Legacy or PublicKeyAlgorithmTag.Ed25519 or PublicKeyAlgorithmTag.Ed448 => true,
        _ => false,
    };
}
