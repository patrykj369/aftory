// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Commands;

/// <summary>
/// Platform-operator command: "Aftory.Api password-link &lt;login&gt;" (PSCP-155). Prints a one-time link for a new password,
/// for the case no administrator can help: the last one lost theirs, or the encryption secret was replaced.
/// </summary>
internal static class PasswordLinkCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        if (args.Length != 2)
        {
            await output.WriteLineAsync("Usage: Aftory.Api password-link <login>");
            return 2;
        }

        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.Operator, "cli:password-link", null);
        var result = await scope.ServiceProvider.GetRequiredService<LocalAccountService>().IssueResetAsync(args[1], CancellationToken.None);
        if (!result.Ok)
        {
            await output.WriteLineAsync("There is no account with a password under this login.");
            return 1;
        }

        var address = scope.ServiceProvider.GetRequiredService<IConfiguration>()["Webhooks:PublicUrl"]?.Trim().TrimEnd('/');
        await output.WriteLineAsync($"Link for a new password (single use, expires {result.Value!.ExpiresAt:u}):");
        await output.WriteLineAsync($"  {address}/new-password#token={result.Value.Token}");
        await output.WriteLineAsync("Send it to that person only. The link is not stored and cannot be shown again.");
        return 0;
    }
}
