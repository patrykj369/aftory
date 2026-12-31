// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Search;

/// <summary>What a found record is.</summary>
public enum RecordKind
{
    Vulnerability = 1,
    Installation = 2,
    Customer = 3,
    Product = 4,
    Release = 5,
    Campaign = 6,

    /// <summary>A known issue of an own product (docs/114); listed right after vulnerabilities, never among them.</summary>
    KnownIssue = 7,
}

/// <param name="Id">The record; for a vulnerability its identifier, which is also its address.</param>
/// <param name="Title">What the record is called.</param>
/// <param name="Context">Where it belongs, such as the customer and the product of an installation.</param>
public sealed record FoundRecord(string Id, string Title, IReadOnlyList<string> Context);

/// <summary>The first records of one kind; <c>Total</c> counts all that match, also those left out of <c>Items</c>.</summary>
public sealed record FoundRecords(RecordKind Kind, int Total, IReadOnlyList<FoundRecord> Items);

/// <summary>
/// One search over the records people look for by name (PSCP-139): vulnerabilities, known issues, installations, customers,
/// products, releases and campaigns of the organisation. It finds records and says nothing about their security state; an archived or
/// decommissioned one is found too, because its history is kept. An installation is also found by the name of its server and
/// a vulnerability by the component it was found in.
/// </summary>
public sealed class RecordSearch(AftoryDbContext db)
{
    public const int MinLength = 2;

    public const int MaxLength = 100;

    /// <summary>How many records of one kind an answer holds.</summary>
    public const int PerKind = 6;

    public async Task<IReadOnlyList<FoundRecords>> FindAsync(string text, CancellationToken ct)
    {
        var pattern = SqlPattern.Holding(text);
        // Names are compared without accents: people leave them out when they type, and so do assistants.
        var plain = SqlPattern.Plain(pattern);
        var starts = SqlPattern.Plain(SqlPattern.Starting(text));
        List<FoundRecords> found = [];

        // What starts with the text comes before what only holds it, then by name.
        async Task Add(RecordKind kind, IQueryable<Row> rows)
        {
            var page = await rows.OrderByDescending(r => EF.Functions.ILike(SqlPattern.Plain(r.Title), starts, SqlPattern.Escape)).ThenBy(r => r.Title).ThenBy(r => r.Id).Take(PerKind).ToListAsync(ct);
            if (page.Count > 0)
            {
                var total = page.Count < PerKind ? page.Count : await rows.CountAsync(ct);
                found.Add(new FoundRecords(kind, total, [.. page.Select(r => new FoundRecord(r.Id, r.Title, [.. new[] { r.First, r.Second }.OfType<string>()]))]));
            }
        }

        await Add(RecordKind.Vulnerability, db.Vulnerabilities.AsNoTracking()
            .Where(v => EF.Functions.ILike(v.Identifier, pattern, SqlPattern.Escape) || db.Findings.Any(f => f.VulnerabilityId == v.Id && EF.Functions.ILike(f.ComponentName, pattern, SqlPattern.Escape)))
            .Select(v => new Row
            {
                Id = v.Identifier,
                Title = v.Identifier,
                First = db.Findings.Where(f => f.VulnerabilityId == v.Id).OrderBy(f => f.ComponentName).Select(f => f.ComponentName).FirstOrDefault(),
            }));
        await Add(RecordKind.KnownIssue, from i in db.KnownIssues.AsNoTracking()
                                         join c in db.KnownIssueRevisions.AsNoTracking() on new { i.Id, Number = i.ApprovedRevision ?? i.Revision } equals new { Id = c.IssueId, c.Number }
                                         where EF.Functions.ILike(i.ExternalId, pattern, SqlPattern.Escape) || EF.Functions.ILike(SqlPattern.Plain(c.Title), plain, SqlPattern.Escape)
                                         select new Row
                                         {
                                             Id = i.Id.ToString(),
                                             Title = c.Title,
                                             First = i.ExternalId,
                                             Second = db.Products.Where(p => p.Id == i.ProductId).Select(p => p.Name).FirstOrDefault(),
                                         });
        await Add(RecordKind.Installation, db.Installations.AsNoTracking()
            .Where(i => EF.Functions.ILike(i.ExternalId, pattern, SqlPattern.Escape) || db.Nodes.Any(n => n.InstallationId == i.Id && EF.Functions.ILike(n.ExternalId, pattern, SqlPattern.Escape))
                || db.Customers.Any(c => c.Id == i.CustomerId && EF.Functions.ILike(SqlPattern.Plain(c.Name), plain, SqlPattern.Escape)))
            .Select(i => new Row
            {
                Id = i.Id.ToString(),
                Title = i.ExternalId,
                First = db.Customers.Where(c => c.Id == i.CustomerId).Select(c => c.Name).FirstOrDefault(),
                Second = db.Products.Where(p => p.Id == i.ProductId).Select(p => p.Name).FirstOrDefault(),
            }));
        await Add(RecordKind.Customer, db.Customers.AsNoTracking()
            .Where(c => EF.Functions.ILike(SqlPattern.Plain(c.Name), plain, SqlPattern.Escape) || EF.Functions.ILike(c.ExternalId, pattern, SqlPattern.Escape))
            .Select(c => new Row { Id = c.Id.ToString(), Title = c.Name, First = c.ExternalId }));
        await Add(RecordKind.Product, db.Products.AsNoTracking()
            .Where(p => EF.Functions.ILike(SqlPattern.Plain(p.Name), plain, SqlPattern.Escape) || EF.Functions.ILike(p.ExternalId, pattern, SqlPattern.Escape))
            .Select(p => new Row { Id = p.Id.ToString(), Title = p.Name, First = p.ExternalId }));
        await Add(RecordKind.Release, db.Releases.AsNoTracking()
            .Where(r => EF.Functions.ILike(r.ExternalId, pattern, SqlPattern.Escape) || EF.Functions.ILike(r.VersionLabel, pattern, SqlPattern.Escape))
            .Select(r => new Row
            {
                Id = r.Id.ToString(),
                Title = r.ExternalId,
                First = db.Products.Where(p => p.Id == r.ProductId).Select(p => p.Name).FirstOrDefault(),
                Second = r.VersionLabel,
            }));
        await Add(RecordKind.Campaign, db.Campaigns.AsNoTracking()
            .Where(c => EF.Functions.ILike(SqlPattern.Plain(c.Title), plain, SqlPattern.Escape) || db.Vulnerabilities.Any(v => v.Id == c.VulnerabilityId && EF.Functions.ILike(v.Identifier, pattern, SqlPattern.Escape))
                || db.KnownIssues.Any(i => i.Id == c.KnownIssueId && EF.Functions.ILike(i.ExternalId, pattern, SqlPattern.Escape)))
            .Select(c => new Row
            {
                Id = c.Id.ToString(),
                Title = c.Title,
                First = db.Vulnerabilities.Where(v => v.Id == c.VulnerabilityId).Select(v => v.Identifier).FirstOrDefault()
                    ?? db.KnownIssues.Where(i => i.Id == c.KnownIssueId).Select(i => i.ExternalId).FirstOrDefault(),
                Second = db.Products.Where(p => p.Id == c.ProductId).Select(p => p.Name).FirstOrDefault(),
            }));
        return found;
    }

    private sealed class Row
    {
        public required string Id { get; init; }

        public required string Title { get; init; }

        public string? First { get; init; }

        public string? Second { get; init; }
    }
}
