// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// Carries the tenant scope into the database session, where row-level security reads it (docs/17 §2). Before a
/// command runs, the session settings <c>aftory.tenant_id</c>, <c>aftory.cross_tenant</c> and <c>aftory.products</c>
/// ("all" or the member's products, docs/104) are brought in line with the scope, in one extra round trip, only when they
/// differ from what this connection already has.
/// </summary>
/// <remarks>
/// What a connection has is remembered per open: a connection back from the pool starts unknown (Npgsql resets the
/// session on return), and so does one whose transaction or savepoint rolled back, because a rollback also undoes
/// <c>set_config</c>. Unknown always costs the round trip, never a wrong tenant.
/// </remarks>
public static class TenantSession
{
    private static readonly ConditionalWeakTable<DbConnection, Applied> State = [];

    private sealed record Applied(Guid? TenantId, bool CrossTenant, string Products);

    public static void Forget(DbConnection connection) => State.Remove(connection);

    public static void Apply(DbConnection connection, DbTransaction? transaction, Guid? tenantId, bool crossTenant, IReadOnlyList<Guid>? products)
    {
        var wire = Wire(products);
        if (Matches(connection, tenantId, crossTenant, wire))
        {
            return;
        }

        using var command = Command(connection, transaction, tenantId, crossTenant, wire);
        command.ExecuteNonQuery();
        State.AddOrUpdate(connection, new Applied(tenantId, crossTenant, wire));
    }

    public static async Task ApplyAsync(DbConnection connection, DbTransaction? transaction, Guid? tenantId, bool crossTenant,
        IReadOnlyList<Guid>? products, CancellationToken ct)
    {
        var wire = Wire(products);
        if (Matches(connection, tenantId, crossTenant, wire))
        {
            return;
        }

        await using var command = Command(connection, transaction, tenantId, crossTenant, wire);
        await command.ExecuteNonQueryAsync(ct);
        State.AddOrUpdate(connection, new Applied(tenantId, crossTenant, wire));
    }

    private static bool Matches(DbConnection connection, Guid? tenantId, bool crossTenant, string products) =>
        State.TryGetValue(connection, out var applied) && applied.TenantId == tenantId && applied.CrossTenant == crossTenant && applied.Products == products;

    private static string Wire(IReadOnlyList<Guid>? products) => products is null ? "all" : string.Join(',', products);

    private static DbCommand Command(DbConnection connection, DbTransaction? transaction, Guid? tenantId, bool crossTenant, string products)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT set_config('aftory.tenant_id', @tenant, false), "
            + "set_config('aftory.cross_tenant', @cross, false), set_config('aftory.products', @products, false)";
        Add(command, "tenant", tenantId?.ToString("D") ?? string.Empty);
        Add(command, "cross", crossTenant ? "on" : "off");
        Add(command, "products", products);
        return command;
    }

    private static void Add(DbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}

/// <summary>Applies <see cref="TenantSession"/> before every command an <see cref="AftoryDbContext"/> sends.</summary>
public sealed class TenantSessionInterceptor : DbCommandInterceptor, IDbConnectionInterceptor, IDbTransactionInterceptor
{
    public static readonly TenantSessionInterceptor Instance = new();

    private TenantSessionInterceptor()
    {
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Apply(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await ApplyAsync(command, eventData, cancellationToken);
        return result;
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Apply(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await ApplyAsync(command, eventData, cancellationToken);
        return result;
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Apply(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        await ApplyAsync(command, eventData, cancellationToken);
        return result;
    }

    public void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => TenantSession.Forget(connection);

    public Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        TenantSession.Forget(connection);
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Forget(transaction);

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Forget(transaction);
        return Task.CompletedTask;
    }

    public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData) => Forget(transaction);

    public Task TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Forget(transaction);
        return Task.CompletedTask;
    }

    public void RolledBackToSavepoint(DbTransaction transaction, TransactionEventData eventData) => Forget(transaction);

    public Task RolledBackToSavepointAsync(DbTransaction transaction, TransactionEventData eventData, CancellationToken cancellationToken = default)
    {
        Forget(transaction);
        return Task.CompletedTask;
    }

    private static void Forget(DbTransaction transaction)
    {
        if (transaction.Connection is { } connection)
        {
            TenantSession.Forget(connection);
        }
    }

    private static void Apply(DbCommand command, CommandEventData eventData)
    {
        if (eventData.Context is AftoryDbContext db && command.Connection is { } connection)
        {
            TenantSession.Apply(connection, command.Transaction, db.SessionTenantId, db.SessionCrossTenant, db.SessionProducts);
        }
    }

    private static Task ApplyAsync(DbCommand command, CommandEventData eventData, CancellationToken ct) =>
        eventData.Context is AftoryDbContext db && command.Connection is { } connection
            ? TenantSession.ApplyAsync(connection, command.Transaction, db.SessionTenantId, db.SessionCrossTenant, db.SessionProducts, ct)
            : Task.CompletedTask;
}
