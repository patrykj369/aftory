// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Identity;

namespace Aftory.Api.Commands;

/// <summary>
/// Platform-operator command: "Aftory.Api domain-check" (PSCP-156). Says for each domain controller whether Aftory reaches
/// it, trusts its certificate and finds the right domain there. Asks for no name and no password.
/// </summary>
internal static class DomainCheckCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, TextWriter output)
    {
        var directory = services.GetRequiredService<DomainDirectory>();
        if (!directory.Enabled)
        {
            await output.WriteLineAsync("No Windows domain is set (AFTORY_DOMAIN in .env).");
            return 2;
        }

        var results = await directory.ProbeAsync(CancellationToken.None);
        foreach (var (controller, problem) in results)
        {
            await output.WriteLineAsync($"{controller}: {problem ?? $"ok, serves {directory.Options.Name}"}");
        }

        return results.Any(r => r.Problem is null) ? 0 : 1;
    }
}
