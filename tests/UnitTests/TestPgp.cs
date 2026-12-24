// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace Aftory.UnitTests;

/// <summary>An organisation's signing key made for one test run: Aftory only ever gets the public half and the signatures.</summary>
internal sealed class TestPgp
{
    private readonly PgpSecretKeyRing _ring;

    public TestPgp(DateTimeOffset? created = null, TimeSpan? validFor = null, bool secondKey = false, string owner = "Lab Org Security <security@example.test>")
    {
        var at = (created ?? DateTimeOffset.UtcNow.AddMinutes(-5)).UtcDateTime;
        var pair = Pair(at);
        var packets = new PgpSignatureSubpacketGenerator();
        packets.SetKeyFlags(false, PgpKeyFlags.CanCertify | PgpKeyFlags.CanSign);
        if (validFor is { } valid)
        {
            packets.SetKeyExpirationTime(false, (long)valid.TotalSeconds);
        }

        var generator = new PgpKeyRingGenerator(PgpSignature.PositiveCertification, pair, owner,
            SymmetricKeyAlgorithmTag.Null, Array.Empty<char>(), true, packets.Generate(), null, new SecureRandom());
        _ring = generator.GenerateSecretKeyRing();
        var publicKeys = new MemoryStream();
        using (var armour = new ArmoredOutputStream(publicKeys))
        {
            generator.GeneratePublicKeyRing().Encode(armour);
            if (secondKey)
            {
                new PgpKeyRingGenerator(PgpSignature.PositiveCertification, Pair(at), "Someone else <other@example.test>", SymmetricKeyAlgorithmTag.Null, Array.Empty<char>(), true,
                    null, null, new SecureRandom()).GeneratePublicKeyRing().Encode(armour);
            }
        }

        PublicKey = Encoding.ASCII.GetString(publicKeys.ToArray());
    }

    public string PublicKey { get; }

    public string Sign(byte[] document, HashAlgorithmTag hash = HashAlgorithmTag.Sha512)
    {
        var secret = _ring.GetSecretKey();
        var generator = new PgpSignatureGenerator(secret.PublicKey.Algorithm, hash);
        generator.InitSign(PgpSignature.BinaryDocument, secret.ExtractPrivateKey([]));
        generator.Update(document);
        var output = new MemoryStream();
        using (var armour = new ArmoredOutputStream(output))
        {
            generator.Generate().Encode(armour);
        }

        return Encoding.ASCII.GetString(output.ToArray());
    }

    private static PgpKeyPair Pair(DateTime at)
    {
        var keys = new Ed25519KeyPairGenerator();
        keys.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        return new PgpKeyPair(PublicKeyAlgorithmTag.EdDsa_Legacy, keys.GenerateKeyPair(), at);
    }
}
