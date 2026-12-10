// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// What a production instance must not run without (PSCP-059, docs/17 §2): the secret that encrypts the
/// data-protection keys, and a database role that row-level security binds.
/// </summary>
public static class ProductionGuards
{
    /// <summary>Fails start-up in Production when the key encryption secret is missing.</summary>
    public static void CheckStartup(IHostEnvironment environment, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (environment.IsProduction() && !KeyEncryptionKeys.From(configuration).Configured)
        {
            throw new InvalidOperationException(
                "DataProtection__KeyEncryptionKey is not set. Production keeps the data-protection keys encrypted with a secret outside the " +
                "database (docs/49): generate one with 'openssl rand -base64 32' (aftoryctl does this on install and upgrade).");
        }
    }

    /// <summary>Why the runtime's database role escapes row-level security, or null when it does not.</summary>
    public static async Task<string?> RoleProblemAsync(AftoryDbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var problem = await db.Database.SqlQueryRaw<string>("""
            SELECT CASE WHEN r.rolsuper THEN 'is a superuser'
                        WHEN r.rolbypassrls THEN 'has BYPASSRLS'
                        WHEN EXISTS (SELECT 1 FROM pg_tables t WHERE t.schemaname = 'aftory' AND t.tableowner = current_user) THEN 'owns the tables'
                        ELSE '' END AS "Value"
              FROM pg_roles r WHERE r.rolname = current_user
            """).SingleAsync(ct);
        return problem.Length == 0 ? null : $"The database role the runtime connects as {problem}, so row-level security does not apply to it. " +
            "Connect the API and the worker as aftory_api and aftory_worker (created by 'Aftory.Api migrate', docs/49).";
    }
}

/// <summary>Readiness: unhealthy in Production when the runtime role escapes row-level security; a warning elsewhere.</summary>
public sealed class DatabaseRoleHealthCheck(AftoryDbContext db, IHostEnvironment environment) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var problem = await ProductionGuards.RoleProblemAsync(db, cancellationToken);
        return problem is null ? HealthCheckResult.Healthy()
            : environment.IsProduction() ? HealthCheckResult.Unhealthy(problem)
            : HealthCheckResult.Degraded(problem);
    }
}
