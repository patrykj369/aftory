// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Commands;

/// <summary>
/// Platform-operator command: "Aftory.Api create-tenant &lt;slug&gt; &lt;name&gt;". Creates an
/// organisation and prints a one-time administrator invitation. The operator never becomes a
/// member and gets no access to tenant data (docs/07 §1).
/// </summary>
internal static class CreateTenantCommand
{
    /// <summary>The whole link when the installation knows its address (AFTORY_PUBLIC_URL), otherwise only its path.</summary>
    internal static string InvitationAddress(string? publicUrl, string token) => $"{publicUrl?.Trim().TrimEnd('/')}/invite#token={token}";

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        if (args.Length != 3)
        {
            await output.WriteLineAsync("Usage: Aftory.Api create-tenant <slug> <name>   (slug: lowercase letters, digits, hyphens)");
            return 2;
        }

        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.Operator, "cli:create-tenant", null);
        var identity = scope.ServiceProvider.GetRequiredService<IdentityService>();
        var result = await identity.CreateTenantAsync(args[1], args[2], CancellationToken.None);
        switch (result.Error)
        {
            case IdentityError.None:
                var issued = result.Value!;
                await output.WriteLineAsync($"Tenant created: {issued.TenantId}");
                await output.WriteLineAsync($"Administrator invitation (single use, expires {issued.ExpiresAt:u}):");
                await output.WriteLineAsync($"  {InvitationAddress(scope.ServiceProvider.GetRequiredService<IConfiguration>()["Webhooks:PublicUrl"], issued.Token)}");
                await output.WriteLineAsync("Open it, sign in and accept. The link is not stored and cannot be shown again.");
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
