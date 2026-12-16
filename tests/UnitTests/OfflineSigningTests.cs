// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Evidence;
using Aftory.Measure;
using MeasureCli = Aftory.Measure.Cli;

namespace Aftory.UnitTests;

/// <summary>
/// Signed offline reports (FR-047, PSCP-062): what aftory-measure signs is what Aftory verifies, byte for byte, and
/// nothing else verifies: not another key, not another key id, not a changed payload.
/// </summary>
public sealed class OfflineSigningTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aftory-offline-");

    public void Dispose() => _dir.Delete(recursive: true);

    private string P(string name) => Path.Combine(_dir.FullName, name);

    private static byte[] Event(string kind = "offline-runtime") => Encoding.UTF8.GetBytes(new JsonObject
    {
        ["schemaVersion"] = 1,
        ["eventId"] = "offline-a1-1",
        ["kind"] = kind,
        ["installationExternalId"] = "lab-cust-a-prod",
        ["nodeExternalId"] = "a1",
        ["observedAt"] = "2026-12-16T10:00:00.000Z",
    }.ToJsonString());

    private static OfflineReportKey Key(Guid id, string publicPem) => new()
    {
        Id = id,
        Name = "site",
        Algorithm = OfflineReportKey.EcdsaP256Sha256,
        PublicKey = OfflineReports.PublicKey(publicPem)!,
        Fingerprint = new string('0', 64),
    };

    private static SignedReport.Envelope Parse(string report)
    {
        var (envelope, issues) = SignedReport.Parse(Encoding.UTF8.GetBytes(report), 1 << 20);
        Assert.Empty(issues);
        return envelope!;
    }

    [Fact]
    public void A_report_signed_by_the_tool_verifies_with_its_key_and_id_only()
    {
        var (privatePem, publicPem) = OfflineSigning.NewKeyPair();
        var id = Guid.NewGuid();
        var payload = Event();
        var envelope = Parse(OfflineSigning.Sign(payload, privatePem, id));

        Assert.Equal(payload, envelope.Payload);
        Assert.Equal(64, envelope.Signature.Length);
        Assert.True(OfflineReports.Verify(Key(id, publicPem), envelope));

        // The id is part of what is signed: the same key registered twice would not share signatures.
        Assert.False(OfflineReports.Verify(Key(Guid.NewGuid(), publicPem), envelope with { KeyId = Guid.NewGuid() }));
        Assert.False(OfflineReports.Verify(Key(id, OfflineSigning.NewKeyPair().PublicPem), envelope));
        var tampered = (byte[])payload.Clone();
        tampered[^3] ^= 1;
        Assert.False(OfflineReports.Verify(Key(id, publicPem), envelope with { Payload = tampered }));
    }

    [Fact]
    public void Only_an_offline_runtime_event_is_signed_and_only_with_a_p256_private_key()
    {
        var (privatePem, _) = OfflineSigning.NewKeyPair();
        Assert.Throws<Aftory.Observation.MeasurementException>(() => OfflineSigning.Sign(Event("runtime"), privatePem, Guid.NewGuid()));
        Assert.Throws<Aftory.Observation.MeasurementException>(() => OfflineSigning.Sign("not json"u8.ToArray(), privatePem, Guid.NewGuid()));
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<Aftory.Observation.MeasurementException>(() => OfflineSigning.Sign(Event(), p384.ExportPkcs8PrivateKeyPem(), Guid.NewGuid()));
        Assert.Throws<Aftory.Observation.MeasurementException>(() => OfflineSigning.Sign(Event(), new string(PemEncoding.Write("PRIVATE KEY", [1, 2, 3])),
            Guid.NewGuid()));
    }

    [Fact]
    public void Aftory_registers_only_p256_public_keys()
    {
        using var rsa = RSA.Create(2048);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.NotNull(OfflineReports.PublicKey(p256.ExportSubjectPublicKeyInfoPem()));
        Assert.Null(OfflineReports.PublicKey(p256.ExportPkcs8PrivateKeyPem()));
        Assert.Null(OfflineReports.PublicKey(p384.ExportSubjectPublicKeyInfoPem()));
        Assert.Null(OfflineReports.PublicKey(rsa.ExportSubjectPublicKeyInfoPem()));
        Assert.Null(OfflineReports.PublicKey("-----BEGIN PUBLIC KEY-----\nnot base64\n-----END PUBLIC KEY-----"));
    }

    [Theory]
    [InlineData("[]", "$")]
    [InlineData("{\"format\":\"aftory-signed-report-v2\",\"keyId\":\"5f1f6f0e-0d1c-4c55-9d64-0f5b1f8f0b01\",\"algorithm\":\"ecdsa-p256-sha256\",\"payload\":\"e30=\",\"signature\":\"AA==\"}", "format")]
    [InlineData("{\"format\":\"aftory-signed-report-v1\",\"keyId\":\"x\",\"algorithm\":\"ecdsa-p256-sha256\",\"payload\":\"e30=\",\"signature\":\"AA==\"}", "keyId")]
    [InlineData("{\"format\":\"aftory-signed-report-v1\",\"keyId\":\"5f1f6f0e-0d1c-4c55-9d64-0f5b1f8f0b01\",\"algorithm\":\"rsa\",\"payload\":\"e30=\",\"signature\":\"AA==\"}", "algorithm")]
    [InlineData("{\"format\":\"aftory-signed-report-v1\",\"keyId\":\"5f1f6f0e-0d1c-4c55-9d64-0f5b1f8f0b01\",\"algorithm\":\"ecdsa-p256-sha256\",\"payload\":\"!!\",\"signature\":\"AA==\"}", "payload")]
    [InlineData("{\"format\":\"aftory-signed-report-v1\",\"keyId\":\"5f1f6f0e-0d1c-4c55-9d64-0f5b1f8f0b01\",\"algorithm\":\"ecdsa-p256-sha256\",\"payload\":\"e30=\",\"signature\":\"AA==\"}", "signature")]
    [InlineData("{\"format\":\"aftory-signed-report-v1\",\"keyId\":\"5f1f6f0e-0d1c-4c55-9d64-0f5b1f8f0b01\",\"algorithm\":\"ecdsa-p256-sha256\",\"payload\":\"e30=\",\"signature\":\"AA==\",\"verified\":true}", "verified")]
    public void A_malformed_envelope_names_the_field(string body, string path)
    {
        var (envelope, issues) = SignedReport.Parse(Encoding.UTF8.GetBytes(body), 1 << 20);
        Assert.Null(envelope);
        Assert.Contains(issues, i => i.Path == path);
    }

    [Fact]
    public async Task Keygen_writes_a_private_key_only_its_owner_reads_and_never_overwrites_and_sign_signs_the_file_as_it_is()
    {
        var output = new StringWriter();
        Assert.Equal(0, await MeasureCli.RunAsync(["keygen", "--out-private", P("site.key"), "--out-public", P("site.pub")], output, TextWriter.Null, null!,
            () => DateTimeOffset.UtcNow, CancellationToken.None));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(P("site.key")));
        }

        Assert.DoesNotContain("PRIVATE", output.ToString(), StringComparison.Ordinal);
        var before = await File.ReadAllTextAsync(P("site.key"));
        Assert.Equal(3, await MeasureCli.RunAsync(["keygen", "--out-private", P("site.key"), "--out-public", P("other.pub")], TextWriter.Null, TextWriter.Null, null!,
            () => DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.Equal(before, await File.ReadAllTextAsync(P("site.key")));

        var payload = Event();
        await File.WriteAllBytesAsync(P("event.json"), payload);
        var id = Guid.NewGuid();
        Assert.Equal(0, await MeasureCli.RunAsync(["sign", "--in", P("event.json"), "--key", P("site.key"), "--key-id", id.ToString(), "--out", P("report.json")],
            TextWriter.Null, TextWriter.Null, null!, () => DateTimeOffset.UtcNow, CancellationToken.None));
        var envelope = Parse(await File.ReadAllTextAsync(P("report.json")));
        Assert.Equal(payload, envelope.Payload);
        Assert.True(OfflineReports.Verify(Key(id, await File.ReadAllTextAsync(P("site.pub"))), envelope));

        // Usage errors: a key id that is not a GUID, a missing option, an unknown option.
        foreach (var args in new[]
        {
            new[] { "sign", "--in", P("event.json"), "--key", P("site.key"), "--key-id", "k1", "--out", P("r2.json") },
            ["sign", "--in", P("event.json"), "--key", P("site.key"), "--out", P("r2.json")],
            ["keygen", "--out-private", P("a.key"), "--out-public", P("a.pub"), "--force", "yes"],
        })
        {
            Assert.Equal(2, await MeasureCli.RunAsync(args, TextWriter.Null, TextWriter.Null, null!, () => DateTimeOffset.UtcNow, CancellationToken.None));
        }

        Assert.False(File.Exists(P("r2.json")));
    }

    [Fact]
    public void A_signed_offline_report_is_recognised_like_a_measurement_and_an_unsigned_one_stays_unverified()
    {
        var mvid = Guid.NewGuid();
        var release = new ReleaseCandidate(Guid.NewGuid(), "app-b1", [new ReleaseArtifactIdentity("App.dll", mvid, "sha256:" + new string('a', 64))]);
        IReadOnlyList<ObservedArtifact> artifacts = [new("App.dll", mvid, "sha256:" + new string('a', 64), DiskChangedSinceStartup: false)];

        var signed = ReleaseRecognition.Recognise(EvidenceKinds.OfflineRuntime, artifacts, [release], null, signedOffline: true);
        var unsigned = ReleaseRecognition.Recognise(EvidenceKinds.OfflineRuntime, artifacts, [release], null);

        Assert.Equal((RecognitionStatus.Recognised, EvidenceQuality.VerifiedObservation), (signed.Status, signed.Quality));
        Assert.Contains(RecognitionReasons.OfflineSignatureVerified, signed.Reasons);
        Assert.Equal(EvidenceQuality.Unverified, unsigned.Quality);
        Assert.DoesNotContain(RecognitionReasons.OfflineSignatureVerified, unsigned.Reasons);
    }
}
