// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// Used only by "dotnet ef migrations add". Generating a migration needs no live database,
/// so the connection string is a placeholder without credentials.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AftoryDbContext>
{
    public AftoryDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AftoryDbContext>()
            .UseNpgsql("Host=localhost;Database=aftory_design_time", npgsql =>
                npgsql.MigrationsHistoryTable("__ef_migrations_history", AftoryDbContext.Schema))
            .Options;
        return new AftoryDbContext(options);
    }
}
