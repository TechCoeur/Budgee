using System.Data.Common;
using Budgee.Application.Shared;
using Microsoft.EntityFrameworkCore.Diagnostics;
namespace Budgee.Infrastructure.Persistence;

// Set tenant context on each opened pooled connection. Npgsql resets session settings on return to the pool.
public sealed class UserConnectionInterceptor(ICurrentUser user) : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = Command(connection); command.ExecuteNonQuery();
    }
    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default)
    {
        await using var command = Command(connection); await command.ExecuteNonQueryAsync(ct);
    }
    private DbCommand Command(DbConnection connection)
    {
        var command = connection.CreateCommand(); command.CommandText = "SELECT set_config('budgee.user_id', @tenant, false)";
        var parameter = command.CreateParameter(); parameter.ParameterName = "tenant"; parameter.Value = user.Id.ToString(); command.Parameters.Add(parameter);
        return command;
    }
}
