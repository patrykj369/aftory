// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

namespace Aftory.Shop;

/// <summary>
/// The letters of the shop: the key to the buyer, the notice of a payment to the owner, and a reminder before a paid year
/// ends. Without a mail server, which only test mode allows, they are written as files next to the orders.
/// </summary>
internal sealed partial class Mailer(ShopOptions options, ILogger<Mailer> logger)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public Task<bool> TryKeyAsync(Order order, Payment payment, CancellationToken ct)
    {
        var first = order.Payments[0].Id == payment.Id;
        var pl = order.Lang == "pl";
        var manage = options.At($"manage/{order.Token}");
        var page = $"{options.BuyPage(order.Lang)}#order={order.Token}";
        var text = pl
            ? $"""
              Dzień dobry,

              {(first ? $"dziękujemy za zakup Aftory. Płatność {Money(order.Total, true)} dotarła." : $"dotarła kolejna płatność za Aftory: {Money(order.Total, true)}.")}

              Firma: {order.Buyer.Company}
              Licencja: {order.Number}, do {order.Installations} aktywnych instalacji
              Opłacone do: {Day(payment.PaidUntil)}

              Klucz licencji:

              {payment.Key}

              {(first
                  ? "W Aftory otwórz Ustawienia, potem Licencja, i wklej klucz. Robisz to raz: następny Aftory pobierze samo. Jeśli Twój serwer nie ma dostępu do internetu, wklej klucz z kolejnego e-maila."
                  : "Aftory pobierze ten klucz samo w ciągu doby. Wklej go ręcznie tylko wtedy, gdy Twój serwer nie ma dostępu do internetu albo odnawianie jest wyłączone.")}

              {(order.Yearly
                  ? $"Abonament roczny nie odnawia się sam. {RenewableDaysText(true)} przed końcem napiszemy, jak go przedłużyć."
                  : $"Abonament odnawia się co miesiąc. Kartę zmienisz i abonament zakończysz tutaj: {manage}")}
              Zamówienie: {page}
              Te linki otwierają Twoje zamówienie bez hasła, więc nie przekazuj ich dalej.

              Rachunek albo fakturę wyślemy osobno.{(first ? " W załącznikach są umowa i regulamin zakupu, które obowiązują przy tym zamówieniu." : "")}

              {options.SellerName}
              {options.SellerEmail}
              """
            : $"""
              Hello,

              {(first ? $"thank you for buying Aftory. Your payment of {Money(order.Total, false)} has arrived." : $"the next payment for Aftory has arrived: {Money(order.Total, false)}.")}

              Company: {order.Buyer.Company}
              License: {order.Number}, up to {order.Installations} active installations
              Paid until: {Day(payment.PaidUntil)}

              License key:

              {payment.Key}

              {(first
                  ? "In Aftory open Settings, then License, and paste the key. You do this once: Aftory fetches the next one itself. If your server has no internet access, paste the key from the next e-mail."
                  : "Aftory fetches this key itself within a day. Paste it by hand only if your server has no internet access or renewal is switched off.")}

              {(order.Yearly
                  ? $"A yearly subscription does not renew itself. {RenewableDaysText(false)} before it ends we will write how to extend it."
                  : $"The subscription renews every month. Change the card or end the subscription here: {manage}")}
              Your order: {page}
              These links open your order without a password, so do not pass them on.

              The invoice follows separately.{(first ? " Attached are the agreement and the purchase terms that apply to this order." : "")}

              {options.SellerName}
              {options.SellerEmail}
              """;
        return TrySendAsync(order.Buyer.Email, Subject(pl ? (first ? "Twój klucz licencji Aftory" : "Kolejny klucz licencji Aftory") : first ? "Your Aftory license key" : "Your next Aftory license key"), text, first ? Documents(pl) : [], order.Number, ct);
    }

    /// <summary>Everything the owner needs for the invoice, in Polish.</summary>
    public Task<bool> TryNoticeAsync(Order order, Payment payment, (long Sold, DateOnly? PassedOn) quarter, CancellationToken ct) => TrySendAsync(options.SellerEmail, Subject($"{(quarter.PassedOn is null ? "" : "Próg kwartału przekroczony. ")}Wpłata {Money(order.Total, true)}: {order.Buyer.Company}"), $"""
        Wpłata za Aftory. Wystaw rachunek albo fakturę.

        Nabywca: {order.Buyer.Company}
        Numer podatkowy: {order.Buyer.TaxId}
        Adres: {order.Buyer.Street}, {order.Buyer.PostalCode} {order.Buyer.City}, {order.Buyer.Country}
        E-mail: {order.Buyer.Email}

        Pozycja: licencja Aftory do {order.Installations} aktywnych instalacji, abonament {(order.Yearly ? "roczny" : "miesięczny")}, opłacony do {Day(payment.PaidUntil)}
        Netto: {Money(order.Net, true)}
        VAT: {Money(order.Vat, true)}
        Razem: {Money(order.Total, true)}
        Data wpłaty: {payment.PaidAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC
        Numer u operatora: {payment.Id}
        Licencja: {order.Number}

        Sprzedaż netto w tym kwartale: {Money(quarter.Sold, true)}{(quarter.PassedOn is { } day ? $". Próg {Money((long)(options.QuarterAlert * 100), true)} przekroczony {Day(day)}." : "")}
        """, [], order.Number, ct);

    public Task<bool> TryReminderAsync(Order order, CancellationToken ct)
    {
        var pl = order.Lang == "pl";
        var page = $"{options.BuyPage(order.Lang)}#order={order.Token}";
        return TrySendAsync(order.Buyer.Email, Subject(pl ? $"Licencja Aftory kończy się {Day(order.PaidUntil!.Value)}" : $"Your Aftory license ends on {Day(order.PaidUntil!.Value)}"), pl
            ? $"""
              Dzień dobry,

              roczny abonament Aftory firmy {order.Buyer.Company} jest opłacony do {Day(order.PaidUntil!.Value)}. Nie odnowi się sam.

              Przedłużysz go tutaj: {page}
              Nowy rok zacznie się po obecnym, więc nic nie tracisz, płacąc wcześniej. Aftory samo pobierze nowy klucz.

              Jeśli nie chcesz przedłużać, nic nie rób. Dane w Aftory zostają u Ciebie.

              {options.SellerName}
              {options.SellerEmail}
              """
            : $"""
              Hello,

              the yearly Aftory subscription of {order.Buyer.Company} is paid until {Day(order.PaidUntil!.Value)}. It does not renew itself.

              Extend it here: {page}
              The new year starts after the current one, so paying early costs you nothing. Aftory fetches the new key itself.

              If you do not want to extend it, do nothing. Your data in Aftory stays with you.

              {options.SellerName}
              {options.SellerEmail}
              """, [], order.Number, ct);
    }

    public static string Money(long grosze, bool pl)
    {
        var whole = (grosze / 100).ToString("#,0", CultureInfo.InvariantCulture);
        var rest = (grosze % 100).ToString("00", CultureInfo.InvariantCulture);
        return pl ? $"{whole.Replace(',', ' ')},{rest} zł" : $"PLN {whole}.{rest}";
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string RenewableDaysText(bool pl) => pl ? $"{Sales.RenewableDays} dni" : $"{Sales.RenewableDays} days";

    private string Subject(string text) => options.IsTest ? $"[TEST] {text}" : text;

    /// <summary>As .txt, which opens everywhere.</summary>
    private static List<(string File, string Name)> Documents(bool pl) => pl
        ? [("UMOWA_KOMERCYJNA.md", "umowa-aftory.txt"), ("AFTORY_COMMUNITY.md", "zalacznik-do-umowy-community.txt"), ("REGULAMIN_ZAKUPU.md", "regulamin-zakupu.txt")]
        : [("COMMERCIAL_AGREEMENT.en.md", "aftory-agreement.txt"), ("AFTORY_COMMUNITY.en.md", "annex-community-terms.txt"), ("PURCHASE_TERMS.en.md", "purchase-terms.txt")];

    private async Task<bool> TrySendAsync(string to, string subject, string body, List<(string File, string Name)> documents, string number, CancellationToken ct)
    {
        using var mail = new MailMessage
        {
            From = new MailAddress(options.MailFrom.Length > 0 ? options.MailFrom : options.SellerEmail, "Aftory", Encoding.UTF8),
            Subject = subject,
            SubjectEncoding = Encoding.UTF8,
            Body = body,
            BodyEncoding = Encoding.UTF8,
        };
        mail.To.Add(to);
        mail.ReplyToList.Add(options.SellerEmail);
        mail.Headers.Add("Auto-Submitted", "auto-generated");
        foreach (var (file, name) in documents)
        {
            mail.Attachments.Add(new Attachment(new MemoryStream(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "legal", file), ct)), name, "text/plain; charset=utf-8")
            {
                TransferEncoding = TransferEncoding.Base64,
            });
        }

        using var client = new SmtpClient();
        if (options.SmtpHost.Length > 0)
        {
            client.Host = options.SmtpHost;
            client.Port = options.SmtpPort;
            client.EnableSsl = options.SmtpStartTls;
            if (options.SmtpUser.Length > 0)
            {
                client.Credentials = new NetworkCredential(options.SmtpUser, options.SmtpPassword);
            }
        }
        else
        {
            client.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            client.PickupDirectoryLocation = Directory.CreateDirectory(Path.GetFullPath(Path.Combine(options.DataPath, "mail"))).FullName;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            await client.SendMailAsync(mail, limit.Token);
            return true;
        }
        catch (Exception ex) when (ex is SmtpException or IOException or SocketException or InvalidOperationException or AuthenticationException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // Neither the address nor the answer of the server, which may repeat it.
            LogFailed(logger, number, ex is SmtpException smtp ? smtp.StatusCode.ToString() : ex.GetType().Name);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "An e-mail about licence {Number} did not leave ({Reason}); trying again in the next round")]
    private static partial void LogFailed(ILogger logger, string number, string reason);
}
