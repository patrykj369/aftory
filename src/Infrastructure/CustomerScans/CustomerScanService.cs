// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aftory.Domain.CustomerScans;
using Aftory.Domain.Time;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.CustomerScans;

public enum CustomerScanError
{
    None,
    NotFound,
    UnknownCustomer,
    UnknownProduct,

    /// <summary>The file could not be read; the code says why.</summary>
    File,
    UnknownRow,
    NoteTooLong,

    /// <summary>A reply went out, so the scan is part of the record.</summary>
    Answered,
}

public sealed record CustomerScanResult(Guid? Id, CustomerScanError Error, string? Code = null);

public sealed record CustomerScanListItem(Guid Id, string Title, Guid CustomerId, string CustomerName, string? ProductName, int Rows, DateTimeOffset CreatedAt,
    int Replies, DateTimeOffset? RepliedAt);

/// <summary>One row as it was handed out: everything the documents need, in both languages.</summary>
public sealed record ReplyRow(int Number, IReadOnlyList<string> Ids, string? Component, string? Version, string Severity, int Count, string Kind, string En, string Pl, string? Note,
    string Substance);

public sealed record ReplyUpdate(string Release, int Closes, int Affected);

public sealed record ReplyContent(string Organisation, string Customer, string? Product, string Title, string? Scanner, DateTimeOffset? ScannedAt, DateTimeOffset AsOf,
    IReadOnlyList<ReplyRow> Rows, IReadOnlyList<ReplyUpdate> Updates);

public sealed record CustomerScanReplyView(Guid Id, int Number, DateTimeOffset CreatedAt, string? CreatedByName);

/// <summary>A row whose answer is no longer the one the customer has: another answer, another version or another comment.</summary>
public sealed record ChangedAnswer(int Number, string Before);

public sealed record CustomerScanView(CustomerScan Scan, string CustomerName, string? ProductName, AnsweredScan Answers, IReadOnlyList<CustomerScanReplyView> Replies,
    IReadOnlyList<ChangedAnswer> Changed);

public sealed record CustomerScanChanges(Guid ScanId, int Changed);

public sealed record ReplyDocument(byte[] Content, string MediaType, string FileName);

/// <summary>
/// Customers' own scans and the replies to them (PSCP-169, docs/112). The answers are computed on every read; a reply keeps
/// them as they were handed out, so that a later change shows as a difference. Aftory sends nothing: a person downloads the
/// document and passes it on.
/// </summary>
public sealed class CustomerScanService(AftoryDbContext db, ScanAnswers answers, AuditLog audit, IClock clock)
{
    public const int MaxListed = 200;
    public const int MaxCompared = 25;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public async Task<CustomerScanResult> ReceiveAsync(Guid customerId, Guid? productId, string? title, byte[] content, Guid actor, CancellationToken ct)
    {
        if (!await db.Customers.AnyAsync(c => c.Id == customerId, ct))
        {
            return new(null, CustomerScanError.UnknownCustomer);
        }

        if (productId is not null && !await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            return new(null, CustomerScanError.UnknownProduct);
        }

        var parsed = CustomerScanFiles.Read(content);
        if (parsed.Error is not null)
        {
            return new(null, CustomerScanError.File, parsed.Error);
        }

        var name = string.Concat((title ?? "").Where(c => !char.IsControl(c))).Trim();
        var now = clock.UtcNow;
        var scan = new CustomerScan
        {
            Id = Guid.CreateVersion7(),
            TenantId = db.CurrentTenantId,
            CustomerId = customerId,
            ProductId = productId,
            Title = name.Length == 0 ? now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : name.Length <= CustomerScan.MaxTitleLength ? name : name[..CustomerScan.MaxTitleLength],
            Format = parsed.Format,
            Scanner = parsed.Scanner,
            ScannedAt = parsed.ScannedAt,
            DocumentSha256 = Convert.ToHexStringLower(SHA256.HashData(content)),
            Rows = JsonSerializer.Serialize(parsed.Rows, Json),
            RowCount = parsed.Rows.Count,
            SkippedRows = parsed.Skipped,
            CreatedAt = now,
            CreatedBy = actor,
        };
        db.CustomerScans.Add(scan);
        audit.Add("customer_scan.received", scan.TenantId, objectType: "customer_scan", objectId: scan.Id.ToString(),
            details: new { customerId, productId, rows = scan.RowCount, skipped = scan.SkippedRows, sha256 = scan.DocumentSha256 });
        await db.SaveChangesAsync(ct);
        return new(scan.Id, CustomerScanError.None);
    }

    /// <summary>The newest scans, of one customer when asked.</summary>
    public async Task<IReadOnlyList<CustomerScanListItem>> ListAsync(Guid? customerId, CancellationToken ct) =>
        await db.CustomerScans.AsNoTracking().Where(s => customerId == null || s.CustomerId == customerId)
            .OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id).Take(MaxListed)
            .Select(s => new CustomerScanListItem(s.Id, s.Title, s.CustomerId, db.Customers.Where(c => c.Id == s.CustomerId).Select(c => c.Name).First(),
                db.Products.Where(p => p.Id == s.ProductId).Select(p => p.Name).FirstOrDefault(), s.RowCount, s.CreatedAt,
                db.CustomerScanReplies.Count(r => r.ScanId == s.Id), db.CustomerScanReplies.Where(r => r.ScanId == s.Id).Max(r => (DateTimeOffset?)r.CreatedAt)))
            .ToListAsync(ct);

    public async Task<CustomerScanView?> FindAsync(Guid scanId, CancellationToken ct)
    {
        if (await db.CustomerScans.AsNoTracking().SingleOrDefaultAsync(s => s.Id == scanId, ct) is not { } scan)
        {
            return null;
        }

        var (customer, product) = await NamesAsync(scan, ct);
        var answered = await AnswerAsync(scan, ct);
        var replies = await db.CustomerScanReplies.AsNoTracking().Where(r => r.ScanId == scanId).OrderByDescending(r => r.Number)
            .Select(r => new CustomerScanReplyView(r.Id, r.Number, r.CreatedAt, db.Users.Where(u => u.Id == r.CreatedBy).Select(u => u.DisplayName ?? u.Email).FirstOrDefault()))
            .ToListAsync(ct);
        return new(scan, customer, product, answered, replies, replies.Count == 0 ? [] : Changed(answered, await ContentAsync(replies[0].Id, ct)));
    }

    /// <summary>For the newest answered scans, how many answers are no longer the ones the customer has. Only those that changed.</summary>
    public async Task<IReadOnlyList<CustomerScanChanges>> ChangesAsync(CancellationToken ct)
    {
        var scans = await db.CustomerScans.AsNoTracking().Where(s => db.CustomerScanReplies.Any(r => r.ScanId == s.Id))
            .OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id).Take(MaxCompared).ToListAsync(ct);
        var changes = new List<CustomerScanChanges>();
        foreach (var scan in scans)
        {
            var last = await db.CustomerScanReplies.AsNoTracking().Where(r => r.ScanId == scan.Id).OrderByDescending(r => r.Number).FirstAsync(ct);
            var changed = Changed(await AnswerAsync(scan, ct), Read(last)).Count;
            if (changed > 0)
            {
                changes.Add(new(scan.Id, changed));
            }
        }

        return changes;
    }

    /// <summary>What a person adds to one row; empty text takes it away.</summary>
    public async Task<CustomerScanError> NoteAsync(Guid scanId, int row, string? text, CancellationToken ct)
    {
        var note = text?.Trim() ?? "";
        if (note.Length > CustomerScan.MaxNoteLength || note.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
        {
            return CustomerScanError.NoteTooLong;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockedAsync(scanId, ct) is not { } scan)
        {
            return CustomerScanError.NotFound;
        }

        if (!Rows(scan).Any(r => r.Number == row))
        {
            return CustomerScanError.UnknownRow;
        }

        var notes = Notes(scan);
        if (note.Length == 0)
        {
            notes.Remove(row);
        }
        else
        {
            notes[row] = note;
        }

        scan.Notes = JsonSerializer.Serialize(notes, Json);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return CustomerScanError.None;
    }

    /// <summary>Keeps the answers as they are now. When nothing changed since the last reply, that one is given again.</summary>
    public async Task<CustomerScanReplyView?> ReplyAsync(Guid scanId, Guid actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockedAsync(scanId, ct) is not { } scan)
        {
            return null;
        }

        var answered = await AnswerAsync(scan, ct);
        var last = await db.CustomerScanReplies.AsNoTracking().Where(r => r.ScanId == scanId).OrderByDescending(r => r.Number).FirstOrDefaultAsync(ct);
        if (last is not null && Changed(answered, Read(last)).Count == 0)
        {
            return new(last.Id, last.Number, last.CreatedAt, await NameAsync(last.CreatedBy, ct));
        }

        var tenant = db.CurrentTenantId;
        var (customer, product) = await NamesAsync(scan, ct);
        var content = new ReplyContent(await db.Tenants.AsNoTracking().Where(t => t.Id == tenant).Select(t => t.Name).SingleAsync(ct), customer, product, scan.Title,
            scan.Scanner, scan.ScannedAt, answered.AsOf,
            [.. answered.Rows.Select(r => new ReplyRow(r.Row.Number, r.Row.Ids, r.Row.Component, r.Row.Version, r.Row.Severity, r.Row.Count, SnakeEnumPublic.ToWire(r.Kind), r.En, r.Pl, r.Note, r.Substance))],
            [.. answered.Updates.Select(u => new ReplyUpdate(u.Release.Name, u.Closes, u.Affected))]);
        var json = JsonSerializer.Serialize(content, Json);
        var reply = new CustomerScanReply
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenant,
            ScanId = scanId,
            Number = (last?.Number ?? 0) + 1,
            Answers = json,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.CustomerScanReplies.Add(reply);
        audit.Add("customer_scan.answered", tenant, objectType: "customer_scan", objectId: scanId.ToString(),
            details: new { reply = reply.Number, rows = content.Rows.Count, open = content.Rows.Count(r => r.Kind == "checking"), sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(reply.Id, reply.Number, reply.CreatedAt, await NameAsync(actor, ct));
    }

    public async Task<ReplyDocument?> DocumentAsync(Guid replyId, bool workbook, string language, CancellationToken ct)
    {
        if (await db.CustomerScanReplies.AsNoTracking().SingleOrDefaultAsync(r => r.Id == replyId, ct) is not { } reply)
        {
            return null;
        }

        var content = Read(reply);
        var words = new ReportWords(language);
        audit.Add("customer_scan.downloaded", reply.TenantId, objectType: "customer_scan", objectId: reply.ScanId.ToString(),
            details: new { reply = reply.Number, format = workbook ? "xlsx" : "html", language });
        await db.SaveChangesAsync(ct);
        var name = string.Create(CultureInfo.InvariantCulture, $"{words.T("reply", "odpowiedz")}-{reply.CreatedAt:yyyy-MM-dd}-{reply.Number}");
        return workbook
            ? new(ReplyDocuments.Workbook(content, words), Workbooks.ContentType, $"{name}.xlsx")
            : new(Encoding.UTF8.GetBytes(ReplyDocuments.Page(content, reply.Number, words)), "text/html; charset=utf-8", $"{name}.html");
    }

    /// <summary>Takes away a scan added by mistake; one that was answered stays.</summary>
    public async Task<CustomerScanError> DeleteAsync(Guid scanId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockedAsync(scanId, ct) is not { } scan)
        {
            return CustomerScanError.NotFound;
        }

        if (await db.CustomerScanReplies.AnyAsync(r => r.ScanId == scanId, ct))
        {
            return CustomerScanError.Answered;
        }

        db.CustomerScans.Remove(scan);
        audit.Add("customer_scan.deleted", scan.TenantId, objectType: "customer_scan", objectId: scanId.ToString(),
            details: new { customerId = scan.CustomerId, rows = scan.RowCount, sha256 = scan.DocumentSha256 });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return CustomerScanError.None;
    }

    /// <summary>The row lock keeps two people from writing over each other's notes, and a reply from being numbered twice.</summary>
    private Task<CustomerScan?> LockedAsync(Guid scanId, CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        return db.CustomerScans.FromSql($"SELECT * FROM aftory.customer_scans WHERE tenant_id = {tenant} AND id = {scanId} FOR UPDATE").SingleOrDefaultAsync(ct);
    }

    private Task<AnsweredScan> AnswerAsync(CustomerScan scan, CancellationToken ct) => answers.AnswerAsync(scan.CustomerId, scan.ProductId, Rows(scan), Notes(scan), ct);

    private static List<ScanRow> Rows(CustomerScan scan) => JsonSerializer.Deserialize<List<ScanRow>>(scan.Rows, Json)!;

    private static Dictionary<int, string> Notes(CustomerScan scan) => JsonSerializer.Deserialize<Dictionary<int, string>>(scan.Notes, Json)!;

    private static ReplyContent Read(CustomerScanReply reply) => JsonSerializer.Deserialize<ReplyContent>(reply.Answers, Json)!;

    private async Task<ReplyContent> ContentAsync(Guid replyId, CancellationToken ct) => Read(await db.CustomerScanReplies.AsNoTracking().SingleAsync(r => r.Id == replyId, ct));

    private static List<ChangedAnswer> Changed(AnsweredScan now, ReplyContent then)
    {
        var before = then.Rows.ToDictionary(r => r.Number);
        return [.. now.Rows.Where(r => before.TryGetValue(r.Row.Number, out var b) && (b.Kind != SnakeEnumPublic.ToWire(r.Kind) || b.Substance != r.Substance || b.Note != r.Note))
            .Select(r => new ChangedAnswer(r.Row.Number, before[r.Row.Number].Kind))];
    }

    private async Task<(string Customer, string? Product)> NamesAsync(CustomerScan scan, CancellationToken ct) =>
        (await db.Customers.AsNoTracking().Where(c => c.Id == scan.CustomerId).Select(c => c.Name).SingleAsync(ct),
            await db.Products.AsNoTracking().Where(p => p.Id == scan.ProductId).Select(p => p.Name).SingleOrDefaultAsync(ct));

    private Task<string?> NameAsync(Guid? user, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => u.Id == user).Select(u => u.DisplayName ?? u.Email).SingleOrDefaultAsync(ct);
}
