// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Evidence;

/// <summary>Why a signed offline report was refused before anything was stored, in wire spelling (docs/60).</summary>
public static class OfflineReportRefusals
{
    public const string UnknownKey = "unknown_key";
    public const string KeyRevoked = "key_revoked";
    public const string KeyRetired = "key_retired";
    public const string SignatureInvalid = "signature_invalid";
}

/// <summary>
/// The signed envelope of an offline report (contracts/schemas/signed-report.v1.schema.json). The signature covers
/// <see cref="SignedBytes"/>: a fixed context line, the key id and the exact payload bytes, so a signature can neither be
/// moved to another key nor to another format.
/// </summary>
public static class SignedReport
{
    public const string Format = "aftory-signed-report-v1";
    public const string MediaType = "application/vnd.aftory.signed-report+json";
    private static readonly string[] Fields = ["format", "keyId", "algorithm", "payload", "signature"];

    public static byte[] SignedBytes(Guid keyId, ReadOnlySpan<byte> payload)
    {
        var context = Encoding.UTF8.GetBytes($"{Format}\n{keyId:D}\n");
        var all = new byte[context.Length + payload.Length];
        context.CopyTo(all, 0);
        payload.CopyTo(all.AsSpan(context.Length));
        return all;
    }

    public sealed record Envelope(Guid KeyId, byte[] Payload, byte[] Signature);

    public static (Envelope? Envelope, List<SbomIssue> Issues) Parse(ReadOnlyMemory<byte> body, int maxPayloadBytes)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 4 });
        }
        catch (JsonException)
        {
            return (null, [new("$", "Not a JSON document.")]);
        }

        using (json)
        {
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, [new("$", "A signed report is a JSON object.")]);
            }

            var issues = new List<SbomIssue>();
            foreach (var p in root.EnumerateObject().Where(p => !Fields.Contains(p.Name, StringComparer.Ordinal)))
            {
                issues.Add(new(p.Name, "Property is not allowed."));
            }

            string? Text(string name)
            {
                if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    return v.GetString();
                }

                issues.Add(new(name, "Required string."));
                return null;
            }

            byte[]? Base64(string name, int max)
            {
                if (Text(name) is not { } text)
                {
                    return null;
                }

                if (text.Length > (max + 2) / 3 * 4)
                {
                    issues.Add(new(name, $"At most {max} bytes."));
                    return null;
                }

                try
                {
                    return Convert.FromBase64String(text);
                }
                catch (FormatException)
                {
                    issues.Add(new(name, "Must be base64."));
                    return null;
                }
            }

            var format = Text("format");
            if (format is not null && format != Format)
            {
                issues.Add(new("format", $"Must be \"{Format}\"."));
            }

            var algorithm = Text("algorithm");
            if (algorithm is not null && algorithm != OfflineReportKey.EcdsaP256Sha256)
            {
                issues.Add(new("algorithm", $"Must be \"{OfflineReportKey.EcdsaP256Sha256}\"."));
            }

            var keyText = Text("keyId");
            Guid keyId = default;
            if (keyText is not null && !Guid.TryParseExact(keyText, "D", out keyId))
            {
                issues.Add(new("keyId", "Must be the key id Aftory gave when the key was registered."));
            }

            var payload = Base64("payload", maxPayloadBytes);
            var signature = Base64("signature", 64);
            if (signature is not null && signature.Length != 64)
            {
                issues.Add(new("signature", "An ECDSA P-256 signature is 64 bytes (r and s, IEEE P1363)."));
            }

            return issues.Count > 0 ? (null, issues) : (new Envelope(keyId, payload!, signature!), issues);
        }
    }
}

public enum OfflineKeyOutcome
{
    Ok,
    Created,
    NotFound,
    Invalid,
    /// <summary>The key is already retired or revoked (409).</summary>
    WrongState,
    /// <summary>The same public key was registered in this organisation before (409).</summary>
    Duplicate,
}

public sealed record OfflineKeyResult(OfflineKeyOutcome Outcome, OfflineReportKey? Key = null, IReadOnlyDictionary<string, string>? Errors = null);

public enum OfflineReportOutcome
{
    /// <summary>The envelope or its payload is malformed; nothing stored (400).</summary>
    Invalid,
    /// <summary>Unknown, revoked or retired key, or a signature that does not verify; nothing stored, audited (403).</summary>
    Refused,
    /// <summary>Verified and handed to the ingest; <see cref="OfflineReportResult.Ingest"/> says what became of it.</summary>
    Ingested,
}

public sealed record OfflineReportResult(OfflineReportOutcome Outcome, IReadOnlyList<SbomIssue>? Issues = null, string? Refusal = null,
    IngestResult? Ingest = null, string? EventId = null);

/// <summary>
/// Signed offline reports (FR-047, PSCP-062). Administrators register the public key of a measuring site for a source
/// that may send offline-runtime; the private key never reaches Aftory. A member uploads the signed report; Aftory checks
/// the key and the signature and then treats the report as the key's source sending it. A signature proves who signed,
/// not that the measurement is true: whether a signed report counts as runtime evidence is the evidence policy's call
/// (<see cref="EvidencePolicy.SignedOfflineReports"/>), judged at evaluation time like the trust of a source.
/// </summary>
public sealed class OfflineReports(AftoryDbContext db, ITenantScope scope, EventIngest ingest, IngestEventValidator validator, IngestOptions options,
    AuditLog audit, Outbox outbox, IClock clock)
{
    public const int MaxActiveKeysPerSource = 5;
    public const int MaxGraceDays = 90;
    public const int DefaultGraceDays = 30;

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Offline reports used outside a tenant scope.");

    public Task<List<OfflineReportKey>> KeysAsync(Guid sourceId, CancellationToken ct) =>
        db.OfflineReportKeys.AsNoTracking().Where(k => k.SourceId == sourceId).OrderByDescending(k => k.CreatedAt).ToListAsync(ct);

    public async Task<OfflineKeyResult> RegisterAsync(Guid sourceId, string? name, string? publicKeyPem, Guid? actor, CancellationToken ct)
    {
        var source = await db.Sources.AsNoTracking().SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return new(OfflineKeyOutcome.NotFound);
        }

        var errors = new Dictionary<string, string>();
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100)
        {
            errors["name"] = "1–100 characters, for example the site and the date of the key.";
        }

        if (source.Status == SourceStatus.Revoked || !source.AllowedKinds.Contains(EvidenceKinds.OfflineRuntime, StringComparer.Ordinal))
        {
            errors["sourceId"] = "The source must allow offline-runtime and must not be revoked.";
        }

        byte[]? spki = null;
        if (string.IsNullOrWhiteSpace(publicKeyPem) || publicKeyPem.Length > 4096)
        {
            errors["publicKey"] = "A PEM public key (-----BEGIN PUBLIC KEY-----), at most 4096 characters.";
        }
        else if (PublicKey(publicKeyPem) is { } der)
        {
            spki = der;
        }
        else
        {
            errors["publicKey"] = "Must be an ECDSA P-256 public key in PEM (SubjectPublicKeyInfo). aftory-measure keygen writes one.";
        }

        if (errors.Count == 0 && await db.OfflineReportKeys.CountAsync(k => k.SourceId == sourceId && k.Status == OfflineKeyStatus.Active, ct)
            >= MaxActiveKeysPerSource)
        {
            errors["publicKey"] = $"At most {MaxActiveKeysPerSource} active keys per source; retire one first.";
        }

        if (errors.Count > 0)
        {
            return new(OfflineKeyOutcome.Invalid, Errors: errors);
        }

        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(spki!));
        if (await db.OfflineReportKeys.AnyAsync(k => k.Fingerprint == fingerprint, ct))
        {
            return new(OfflineKeyOutcome.Duplicate);
        }

        var key = new OfflineReportKey
        {
            Id = Guid.NewGuid(),
            TenantId = Tenant,
            SourceId = sourceId,
            Name = name!,
            Algorithm = OfflineReportKey.EcdsaP256Sha256,
            PublicKey = spki!,
            Fingerprint = fingerprint,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.OfflineReportKeys.Add(key);
        audit.Add("offline_key.registered", Tenant, objectType: "offline_report_key", objectId: key.Id.ToString(),
            details: new { sourceId, key.Name, key.Fingerprint });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return new(OfflineKeyOutcome.Duplicate);
        }

        return new(OfflineKeyOutcome.Created, key);
    }

    /// <summary>Rotation: the key stops verifying new uploads after <paramref name="graceDays"/>, reports already received stay.</summary>
    public async Task<OfflineKeyResult> RetireAsync(Guid keyId, int? graceDays, Guid? actor, CancellationToken ct)
    {
        var key = await db.OfflineReportKeys.SingleOrDefaultAsync(k => k.Id == keyId, ct);
        if (key is null)
        {
            return new(OfflineKeyOutcome.NotFound);
        }

        var days = graceDays ?? DefaultGraceDays;
        if (days is < 0 or > MaxGraceDays)
        {
            return new(OfflineKeyOutcome.Invalid, Errors: new Dictionary<string, string> { ["graceDays"] = $"Between 0 and {MaxGraceDays} days." });
        }

        if (key.Status != OfflineKeyStatus.Active)
        {
            return new(OfflineKeyOutcome.WrongState, key);
        }

        var now = clock.UtcNow;
        key.Status = OfflineKeyStatus.Retired;
        key.RetiredAt = now;
        key.RetiredBy = actor;
        key.AcceptUntil = now.AddDays(days);
        audit.Add("offline_key.retired", Tenant, objectType: "offline_report_key", objectId: key.Id.ToString(),
            details: new { key.SourceId, graceDays = days, key.AcceptUntil });
        await db.SaveChangesAsync(ct);
        return new(OfflineKeyOutcome.Ok, key);
    }

    /// <summary>
    /// Compromise: the key verifies nothing from now on, whatever date a report claims, and reports it signed stop counting
    /// at the next evaluation (announced like any change of a source's trust, T-EV-09).
    /// </summary>
    public async Task<OfflineKeyResult> RevokeAsync(Guid keyId, string? reason, Guid? actor, CancellationToken ct)
    {
        var key = await db.OfflineReportKeys.SingleOrDefaultAsync(k => k.Id == keyId, ct);
        if (key is null)
        {
            return new(OfflineKeyOutcome.NotFound);
        }

        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 500)
        {
            return new(OfflineKeyOutcome.Invalid, Errors: new Dictionary<string, string> { ["reason"] = "1–500 characters: why the key is no longer trusted." });
        }

        if (key.Status == OfflineKeyStatus.Revoked)
        {
            return new(OfflineKeyOutcome.WrongState, key);
        }

        var source = await db.Sources.SingleAsync(s => s.Id == key.SourceId, ct);
        key.Status = OfflineKeyStatus.Revoked;
        key.RevokedAt = clock.UtcNow;
        key.RevokedBy = actor;
        key.RevokeReason = reason;
        source.TrustRevision++;
        audit.Add("offline_key.revoked", Tenant, objectType: "offline_report_key", objectId: key.Id.ToString(), details: new { key.SourceId, reason });
        outbox.Add("source.trust_changed", Tenant, new
        {
            sourceId = source.Id,
            source.TrustRevision,
            status = Persistence.Configurations.SnakeEnumPublic.ToWire(source.Status),
            reason = "offline_key_revoked",
            details = new { keyId = key.Id },
        });
        await db.SaveChangesAsync(ct);
        return new(OfflineKeyOutcome.Ok, key);
    }

    public async Task<OfflineReportResult> SubmitAsync(ReadOnlyMemory<byte> body, Guid actor, CancellationToken ct)
    {
        var (envelope, issues) = SignedReport.Parse(body, options.MaxEventBytes);
        if (envelope is null)
        {
            return new(OfflineReportOutcome.Invalid, issues);
        }

        var key = await db.OfflineReportKeys.SingleOrDefaultAsync(k => k.Id == envelope.KeyId, ct);
        var now = clock.UtcNow;
        var refusal = key is null ? OfflineReportRefusals.UnknownKey
            : key.Status == OfflineKeyStatus.Revoked ? OfflineReportRefusals.KeyRevoked
            : !key.Verifies(now) ? OfflineReportRefusals.KeyRetired
            : !Verify(key, envelope) ? OfflineReportRefusals.SignatureInvalid
            : null;
        if (refusal is not null)
        {
            await audit.AppendAsync("offline_report.refused", Tenant, AuditOutcome.Denied, "offline_report_key", envelope.KeyId.ToString(),
                new { refusal, sha256 = Convert.ToHexStringLower(SHA256.HashData(body.Span)) }, ct);
            return new(OfflineReportOutcome.Refused, Refusal: refusal);
        }

        // Only a payload whose signature verified is parsed further.
        var (evt, eventIssues) = await validator.ParseAsync(envelope.Payload, ct);
        if (evt is null)
        {
            return new(OfflineReportOutcome.Invalid, [.. eventIssues.Select(i => new SbomIssue(i.Path == "$" ? "payload" : $"payload.{i.Path}", i.Message))]);
        }

        if (evt.Kind != EvidenceKinds.OfflineRuntime)
        {
            return new(OfflineReportOutcome.Invalid, [new("payload.kind", "A signed report carries an offline-runtime event (aftory-measure --sign-key).")]);
        }

        var source = await db.Sources.AsNoTracking().SingleAsync(s => s.Id == key!.SourceId, ct);
        var result = await ingest.IngestSignedAsync(source, key!, actor, evt, ct);
        if (result.Outcome is IngestOutcome.Stored)
        {
            await db.OfflineReportKeys.Where(k => k.Id == key!.Id).ExecuteUpdateAsync(u => u.SetProperty(k => k.LastUsedAt, now), ct);
            await audit.AppendAsync("offline_report.submitted", Tenant, AuditOutcome.Succeeded, "observation", result.Observation!.Id.ToString(),
                new { keyId = key!.Id, source.Id, evt.EventId, validation = Persistence.Configurations.SnakeEnumPublic.ToWire(result.Observation.Validation) }, ct);
        }

        return new(OfflineReportOutcome.Ingested, Ingest: result, EventId: evt.EventId);
    }

    public static bool Verify(OfflineReportKey key, SignedReport.Envelope envelope)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(key.PublicKey, out _);
        return ecdsa.VerifyData(SignedReport.SignedBytes(key.Id, envelope.Payload), envelope.Signature, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>The SubjectPublicKeyInfo of a PEM ECDSA P-256 public key; null for anything else (another curve, RSA, a private key).</summary>
    public static byte[]? PublicKey(string pem)
    {
        if (!pem.Contains("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(pem);
            var curve = ecdsa.ExportParameters(false).Curve;
            return curve.IsNamed && (curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value || curve.Oid.FriendlyName is "nistP256" or "ECDSA_P256")
                ? ecdsa.ExportSubjectPublicKeyInfo()
                : null;
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            return null;
        }
    }
}
