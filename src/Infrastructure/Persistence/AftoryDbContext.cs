// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// Single PostgreSQL database for the modular monolith (ADR-006). Each module will own its
/// tables inside the "aftory" schema; tenant-scoped entities arrive with PSCP-005.
/// </summary>
public sealed class AftoryDbContext(DbContextOptions<AftoryDbContext> options) : DbContext(options)
{
    public const string Schema = "aftory";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        base.OnModelCreating(modelBuilder);
    }
}
