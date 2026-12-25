using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WealthLedger.Infrastructure.Persistence;

namespace WealthLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Captures the commands production reads actually send, then explains them
/// with the same parameters. Each test asserts its own command count, indexes
/// and forbidden plan steps.
/// </summary>
internal static class QueryPlanCapture
{
    internal static async Task<IReadOnlyList<CapturedCommand>> CaptureAsync(
        SqliteTestDatabase database,
        Func<WealthLedgerDbContext, Task> read)
    {
        var interceptor = new ReaderCommandInterceptor();
        var options = new DbContextOptionsBuilder<WealthLedgerDbContext>()
            .UseSqlite(database.ConnectionString)
            .AddInterceptors(interceptor)
            .Options;

        await using var context = new WealthLedgerDbContext(options);
        await read(context);

        return interceptor.Commands;
    }

    internal static async Task<IReadOnlyList<string>> ExplainAsync(
        SqliteTestDatabase database,
        CapturedCommand captured)
    {
        await using var connection = new SqliteConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + captured.CommandText;

        foreach (var parameter in captured.Parameters)
        {
            command.Parameters.AddWithValue(
                parameter.Name,
                parameter.Value ?? DBNull.Value);
        }

        var details = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            details.Add(reader.GetString(3));
        }

        return details;
    }

    internal sealed record CapturedParameter(string Name, object? Value);

    internal sealed record CapturedCommand(
        string CommandText,
        IReadOnlyList<CapturedParameter> Parameters);

    private sealed class ReaderCommandInterceptor : DbCommandInterceptor
    {
        private readonly List<CapturedCommand> _commands = [];

        internal IReadOnlyList<CapturedCommand> Commands => _commands;

        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
        {
            _commands.Add(
                new CapturedCommand(
                    command.CommandText,
                    command.Parameters
                        .Cast<DbParameter>()
                        .Select(parameter => new CapturedParameter(
                            parameter.ParameterName,
                            parameter.Value))
                        .ToArray()));
            return ValueTask.FromResult(result);
        }
    }
}
