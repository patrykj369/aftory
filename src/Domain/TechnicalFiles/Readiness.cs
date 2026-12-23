// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.TechnicalFiles;

public enum ReadinessState
{
    /// <summary>Aftory holds what the point asks for. Says nothing about whether its content is right.</summary>
    Ready = 1,

    /// <summary>Something is there, but a person should look at it before the release goes out.</summary>
    Attention = 2,
    Missing = 3,

    /// <summary>A person stated, with a reason, that the point does not apply.</summary>
    NotApplicable = 4,
}

/// <summary>One line of the list. <see cref="Reference"/> is the place in Regulation (EU) 2024/2847 the line comes from.</summary>
public sealed record ReadinessItem(string Code, string Reference, ReadinessState State, string Reason, int? Count = null, int? Exploited = null,
    DateTimeOffset? Date = null, IReadOnlyList<Guid>? Documents = null);

public enum VulnerabilityCheck
{
    None = 1,

    /// <summary>Compared with an earlier SBOM revision than the current one, or with none.</summary>
    OlderSbom = 2,
    Current = 3,
}

/// <summary>What Aftory knows about one release at one moment. Filled in by the infrastructure; the rules below only read it.</summary>
public sealed record ReadinessFacts(
    DateTimeOffset At,
    DateTimeOffset ReleasedAt,
    int Artifacts,
    int? SbomComponents,
    VulnerabilityCheck Check,
    DateTimeOffset? CheckedAt,
    int Undecided,
    int UndecidedExploited,
    int Affected,
    int AffectedExploited,
    int UnclearMatches,
    bool InSupportPolicy,
    IReadOnlyList<DateTimeOffset?> SupportEnds,
    bool HasContact,
    bool HasDisclosurePolicy,
    DateTimeOffset? SecurityTxtExpiresAt,
    IReadOnlyList<TechnicalDocument> Documents);

/// <summary>
/// The readiness list of a release (PSCP-102, docs/83 §2): deterministic, computed on every read, and never a verdict. It has
/// no "compliant" and no "may be released": it says what Aftory holds, what is missing and what a person should look at.
/// </summary>
public static class Readiness
{
    /// <summary>Art. 13(8): at least five years, unless the product is expected to be in use for a shorter time.</summary>
    public const int SupportYears = 5;

    private static readonly (TechnicalDocumentKind Kind, string Code, string Reference)[] Points =
    [
        (TechnicalDocumentKind.ProductDescription, "product_description", "annex VII (1)"),
        (TechnicalDocumentKind.UserInstructions, "user_instructions", "annex VII (1)(d), annex II"),
        (TechnicalDocumentKind.Architecture, "architecture", "annex VII (2)(a)"),
        (TechnicalDocumentKind.VulnerabilityHandling, "vulnerability_handling", "annex VII (2)(b)"),
        (TechnicalDocumentKind.ProductionProcess, "production_process", "annex VII (2)(c)"),
        (TechnicalDocumentKind.RiskAssessment, "risk_assessment", "annex VII (3), art. 13(2)-(4)"),
        (TechnicalDocumentKind.SupportPeriodBasis, "support_period_basis", "annex VII (4), art. 13(8)"),
        (TechnicalDocumentKind.Standards, "standards", "annex VII (5)"),
        (TechnicalDocumentKind.TestReports, "test_reports", "annex VII (6)"),
        (TechnicalDocumentKind.DeclarationOfConformity, "declaration_of_conformity", "annex VII (7), art. 28"),
    ];

    /// <summary>The newest version of every document, withdrawn ones included.</summary>
    public static IReadOnlyList<TechnicalDocument> Current(IEnumerable<TechnicalDocument> versions) =>
        [.. versions.GroupBy(d => d.DocumentId).Select(g => g.MaxBy(d => d.Version)!).OrderBy(d => d.Kind).ThenBy(d => d.CreatedAt).ThenBy(d => d.DocumentId)];

    public static IReadOnlyList<ReadinessItem> Evaluate(ReadinessFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var items = new List<ReadinessItem>
        {
            new("release_identity", "annex VII (1)(b)", facts.Artifacts > 0 ? ReadinessState.Ready : ReadinessState.Attention,
                facts.Artifacts > 0 ? "files_registered" : "no_files", facts.Artifacts),
            Sbom(facts),
            Check(facts),
            Decisions(facts),
            Affected(facts),
            Support(facts),
            Contact(facts),
        };
        items.AddRange(Points.Select(p => Document(facts.Documents, p.Kind, p.Code, p.Reference)));
        return items;
    }

    private static ReadinessItem Sbom(ReadinessFacts f) => f.SbomComponents switch
    {
        null => new("sbom", "annex I part II (1), annex VII (2)(b)", ReadinessState.Missing, "no_sbom"),
        0 => new("sbom", "annex I part II (1), annex VII (2)(b)", ReadinessState.Attention, "no_components", 0),
        { } count => new("sbom", "annex I part II (1), annex VII (2)(b)", ReadinessState.Ready, "sbom_accepted", count),
    };

    private static ReadinessItem Check(ReadinessFacts f)
    {
        const string code = "vulnerability_check", reference = "annex I part I (2)(a)";
        return f.Check switch
        {
            VulnerabilityCheck.Current => new(code, reference, ReadinessState.Ready, "checked", Date: f.CheckedAt),
            VulnerabilityCheck.OlderSbom => new(code, reference, ReadinessState.Attention, "older_sbom", Date: f.CheckedAt),
            _ => new(code, reference, ReadinessState.Missing, "never_checked"),
        };
    }

    // An empty result only means something once the release was checked: "nothing reported" is not "nothing found".
    private static ReadinessItem Decisions(ReadinessFacts f)
    {
        const string code = "vulnerability_decisions", reference = "annex I part I (2)(a), part II (2)";
        return f.Undecided > 0 ? new(code, reference, ReadinessState.Missing, "undecided", f.Undecided, f.UndecidedExploited)
            : f.UnclearMatches > 0 ? new(code, reference, ReadinessState.Attention, "unclear_matches", f.UnclearMatches)
            : f.Check == VulnerabilityCheck.None ? new(code, reference, ReadinessState.Attention, "not_checked")
            : new(code, reference, ReadinessState.Ready, "all_decided", 0);
    }

    private static ReadinessItem Affected(ReadinessFacts f)
    {
        const string code = "known_vulnerabilities", reference = "annex I part I (2)(a)";
        return f.Affected > 0 ? new(code, reference, ReadinessState.Attention, "affected", f.Affected, f.AffectedExploited)
            : f.Check == VulnerabilityCheck.None ? new(code, reference, ReadinessState.Attention, "not_checked")
            : new(code, reference, ReadinessState.Ready, "none_affected", 0);
    }

    private static ReadinessItem Support(ReadinessFacts f)
    {
        const string code = "support_period", reference = "art. 13(8), art. 13(19)";
        if (!f.InSupportPolicy)
        {
            return new(code, reference, ReadinessState.Missing, "not_in_policy");
        }

        // The earliest date counts: a channel that ends sooner is what a customer on it gets.
        var ends = f.SupportEnds.OfType<DateTimeOffset>().ToList();
        if (ends.Count == 0 || ends.Count < f.SupportEnds.Count)
        {
            return new(code, reference, ReadinessState.Missing, ends.Count == 0 ? "no_end_date" : "no_end_date_in_a_channel", Date: ends.Count == 0 ? null : ends.Min());
        }

        var end = ends.Min();
        var (state, reason) = end <= f.At ? (ReadinessState.Attention, "support_ended")
            : ends.Max() != end ? (ReadinessState.Attention, "channels_differ")
            : end < f.ReleasedAt.AddYears(SupportYears) ? (ReadinessState.Attention, "under_five_years")
            : (ReadinessState.Ready, "end_date_set");
        return new(code, reference, state, reason, Date: end);
    }

    private static ReadinessItem Contact(ReadinessFacts f)
    {
        const string code = "vulnerability_contact", reference = "annex I part II (5)-(6), annex II (2)";
        var handling = f.Documents.Any(d => d.Kind == TechnicalDocumentKind.VulnerabilityHandling && d.Form is TechnicalDocumentForm.File or TechnicalDocumentForm.Link);
        return !f.HasContact ? new(code, reference, ReadinessState.Missing, "no_contact")
            : f.SecurityTxtExpiresAt is { } expires && expires <= f.At ? new(code, reference, ReadinessState.Attention, "security_txt_expired", Date: expires)
            : !f.HasDisclosurePolicy && !handling ? new(code, reference, ReadinessState.Attention, "no_disclosure_policy")
            : new(code, reference, ReadinessState.Ready, "contact_set");
    }

    private static ReadinessItem Document(IReadOnlyList<TechnicalDocument> documents, TechnicalDocumentKind kind, string code, string reference)
    {
        var mine = documents.Where(d => d.Kind == kind && d.Form != TechnicalDocumentForm.Withdrawn).ToList();
        IReadOnlyList<Guid> ids = [.. mine.Select(d => d.DocumentId)];
        var files = mine.Count(d => d.Form == TechnicalDocumentForm.File);
        var links = mine.Count(d => d.Form == TechnicalDocumentForm.Link);
        return files > 0 ? new(code, reference, ReadinessState.Ready, "document_added", files + links, Documents: ids)
            : links > 0 ? new(code, reference, ReadinessState.Ready, "link_only", links, Documents: ids)
            : mine.Count > 0 ? new(code, reference, ReadinessState.NotApplicable, "not_applicable", Documents: ids)
            : new(code, reference, ReadinessState.Missing, "no_document");
    }
}
