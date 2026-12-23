// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Text;
using Aftory.Domain.TechnicalFiles;

namespace Aftory.Infrastructure.TechnicalFiles;

/// <summary>
/// The words of a package in English and Polish, and its index.html: one file, no scripts, nothing loaded from elsewhere,
/// every value encoded. The application has the same list in its own texts (src/Web/src/i18n).
/// </summary>
public static class TechnicalFileTexts
{
    private const string Style = """
        :root{color-scheme:light dark;--line:#c9d2e3;--muted:#55627a;--link:#0047ab}
        @media(prefers-color-scheme:dark){:root{--line:#3a4660;--muted:#a9b4c8;--link:#8fb4ff}}
        body{font:16px/1.55 system-ui,sans-serif;max-width:60rem;margin:0 auto;padding:1.5rem 1rem 3rem}
        h1{font-size:1.6rem;line-height:1.25;margin:0 0 1rem;overflow-wrap:anywhere}h2{font-size:1.15rem;margin:2rem 0 .5rem}
        a{color:var(--link);overflow-wrap:anywhere}.muted{color:var(--muted)}li{margin:.35rem 0;overflow-wrap:anywhere}
        table{border-collapse:collapse;width:100%}th,td{text-align:left;vertical-align:top;padding:.4rem .75rem .4rem 0;border-bottom:1px solid var(--line)}td{overflow-wrap:anywhere}
        th{font-weight:600}code{font-size:.85em;overflow-wrap:anywhere}.state{font-weight:600}.sub{display:block;color:var(--muted);font-size:.875rem}
        """;

    private static readonly Dictionary<string, (string En, string Pl)> Titles = new(StringComparer.Ordinal)
    {
        ["release_identity"] = ("Release and its files", "Wydanie i jego pliki"),
        ["sbom"] = ("List of components (SBOM)", "Lista składników (SBOM)"),
        ["vulnerability_check"] = ("Check for known vulnerabilities", "Sprawdzenie znanych podatności"),
        ["vulnerability_decisions"] = ("Decisions about reported vulnerabilities", "Decyzje o zgłoszonych podatnościach"),
        ["known_vulnerabilities"] = ("Vulnerabilities assessed as affecting the release", "Podatności, które według oceny dotyczą wydania"),
        ["support_period"] = ("End of support", "Koniec wsparcia"),
        ["vulnerability_contact"] = ("Contact for reporting vulnerabilities", "Kontakt do zgłaszania podatności"),
        ["product_description"] = ("Description and intended purpose of the product", "Opis i przeznaczenie produktu"),
        ["user_instructions"] = ("Information and instructions for users", "Informacje i instrukcje dla użytkowników"),
        ["architecture"] = ("Design and architecture", "Projekt i architektura"),
        ["vulnerability_handling"] = ("Vulnerability handling process", "Proces obsługi podatności"),
        ["production_process"] = ("Production and monitoring processes", "Procesy produkcji i monitorowania"),
        ["risk_assessment"] = ("Cybersecurity risk assessment", "Ocena ryzyka w cyberbezpieczeństwie"),
        ["support_period_basis"] = ("Reasons for the length of support", "Uzasadnienie długości wsparcia"),
        ["standards"] = ("Standards and solutions applied", "Zastosowane normy i rozwiązania"),
        ["test_reports"] = ("Test reports", "Raporty z testów"),
        ["declaration_of_conformity"] = ("EU declaration of conformity", "Deklaracja zgodności UE"),
        ["other"] = ("Other documents", "Inne dokumenty"),
    };

    private static readonly Dictionary<string, (string En, string Pl)> Reasons = new(StringComparer.Ordinal)
    {
        ["files_registered"] = ("Registered files: {count}.", "Zarejestrowane pliki: {count}."),
        ["no_files"] = ("The release has no registered files.", "Wydanie nie ma zarejestrowanych plików."),
        ["no_sbom"] = ("No SBOM has been imported.", "Nie zaimportowano SBOM."),
        ["no_components"] = ("The SBOM lists no components.", "SBOM nie wymienia żadnych składników."),
        ["sbom_accepted"] = ("Components in the current SBOM: {count}.", "Składniki w obecnym SBOM: {count}."),
        ["checked"] = ("Checked against the current SBOM, last on {date}.", "Sprawdzone względem obecnego SBOM, ostatnio {date}."),
        ["older_sbom"] = ("Last checked on {date}, but not against the current SBOM.", "Ostatnio sprawdzone {date}, ale nie względem obecnego SBOM."),
        ["never_checked"] = ("No scanner report has been imported and monitoring has not compared this release.", "Nie zaimportowano raportu skanera, a monitoring nie porównał jeszcze tego wydania."),
        ["undecided"] = ("Without an approved decision: {count}, of which known to be exploited: {exploited}.", "Bez zatwierdzonej decyzji: {count}, w tym aktywnie wykorzystywane: {exploited}."),
        ["unclear_matches"] = ("Possible matches that a person has to confirm or reject: {count}.", "Możliwe dopasowania, które musi potwierdzić lub odrzucić osoba: {count}."),
        ["not_checked"] = ("The release was never checked, so an empty list proves nothing.", "Wydania nigdy nie sprawdzono, więc pusta lista niczego nie dowodzi."),
        ["all_decided"] = ("No reported vulnerability is waiting for a decision.", "Żadna zgłoszona podatność nie czeka na decyzję."),
        ["affected"] = ("Affecting the release: {count}, of which known to be exploited: {exploited}.", "Dotyczą wydania: {count}, w tym aktywnie wykorzystywane: {exploited}."),
        ["none_affected"] = ("No approved assessment says that a vulnerability affects the release.", "Żadna zatwierdzona ocena nie mówi, że podatność dotyczy wydania."),
        ["not_in_policy"] = ("The support policy of the product does not list this release.", "Polityka wsparcia produktu nie wymienia tego wydania."),
        ["no_end_date"] = ("The support policy gives no end date.", "Polityka wsparcia nie podaje daty końca."),
        ["no_end_date_in_a_channel"] = ("At least one channel has no end date. The earliest known date is {date}.", "Co najmniej jeden kanał nie ma daty końca. Najwcześniejsza znana data to {date}."),
        ["support_ended"] = ("Support ended on {date}.", "Wsparcie skończyło się {date}."),
        ["channels_differ"] = ("The channels give different dates. The earliest is {date}.", "Kanały podają różne daty. Najwcześniejsza to {date}."),
        ["under_five_years"] = ("Support ends on {date}, less than five years after the release. The regulation allows this only when the product is expected to be used for a shorter time.",
            "Wsparcie kończy się {date}, czyli wcześniej niż pięć lat po wydaniu. Rozporządzenie dopuszcza to tylko wtedy, gdy produkt ma być używany krócej."),
        ["end_date_set"] = ("Support ends on {date}.", "Wsparcie kończy się {date}."),
        ["no_contact"] = ("No contact for reports is set.", "Nie ustawiono kontaktu do zgłoszeń."),
        ["security_txt_expired"] = ("The security.txt file expired on {date}.", "Plik security.txt stracił ważność {date}."),
        ["no_disclosure_policy"] = ("There is a contact, but no address of a disclosure policy and no document about vulnerability handling.",
            "Kontakt jest, ale brakuje adresu polityki ujawniania i dokumentu o obsłudze podatności."),
        ["contact_set"] = ("A contact and a disclosure policy are set.", "Kontakt i polityka ujawniania są ustawione."),
        ["document_added"] = ("Documents: {count}.", "Dokumenty: {count}."),
        ["link_only"] = ("Kept outside Aftory. Links: {count}.", "Przechowywane poza Aftory. Odnośniki: {count}."),
        ["not_applicable"] = ("Marked by a person as not applicable, with a reason.", "Osoba stwierdziła, że punkt nie dotyczy produktu, i podała powód."),
        ["no_document"] = ("No document has been added.", "Nie dodano dokumentu."),
    };

    public static IReadOnlyCollection<string> KnownReasons => Reasons.Keys;

    public static string Title(string code, string language) => Pick(Titles[code], language);

    public static string Reason(ReadinessItem item, string language)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Pick(Reasons[item.Reason], language)
            .Replace("{count}", (item.Count ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{exploited}", (item.Exploited ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{date}", item.Date is { } at ? Day(at) : "?", StringComparison.Ordinal);
    }

    public static string Outside(TechnicalDocumentForm form, string language) => form == TechnicalDocumentForm.Link
        ? Pick(("the document is kept elsewhere, only its address is given.", "dokument jest gdzie indziej, tu jest tylko jego adres."), language)
        : Pick(("marked as not applicable.", "oznaczone jako punkt, który nie dotyczy produktu."), language);

    public static string Statement(string language) => Pick((
        "This package holds what the organisation had recorded in Aftory about this release at the time given. It is not a statement of conformity with Regulation (EU) 2024/2847, "
        + "and Aftory has not judged the content of the documents. What is missing is listed under \"What this package does not contain\".",
        "Ta paczka zawiera to, co organizacja miała zapisane w Aftory o tym wydaniu w podanym czasie. Nie jest stwierdzeniem zgodności z rozporządzeniem (UE) 2024/2847, "
        + "a Aftory nie oceniało treści dokumentów. Braki są wymienione w części „Czego ta paczka nie zawiera”."), language);

    public static IReadOnlyList<string> Limits(string language) => language == "pl"
        ?
        [
            "Kodu źródłowego, plików samego wydania ani środowiska budowania. Są tylko nazwy i skróty plików wydania.",
            "Danych klientów, instalacji i dowodów z ich systemów.",
            "Podpisu elektronicznego. Suma SHA-256 pokazuje, że plik się nie zmienił, ale nie mówi, kto go utworzył.",
            "Wyniku skanowania dokumentów w poszukiwaniu złośliwego oprogramowania. Aftory go nie wykonuje.",
            "Zmian wprowadzonych po utworzeniu paczki.",
        ]
        :
        [
            "Source code, the files of the release itself or the build environment. Only the names and digests of the release files are here.",
            "Data about customers, installations and evidence from their systems.",
            "An electronic signature. A SHA-256 sum shows that a file has not changed, not who made it.",
            "The result of a malware scan of the documents. Aftory does not run one.",
            "Changes made after the package was created.",
        ];

    public static string Html(PackageManifest m, IReadOnlyList<ReadinessItem> items)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(items);
        string T(string en, string pl) => Pick((en, pl), m.Language);
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        static string Link(string url, string text) => $"<a href=\"{E(url)}\" rel=\"noreferrer\">{E(text)}</a>";
        var title = T("Technical documentation: ", "Dokumentacja techniczna: ") + $"{m.Subject.ProductName} {m.Subject.VersionLabel}";
        var h = new StringBuilder();
        h.Append("<!doctype html>\n<html lang=\"").Append(m.Language).Append("\">\n<head>\n<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>")
            .Append(E(title)).Append("</title>\n<style>\n").Append(Style).Append("\n</style>\n</head>\n<body>\n<main>\n<h1>").Append(E(title)).Append("</h1>\n<p>").Append(E(m.Statement))
            .Append("</p>\n<table><tbody>\n");
        void Row(string name, string value) => h.Append("<tr><th scope=\"row\">").Append(E(name)).Append("</th><td>").Append(E(value)).Append("</td></tr>\n");
        Row(T("Organisation", "Organizacja"), m.Subject.Organisation);
        Row(T("Product", "Produkt"), $"{m.Subject.ProductName} ({m.Subject.ProductExternalId})");
        Row(T("Release", "Wydanie"), $"{m.Subject.VersionLabel} ({m.Subject.ReleaseExternalId})");
        Row(T("Package", "Paczka"), $"{m.Number.ToString(CultureInfo.InvariantCulture)}, {m.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)}");
        h.Append("</tbody></table>\n<h2>").Append(T("Readiness list", "Lista gotowości")).Append("</h2>\n<p class=\"muted\">")
            .Append(E(T($"Ready: {m.Readiness.Ready}, to check: {m.Readiness.Attention}, missing: {m.Readiness.Missing}, not applicable: {m.Readiness.NotApplicable}.",
                $"Jest: {m.Readiness.Ready}, do sprawdzenia: {m.Readiness.Attention}, brakuje: {m.Readiness.Missing}, nie dotyczy: {m.Readiness.NotApplicable}.")))
            .Append("</p>\n<table><thead><tr><th scope=\"col\">").Append(T("Point", "Punkt")).Append("</th><th scope=\"col\">").Append(T("State", "Stan")).Append("</th></tr></thead><tbody>\n");
        foreach (var i in items)
        {
            h.Append("<tr><td>").Append(E(Title(i.Code, m.Language))).Append("<span class=\"sub\">").Append(E(Place(i.Reference, m.Language))).Append("</span></td><td><span class=\"state\">")
                .Append(E(State(i.State, m.Language))).Append("</span><span class=\"sub\">").Append(E(Reason(i, m.Language))).Append("</span></td></tr>\n");
        }

        h.Append("</tbody></table>\n<h2>").Append(T("Files", "Pliki")).Append("</h2>\n<table><thead><tr><th scope=\"col\">").Append(T("File", "Plik")).Append("</th><th scope=\"col\">SHA-256</th></tr></thead><tbody>\n");
        foreach (var f in m.Files)
        {
            // Every path is written by Aftory from plain characters, so it is a safe relative address.
            h.Append("<tr><td>").Append(Link(f.Path, f.Title ?? f.Path));
            if (f.Title is not null)
            {
                h.Append("<span class=\"sub\">").Append(E($"{f.OriginalName}, {T("version", "wersja")} {f.Version?.ToString(CultureInfo.InvariantCulture)}{(f.DocumentDate is null ? "" : $", {f.DocumentDate}")}")).Append("</span>");
            }

            h.Append("</td><td><code>").Append(f.Sha256).Append("</code></td></tr>\n");
        }

        h.Append("</tbody></table>\n<p class=\"muted\">").Append(E(T("manifest.json lists the same files, and SHA256SUMS can be checked with the command sha256sum -c SHA256SUMS.",
            "Plik manifest.json wymienia te same pliki, a SHA256SUMS sprawdza polecenie sha256sum -c SHA256SUMS."))).Append("</p>\n<h2>")
            .Append(T("What this package does not contain", "Czego ta paczka nie zawiera")).Append("</h2>\n<ul>\n");
        foreach (var gap in m.NotContained)
        {
            h.Append("<li>").Append(E(gap.Text));
            if (gap.Url is { } url)
            {
                h.Append(' ').Append(Link(url, gap.Title ?? url));
            }

            if (gap.Note is { } note)
            {
                h.Append("<span class=\"sub\">").Append(E(note)).Append("</span>");
            }

            h.Append("</li>\n");
        }

        h.Append("</ul>\n<p>").Append(T("No package contains:", "Żadna paczka nie zawiera:")).Append("</p>\n<ul>\n");
        foreach (var limit in m.Limits)
        {
            h.Append("<li>").Append(E(limit)).Append("</li>\n");
        }

        return h.Append("</ul>\n</main>\n</body>\n</html>\n").ToString();
    }

    public static string State(ReadinessState state, string language) => Pick(state switch
    {
        ReadinessState.Ready => ("Ready", "Jest"),
        ReadinessState.Attention => ("To check", "Do sprawdzenia"),
        ReadinessState.Missing => ("Missing", "Brakuje"),
        _ => ("Not applicable", "Nie dotyczy"),
    }, language);

    /// <summary>The place in the regulation in the reader's language; the codes stay the same everywhere else.</summary>
    public static string Place(string reference, string language)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return language == "pl"
            ? reference.Replace("annex", "zał.", StringComparison.Ordinal).Replace("part", "cz.", StringComparison.Ordinal)
            : reference;
    }

    private static string Day(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Pick((string En, string Pl) text, string language) => language == "pl" ? text.Pl : text.En;
}
