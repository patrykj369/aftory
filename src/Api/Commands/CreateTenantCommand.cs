// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Commands;

/// <summary>
/// Platform-operator command: "Aftory.Api create-tenant &lt;slug&gt; &lt;name&gt; [first name, last name, e-mail, login]". Creates an
/// organisation and prints a one-time administrator invitation, which also goes out by e-mail when the installation has a mail
/// server (PSCP-158). Without the person's data the administrator introduces themselves. The operator never becomes a
/// member and gets no access to tenant data (docs/07 §1).
/// </summary>
internal static class CreateTenantCommand
{
    /// <summary>The whole link when the installation knows its address (AFTORY_PUBLIC_URL), otherwise only its path.</summary>
    internal static string InvitationAddress(string? publicUrl, string token) => $"{publicUrl?.Trim().TrimEnd('/')}/invite#token={token}";

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        InvitedPerson? person = null;
        if (args.Length is 6 or 7)
        {
            (person, var wrong) = InvitedPerson.From(args[3], args[4], args[5], args.Length == 7 ? args[6] : null);
            if (person is null)
            {
                await output.WriteLineAsync($"Not a valid {wrong switch { "firstName" => "first name", "lastName" => "last name", "email" => "e-mail address", _ => "login" }}.");
                return 2;
            }
        }
        else if (args.Length != 3)
        {
            await output.WriteLineAsync("Usage: Aftory.Api create-tenant <slug> <name> [<first name> <last name> <e-mail> [<login>]]");
            await output.WriteLineAsync("       slug: lowercase letters, digits, hyphens. The person: its first administrator; the login is the e-mail when left out.");
            return 2;
        }

        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.Operator, "cli:create-tenant", null);
        var identity = scope.ServiceProvider.GetRequiredService<IdentityService>();
        var result = await identity.CreateTenantAsync(args[1], args[2], person, CancellationToken.None);
        switch (result.Error)
        {
            case IdentityError.None:
                var issued = result.Value!;
                await output.WriteLineAsync($"Tenant created: {issued.TenantId}");
                await output.WriteLineAsync($"Administrator invitation (single use, expires {issued.ExpiresAt:u}):");
                await output.WriteLineAsync($"  {InvitationAddress(scope.ServiceProvider.GetRequiredService<IConfiguration>()["Webhooks:PublicUrl"], issued.Token)}");
                await output.WriteLineAsync("Open it to set a password or sign in. The link is not stored and cannot be shown again.");
                scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(issued.TenantId);
                var mail = await scope.ServiceProvider.GetRequiredService<AccountMail>().InviteAsync(issued, null, null, CancellationToken.None);
                if (mail.Status != "off")
                {
                    await output.WriteLineAsync(mail.Status == "sent" ? $"Also sent to {mail.Address}." : $"Not sent to {mail.Address} ({mail.Reason}): pass the link on yourself.");
                }

                return 0;
            case IdentityError.Conflict:
                await output.WriteLineAsync($"A tenant with slug '{args[1]}' already exists.");
                return 1;
            default:
                await output.WriteLineAsync("Invalid slug or name.");
                return 2;
        }
    }
}
