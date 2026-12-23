// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;

namespace Aftory.Domain.Intake;

/// <summary>Contact addresses as security.txt writes them (RFC 9116 §2.5.3): mailto:, tel: or https://.</summary>
public static partial class DisclosureContacts
{
    public const int MaxLength = 300;

    /// <summary>Takes a plain e-mail address or phone number too. Null when it is none of these.</summary>
    public static string? Normalise(string? value)
    {
        var text = value?.Trim() ?? "";
        if (text.Length is 0 or > MaxLength || text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return null;
        }

        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return Https(text);
        }

        if (text.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
        {
            text = text[4..];
        }

        if (Phone().IsMatch(text))
        {
            return "tel:" + text;
        }

        if (text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            text = text[7..];
        }

        return Email().IsMatch(text) && MailAddress.TryCreate(text, out var mail) && mail.Address == text ? "mailto:" + text : null;
    }

    /// <summary>An absolute https address without credentials, as it will be written into the file; null otherwise.</summary>
    public static string? Https(string? value)
    {
        var text = value?.Trim() ?? "";
        return text.Length is > 0 and <= MaxLength && !text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Host.Length > 0
            && uri.AbsoluteUri.Length <= MaxLength
            ? uri.AbsoluteUri
            : null;
    }

    /// <summary>A language tag such as pl, en or pt-BR (RFC 5646, the simple forms).</summary>
    public static bool IsLanguage(string value) => Language().IsMatch(value);

    /// <summary>The address as a person reads it, without mailto: or tel:.</summary>
    public static string Display(string contact) => contact.StartsWith("mailto:", StringComparison.Ordinal) ? contact[7..]
        : contact.StartsWith("tel:", StringComparison.Ordinal) ? contact[4..] : contact;

    [GeneratedRegex(@"^\+[0-9][0-9().-]{4,30}$")]
    private static partial Regex Phone();

    [GeneratedRegex(@"^[A-Za-z0-9._+-]{1,64}@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$")]
    private static partial Regex Email();

    [GeneratedRegex(@"^[a-z]{2,3}(-[A-Za-z0-9]{2,8}){0,2}$")]
    private static partial Regex Language();
}

/// <summary>The security.txt file (RFC 9116) from the organisation's settings. Aftory writes the text; the organisation publishes it.</summary>
public static class SecurityTxt
{
    /// <summary>RFC 9116 §2.5.5 recommends a date less than a year ahead.</summary>
    public static readonly TimeSpan MaxValidity = TimeSpan.FromDays(365);

    /// <summary>How long before the date Aftory reminds about a new file.</summary>
    public static readonly TimeSpan Reminder = TimeSpan.FromDays(30);

    public static string Render(IntakeSettings settings, string? formUrl)
    {
        var expires = settings.SecurityTxtExpiresAt ?? throw new InvalidOperationException("security.txt needs an expiry date.");
        var text = new StringBuilder();
        void Line(string field, string? value)
        {
            if (value is not null)
            {
                text.Append(field).Append(": ").Append(value).Append('\n');
            }
        }

        foreach (var contact in settings.Contacts)
        {
            Line("Contact", contact);
        }

        // Web addresses in the file must be https (RFC 9116 §2.5.3).
        Line("Contact", DisclosureContacts.Https(formUrl));
        Line("Expires", expires.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        Line("Encryption", settings.EncryptionUrl);
        Line("Acknowledgments", settings.AcknowledgmentsUrl);
        Line("Preferred-Languages", settings.Languages.Count > 0 ? string.Join(", ", settings.Languages) : null);
        Line("Canonical", settings.CanonicalUrl);
        Line("Policy", settings.PolicyUrl);
        return text.ToString();
    }
}

/// <summary>
/// A coordinated vulnerability disclosure policy to start from (CRA annex I part II point 5), filled in with the
/// organisation's contacts and answer times. Square brackets mark what the organisation still has to decide.
/// </summary>
public static class DisclosurePolicy
{
    public static string Render(string organisation, IntakeSettings settings, string? formUrl, string language)
    {
        var pl = language == "pl";
        var contacts = settings.Contacts.Select(DisclosureContacts.Display).ToList();
        if (formUrl is not null)
        {
            contacts.Add(pl ? $"formularz: {formUrl}" : $"form: {formUrl}");
        }

        var list = contacts.Count > 0 ? string.Join("\n", contacts.Select(c => $"- {c}")) : pl ? "- [adres e-mail]" : "- [email address]";
        var key = settings.EncryptionUrl is { } url ? pl ? $"\n\nKlucz do szyfrowania: {url}" : $"\n\nEncryption key: {url}" : "";
        var name = Plain(organisation);
        return (pl ? Polish : English)
            .Replace("{name}", name, StringComparison.Ordinal)
            .Replace("{contacts}", list + key, StringComparison.Ordinal)
            .Replace("{ack}", Days(settings.AcknowledgeDays, pl), StringComparison.Ordinal)
            .Replace("{decide}", Days(settings.DecisionDays, pl), StringComparison.Ordinal);
    }

    private static string Days(int days, bool pl) =>
        string.Create(CultureInfo.InvariantCulture, $"{days} {(days == 1 ? pl ? "dnia" : "day" : pl ? "dni" : "days")}");

    /// <summary>The organisation's name goes into a document that is published as Markdown or HTML.</summary>
    private static string Plain(string value) => new([.. value.Where(c => !char.IsControl(c) && c is not ('<' or '>' or '`' or '[' or ']' or '*' or '#'))]);

    private const string English = """
        # Vulnerability disclosure policy of {name}

        This policy says how to report a security vulnerability in our products and what we do with the report.

        ## Scope

        [List the products and versions this policy covers. Say what is out of scope, for example your website or third-party services.]

        ## How to report

        {contacts}

        Please include:

        - the product and its version,
        - what the problem is and what an attacker could do with it,
        - the steps to reproduce it,
        - whether you know that it is being exploited,
        - whether and when you plan to publish.

        You may report without giving your name. Without a contact we cannot answer you or ask questions. Please do not send personal data of other people.

        ## What we do

        - We confirm that your report arrived within {ack}.
        - We tell you whether we accept the report as a vulnerability within {decide}.
        - We tell you about the progress of the fix and agree a publication date with you.
        - When a security update is available, we inform the users of the product and publish information about the fixed vulnerability.
        - With your consent we name you in that publication.

        [Say here if you pay for reports. Without such a sentence, readers will assume that you do not.]

        ## What we ask of you

        - Test only on systems you own or may test.
        - Do not read, change or delete other people's data. Stop and report as soon as you see any.
        - Do not disturb the service, and do not use social engineering or physical access.
        - Give us time to fix the vulnerability before you publish it. [State the period, for example 90 days.]

        [Decide whether you promise not to take legal action against people who act in good faith under this policy, and write it here in your own words.]

        ## Personal data

        We use your name and contact only to handle the report. [Add the controller, the legal basis, how long you keep the data and the reporter's rights.]

        Last updated: [date]

        """;

    private const string Polish = """
        # Polityka zgłaszania podatności: {name}

        Ta polityka mówi, jak zgłosić podatność w naszych produktach i co zrobimy ze zgłoszeniem.

        ## Zakres

        [Wymień produkty i wersje, których dotyczy polityka. Napisz, czego nie obejmuje, na przykład strony WWW albo usług innych firm.]

        ## Jak zgłosić

        {contacts}

        W zgłoszeniu podaj:

        - produkt i jego wersję,
        - na czym polega problem i co mógłby zrobić atakujący,
        - kroki pozwalające go odtworzyć,
        - czy wiesz, że podatność jest wykorzystywana,
        - czy i kiedy planujesz publikację.

        Możesz zgłosić podatność bez podawania danych. Bez kontaktu nie odpowiemy i nie zadamy pytań. Nie przesyłaj danych osobowych innych osób.

        ## Co robimy

        - Potwierdzamy otrzymanie zgłoszenia w ciągu {ack}.
        - Informujemy, czy przyjmujemy zgłoszenie jako podatność, w ciągu {decide}.
        - Informujemy o postępie prac nad poprawką i uzgadniamy z Tobą datę publikacji.
        - Gdy aktualizacja bezpieczeństwa jest dostępna, informujemy użytkowników produktu i publikujemy informację o usuniętej podatności.
        - Za Twoją zgodą wymieniamy Cię w tej publikacji.

        [Napisz tutaj, jeśli płacisz za zgłoszenia. Bez takiego zdania czytelnik uzna, że nie.]

        ## O co prosimy

        - Testuj tylko systemy, które są Twoje albo które wolno Ci testować.
        - Nie czytaj, nie zmieniaj i nie usuwaj cudzych danych. Gdy na nie trafisz, przerwij i zgłoś.
        - Nie zakłócaj działania usługi, nie stosuj socjotechniki ani dostępu fizycznego.
        - Daj nam czas na poprawkę, zanim opublikujesz podatność. [Podaj okres, na przykład 90 dni.]

        [Zdecyduj, czy zobowiązujesz się nie podejmować kroków prawnych wobec osób działających w dobrej wierze zgodnie z tą polityką, i napisz to własnymi słowami.]

        ## Dane osobowe

        Imię i kontakt wykorzystujemy tylko do obsługi zgłoszenia. [Dodaj administratora, podstawę prawną, okres przechowywania i prawa osoby zgłaszającej.]

        Ostatnia aktualizacja: [data]

        """;
}
