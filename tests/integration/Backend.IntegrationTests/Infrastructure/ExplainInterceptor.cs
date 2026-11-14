using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace WorkflowApp.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// EXPLAINs each reader query whose SQL contains <paramref name="marker"/> (keeping the last plan), with the exact SQL
/// and parameters EF sends, on the same connection. Sequential scans are disabled so a small test table does not tempt the planner away
/// from the indexes under test. The query itself still runs afterwards.
/// </summary>
public sealed class ExplainInterceptor(string marker) : DbCommandInterceptor
{
    public string? Plan { get; private set; }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains(marker, StringComparison.Ordinal))
        {
            await using var setting = command.Connection!.CreateCommand();
            setting.CommandText = "SET enable_seqscan = off";
            await setting.ExecuteNonQueryAsync(cancellationToken);

            await using var explain = command.Connection.CreateCommand();
            explain.CommandText = "EXPLAIN (FORMAT JSON) " + command.CommandText;
            foreach (DbParameter parameter in command.Parameters)
            {
                var copy = explain.CreateParameter();
                copy.ParameterName = parameter.ParameterName;
                copy.Value = parameter.Value;
                copy.DbType = parameter.DbType;
                explain.Parameters.Add(copy);
            }
            Plan = JsonSerializer.Serialize(JsonDocument.Parse((string)(await explain.ExecuteScalarAsync(cancellationToken))!));
        }
        return result;
    }
}
