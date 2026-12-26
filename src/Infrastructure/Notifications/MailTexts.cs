// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Identity;

namespace Aftory.Infrastructure.Notifications;

public sealed record MailText(string Subject, string Body);

/// <summary>What the messages about accounts say (docs/106 §2). Plain text, with the link on a line of its own.</summary>
public static class MailTexts
{
    /// <summary>How the invited person gets in: a new password, the one they have, or the company's own sign-in.</summary>
    public enum Entry
    {
        NewPassword = 1,
        ExistingAccount = 2,
        CompanySignIn = 3,
    }

    public static MailText Invitation(string language, string organisation, InvitedPerson person, string? invitedBy, Entry entry, string link, DateTimeOffset expires)
    {
        var pl = language == "pl";
        var until = Until(expires);
        var who = invitedBy is null
            ? pl ? $"Masz zaproszenie do Aftory w organizacji {organisation}." : $"You are invited to Aftory at {organisation}."
            : pl ? $"{invitedBy} zaprasza Cię do Aftory w organizacji {organisation}." : $"{invitedBy} invites you to Aftory at {organisation}.";
        var how = (entry, pl) switch
        {
            (Entry.NewPassword, true) => $"Konto jest już przygotowane. Twój login: {person.Login}\n\nAby dokończyć rejestrację, otwórz link i ustaw hasło:",
            (Entry.NewPassword, false) => $"Your account is prepared. Your login: {person.Login}\n\nTo finish the registration, open the link and set a password:",
            (Entry.ExistingAccount, true) => $"Masz już konto w Aftory. Twój login: {person.Login}\n\nAby dołączyć, otwórz link i zaloguj się dotychczasowym hasłem:",
            (Entry.ExistingAccount, false) => $"You already have an account in Aftory. Your login: {person.Login}\n\nTo join, open the link and sign in with the password you have:",
            (_, true) => "Aby dołączyć, otwórz link i zaloguj się kontem firmowym:",
            _ => "To join, open the link and sign in with your company account:",
        };
        return pl
            ? new($"Zaproszenie do Aftory: {organisation}",
                $"Dzień dobry, {person.DisplayName}!\n\n{who}\n\n{how}\n{link}\n\nLink działa raz i jest ważny do {until}. Nie przekazuj go nikomu.\n\nJeśli nie wiesz, skąd to zaproszenie, zignoruj tę wiadomość.\n")
            : new($"Invitation to Aftory: {organisation}",
                $"Hello {person.DisplayName},\n\n{who}\n\n{how}\n{link}\n\nThe link works once and is valid until {until}. Do not pass it on.\n\nIf you do not know this invitation, ignore this message.\n");
    }

    public static MailText PasswordLink(string language, string organisation, string link, DateTimeOffset expires) => language == "pl"
        ? new("Aftory: nowe hasło",
            $"Dzień dobry!\n\nAdministrator organizacji {organisation} przygotował link do ustawienia nowego hasła w Aftory:\n{link}\n\nLink działa raz i jest ważny do {Until(expires)}. Do tego czasu działa dotychczasowe hasło.\n\nJeśli nie prosisz o nowe hasło, zignoruj tę wiadomość i powiedz o niej administratorowi.\n")
        : new("Aftory: new password",
            $"Hello,\n\nAn administrator of {organisation} prepared a link to set a new password in Aftory:\n{link}\n\nThe link works once and is valid until {Until(expires)}. Until then your current password works.\n\nIf you did not ask for a new password, ignore this message and tell your administrator.\n");

    public static MailText Test(string language) => language == "pl"
        ? new("Aftory: skrzynka działa", "Ta wiadomość testowa potwierdza, że Aftory może wysyłać pocztę z tej skrzynki.\n")
        : new("Aftory: the mailbox works", "This test message confirms that Aftory can send mail from this mailbox.\n");

    private static string Until(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
}
