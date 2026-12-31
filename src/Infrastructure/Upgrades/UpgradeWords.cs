// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Reports;

namespace Aftory.Infrastructure.Upgrades;

/// <summary>One thing to do or to find out, in the order of the work.</summary>
public sealed record UpgradeAction(int Order, string Kind, UpgradeReleaseRef? From, UpgradeReleaseRef? To, string What, string? Timing, string? Role, string? SchemaMigration, string? Reversible,
    string? Note, bool SupportEnded);

/// <summary>What the plan and its exports say, in Polish and English (docs/115 §2, docs/98).</summary>
public static class UpgradeWords
{
    public const string Environment = "environment", Upgrade = "upgrade", Data = "data", Producer = "producer";

    /// <summary>Always next to a result, in every form of it.</summary>
    public static string Statement(ReportWords w) => w.T(
        "The installation meets the requirements the producer wrote down. This does not guarantee that the update succeeds.",
        "Instalacja spełnia wymagania zapisane przez producenta. To nie gwarantuje powodzenia aktualizacji.");

    public static string Range(RangeView r, ReportWords w) => r switch
    {
        { Versions: { Count: > 0 } v } => $"{r.Name} {string.Join(w.T(" or ", " lub "), v)}",
        { From: { } f, Below: { } b } => w.T($"{r.Name} from {f}, below {b}", $"{r.Name} od {f}, poniżej {b}"),
        { From: { } f } => w.T($"{r.Name} {f} or newer", $"{r.Name} {f} lub nowsza"),
        { Below: { } b } => w.T($"{r.Name} below {b}", $"{r.Name} poniżej {b}"),
        _ => r.Name,
    };

    private static string Now(IReadOnlyList<string> values, ReportWords w) => values.Count == 0 ? ""
        : w.T(" (now: ", " (teraz: ") + string.Join(", ", values.Select(v => v.Length == 0 ? w.T("not there", "nie ma go") : v)) + ")";

    private static string On(NeedView n, ReportWords w) => n.Servers.Count == 0 ? "" : w.T(" (servers: ", " (serwery: ") + string.Join(", ", n.Servers) + ")";

    private static string Need(NeedView n, ReportWords w) => n.Kind switch
    {
        "product" when n.Product?.ProductName is { } name => $"{name}: {string.Join(w.T(" or ", " lub "), n.Product.Versions)}",
        "product" => w.T("a product outside the author's access", "produkt spoza zakresu autora"),
        "component" => string.Join(w.T(" or ", " lub "), n.AnyOf.Select(a => Range(a.Range, w))),
        _ => "",
    };

    /// <summary>The work of one installation: before each step the environment and what is missing, then the step.</summary>
    public static IReadOnlyList<UpgradeAction> Actions(InstallationUpgrade i, UpgradeReleaseRef target, ReportWords w)
    {
        var actions = new List<UpgradeAction>();
        void Add(string kind, UpgradeReleaseRef? from, UpgradeReleaseRef? to, string what, string? timing = null, string? role = null, StepView? step = null) =>
            actions.Add(new(actions.Count + 1, kind, from, to, what, timing, role, step?.SchemaMigration, step?.Reversible, step?.Note, step?.SupportEnded == true));
        if (i.ServerList != "confirmed")
        {
            Add(Data, null, null, w.T("Confirm the server list of this installation", "Potwierdź listę serwerów tej instalacji"));
        }

        if (i.StartUnknown && (i.UnconfirmedNodes.Count > 0 || i.Paths.Count == 0))
        {
            Add(Data, null, null, w.T("Confirm what runs: ", "Potwierdź, co działa: ")
                + (i.UnconfirmedNodes.Count > 0 ? string.Join(", ", i.UnconfirmedNodes) : w.T("the installation has no servers", "instalacja nie ma serwerów")));
        }

        foreach (var path in i.Paths)
        {
            if (path.Outcome == "no_confirmed_path")
            {
                Add(Producer, path.From, target, path.NoPath == "forbidden"
                    ? w.T("The producer forbade the way to this release", "Producent zabronił przejścia do tego wydania")
                    : w.T("The producer has not described the way to this release", "Producent nie opisał przejścia do tego wydania"));
            }

            foreach (var s in path.Steps)
            {
                foreach (var need in s.Needs.Where(n => n.Status == "undecided"))
                {
                    var about = Need(need, w);
                    Add(need.Kind == "description" ? Producer : Data, s.From, s.To, (about.Length > 0 ? about + ": " : "") + w.Code("environment_gap", need.Gap) + On(need, w), null, need.Role);
                }

                foreach (var need in s.Needs.Where(n => n is { Kind: "product", Status: "unmet" }))
                {
                    Add(Environment, s.From, s.To, w.T("Update the product it uses: ", "Zaktualizuj produkt, z którego korzysta: ") + Need(need, w));
                }

                foreach (var work in s.Work)
                {
                    // Alternatives may fall at different times; then each says its own.
                    var timings = work.Options.Select(o => o.Timing).Distinct().ToList();
                    Add(Environment, s.From, s.To, string.Join(w.T(" or ", " lub "), work.Options.Select(o => Range(o.Range, w) + Now(o.Values, w)
                        + (timings.Count > 1 ? $" [{w.Code("work_timing", o.Timing)}]" : ""))), timings.Count == 1 ? timings[0] : string.Join(" / ", work.Options.Select(o => o.Timing)), work.Role);
                }

                Add(Upgrade, s.From, s.To, $"{s.From.VersionLabel} → {s.To.VersionLabel}", step: s);
            }
        }

        return actions;
    }

    public static readonly string[] ActionColumns =
    [
        "customer", "installation_external_id", "environment", "outcome", "basis", "order", "kind", "from_release", "to_release", "what", "timing", "server_role", "schema_migration", "reversible",
        "note", "support_ended", "target", "policy_revision", "evaluated_at", "statement",
    ];

    public static IEnumerable<string[]> ActionRows(UpgradeAnswer answer, IEnumerable<InstallationUpgrade> rows, ReportWords w) => rows.SelectMany(r => Actions(r, answer.Target, w).Select(a => new[]
    {
        r.CustomerName, r.InstallationExternalId, r.Environment, r.Outcome, r.Basis, a.Order.ToString(System.Globalization.CultureInfo.InvariantCulture), a.Kind, a.From?.VersionLabel ?? "",
        a.To?.VersionLabel ?? "", a.What, a.Timing ?? "", a.Role ?? "", a.SchemaMigration ?? "", a.Reversible ?? "", a.Note ?? "", a.Kind == Upgrade ? (a.SupportEnded ? "true" : "false") : "",
        answer.Target.VersionLabel, answer.PolicyRevision?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", ImpactView.Time(answer.EvaluatedAt), Statement(w),
    }));

    /// <summary>What to do at every customer, one line per action; a cell never starts a formula (T-SEC-05).</summary>
    public static string ActionsCsv(UpgradeAnswer answer, IEnumerable<InstallationUpgrade> rows, ReportWords w) =>
        string.Concat(ActionRows(answer, rows, w).Select(cells => string.Join(',', cells.Select(ImpactView.Cell)) + "\r\n").Prepend(string.Join(',', ActionColumns) + "\r\n"));
}
