// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Commands;

/// <summary>
/// Removes an organisation (PSCP-052, docs/50 §5). Two platform-operator commands, run by aftoryctl purge-tenant:
/// <list type="bullet">
/// <item>"Aftory.Api purge-tenant &lt;slug&gt; --confirm &lt;slug&gt;" in the migrate container (owner connection): removes the
/// organisation and all its rows (<see cref="TenantPurge"/>) and prints its id.</item>
/// <item>"Aftory.Api purge-tenant-files &lt;tenant id&gt;" in the API container (it holds the document volume): removes the
/// organisation's original documents, only once the organisation no longer exists in the database.</item>
/// </list>
/// Prints counts only, never tenant data.
/// </summary>
internal static class PurgeTenantCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        if (args.Length != 4 || args[2] != "--confirm" || args[1] != args[3])
        {
            await output.WriteLineAsync("Usage: Aftory.Api purge-tenant <slug> --confirm <slug>   (removes the organisation and ALL its data, history included)");
            return 2;
        }

        var configuration = services.GetRequiredService<IConfiguration>();
        var owner = configuration.GetConnectionString(DatabaseMigrator.MigrationsConnectionStringName);
        if (string.IsNullOrEmpty(owner))
        {
            await output.WriteLineAsync("Needs the owner connection (ConnectionStrings__AftoryMigrations): run it in the migrate container (aftoryctl purge-tenant).");
            return 2;
        }

        var result = await TenantPurge.PurgeAsync(owner, args[1], "cli:purge-tenant", CancellationToken.None);
        if (result is null)
        {
            await output.WriteLineAsync($"No organisation with slug '{args[1]}'.");
            return 1;
        }

        await output.WriteLineAsync($"Purged tenant {result.TenantId}: {result.Rows} rows in {result.Tables} tables, {result.Users} users without another organisation.");
        await output.WriteLineAsync($"tenant-id={result.TenantId}");
        return 0;
    }

    public static async Task<int> RunFilesAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        if (args.Length != 2 || !Guid.TryParse(args[1], out var tenantId))
        {
            await output.WriteLineAsync("Usage: Aftory.Api purge-tenant-files <tenant id>");
            return 2;
        }

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            if (await db.Tenants.AnyAsync(t => t.Id == tenantId))
            {
                await output.WriteLineAsync("The organisation still exists: run purge-tenant first.");
                return 1;
            }
        }

        var root = services.GetRequiredService<StorageOptions>().RawPath;
        var dir = Path.Combine(root, tenantId.ToString("N"));
        if (!Directory.Exists(dir))
        {
            await output.WriteLineAsync("No stored documents for this organisation.");
            return 0;
        }

        var files = 0;
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
            files++;
        }

        Directory.Delete(dir, recursive: true);
        await output.WriteLineAsync($"Removed {files} stored documents.");
        return 0;
    }
}
