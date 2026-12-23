// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Platform;

public sealed record StorageOptions
{
    /// <summary>Root directory for raw documents. In Compose a private volume; in a pilot an equivalent private store.</summary>
    public string RawPath { get; init; } = "/data/raw";
    public long MaxDocumentBytes { get; init; } = 20 * 1024 * 1024;
}

public sealed class DocumentTooLargeException(long limit) : Exception($"The document exceeds the limit of {limit} bytes.");

public sealed class DocumentIntegrityException(string sha256) : Exception($"Stored document {sha256} no longer matches its SHA-256.");

/// <summary>
/// Raw documents (SBOM, import files) kept byte-for-byte, addressed by SHA-256 and separated per
/// tenant on disk (docs/06 §1). Writes are atomic (temp file + rename) and write-once: the same
/// content is stored once. Every read re-checks the hash, so silent corruption or tampering is
/// reported instead of being used as evidence.
/// </summary>
public sealed class RawDocumentStore(AftoryDbContext db, StorageOptions options, IClock clock)
{
    /// <summary>Stores the content for the tenant and adds its metadata row to the caller's unit of work.</summary>
    public async Task<RawDocument> PutAsync(Guid tenantId, Stream content, string mediaType, CancellationToken ct)
    {
        var dir = TenantDir(tenantId);
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, $".upload-{Guid.NewGuid():N}");
        string sha256;
        long size;
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                size = 0;
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    size += read;
                    if (size > options.MaxDocumentBytes)
                    {
                        throw new DocumentTooLargeException(options.MaxDocumentBytes);
                    }

                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }

                sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
            }

            var target = PathFor(tenantId, sha256);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (!File.Exists(target))
            {
                File.Move(temp, target);
                File.SetAttributes(target, FileAttributes.ReadOnly);
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        var existing = await db.RawDocuments.IgnoreQueryFilters()
            .SingleOrDefaultAsync(d => d.TenantId == tenantId && d.Sha256 == sha256, ct);
        if (existing is not null)
        {
            return existing;
        }

        var document = new RawDocument { TenantId = tenantId, Sha256 = sha256, Size = size, MediaType = mediaType, StoredAt = clock.UtcNow };
        db.RawDocuments.Add(document);
        return document;
    }

    /// <summary>Opens a document of the current tenant after verifying its hash. Null when it is not this tenant's.</summary>
    public async Task<Stream?> OpenAsync(string sha256, CancellationToken ct)
    {
        var document = await db.RawDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Sha256 == sha256, ct);
        if (document is null)
        {
            return null;
        }

        var path = PathFor(document.TenantId, sha256);
        await using (var check = File.OpenRead(path))
        {
            var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, ct));
            if (actual != sha256)
            {
                throw new DocumentIntegrityException(sha256);
            }
        }

        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
    }

    /// <summary>An empty file next to the tenant's documents for putting a large download together; it goes away when closed.</summary>
    public FileStream CreateTemporary(Guid tenantId)
    {
        var dir = TenantDir(tenantId);
        Directory.CreateDirectory(dir);
        return new FileStream(Path.Combine(dir, $".download-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
    }

    /// <summary>
    /// Checks every stored document of every tenant against its metadata (PSCP-051, after a restore): missing files and
    /// files whose bytes no longer match their SHA-256. Platform-operator use only; returns no content.
    /// </summary>
    public async Task<(int Checked, IReadOnlyList<string> Problems)> VerifyAllAsync(CancellationToken ct)
    {
        var problems = new List<string>();
        var documents = await db.RawDocuments.IgnoreQueryFilters().AsNoTracking().Select(d => new { d.TenantId, d.Sha256, d.Size }).ToListAsync(ct);
        foreach (var d in documents)
        {
            var path = PathFor(d.TenantId, d.Sha256);
            if (!File.Exists(path))
            {
                problems.Add($"missing {d.Sha256}");
                continue;
            }

            await using var file = File.OpenRead(path);
            var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
            if (actual != d.Sha256 || file.Length != d.Size)
            {
                problems.Add($"changed {d.Sha256}");
            }
        }

        return (documents.Count, problems);
    }

    private string TenantDir(Guid tenantId) => Path.Combine(options.RawPath, tenantId.ToString("N"));

    private string PathFor(Guid tenantId, string sha256)
    {
        if (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Not a SHA-256 hex digest.", nameof(sha256));
        }

        return Path.Combine(TenantDir(tenantId), sha256[..2], sha256);
    }
}
