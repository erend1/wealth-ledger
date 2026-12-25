using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Infrastructure.Persistence;
using static WealthLedger.Infrastructure.Tests.Persistence.MarketObservationTestData;

namespace WealthLedger.Infrastructure.Tests.Persistence;

public sealed class MarketObservationQueryPlanTests
{
    private const string SeriesIndex = "IX_MarketObservation_Series_Effective_Recorded_Id";

    [Fact]
    public async Task ObservationReads_SearchIndexesWithoutScansOrSorts()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        var id = await RecordAsync(database.CreateContext, "plan", RecordCommand(Fund));
        var interceptor = new ReaderCommandInterceptor();
        var options = new DbContextOptionsBuilder<WealthLedgerDbContext>()
            .UseSqlite(database.ConnectionString)
            .AddInterceptors(interceptor)
            .Options;

        await using (var context = new WealthLedgerDbContext(options))
        {
            var store = new EfCoreMarketObservationReadStore(context);
            var series = MarketSeries.Create(MarketSeriesKind.FundNav, CoreLedgerTestData.FundAssetId);
            _ = await store.ListHistoryAsync(CoreLedgerTestData.HouseholdId, series, 51, after: null);
            _ = await store.ListHistoryAsync(
                CoreLedgerTestData.HouseholdId,
                series,
                51,
                new MarketObservationCursorKey(EffectiveDate, Now, id));
            _ = await store.FindAsync(CoreLedgerTestData.HouseholdId, id);
        }

        Assert.Equal(3, interceptor.Commands.Count);

        for (var index = 0; index < interceptor.Commands.Count; index++)
        {
            var (text, parameters) = interceptor.Commands[index];
            var details = await ExplainAsync(database, text, parameters);
            AssertIndexed(details);
            Assert.Contains(details, detail => detail.Contains("UX_MarketObservation_Predecessor", StringComparison.Ordinal));

            if (index < 2)
            {
                Assert.Contains(details, detail => detail.Contains(SeriesIndex, StringComparison.Ordinal));
            }
        }

        // A deep page must also seek on the date, not walk the series.
        var (pageText, pageParameters) = interceptor.Commands[1];
        Assert.Contains(
            await ExplainAsync(database, pageText, pageParameters),
            detail => detail.Contains("SeriesKey=? AND EffectiveDate<?", StringComparison.Ordinal));
    }

    /// <summary>
    /// The eligible as-of selection belongs to the valuation slice. This pins
    /// that its natural query is already covered by an index.
    /// </summary>
    [Fact]
    public async Task EligibleAsOfSelection_IsAnIndexSearch()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();

        var details = await ExplainAsync(
            database,
            """
            SELECT observation."Id", observation."PriceE8"
            FROM "MarketObservation" AS observation
            WHERE observation."HouseholdId" = $household
              AND observation."SeriesKey" = $series
              AND observation."EffectiveDate" <= $asOf
              AND observation."RevisionKindCode" <> 'WITHDRAWAL'
              AND NOT EXISTS (
                  SELECT 1
                  FROM "MarketObservation" AS successor
                  WHERE successor."PredecessorId" = observation."Id"
              )
            ORDER BY observation."EffectiveDate" DESC
            LIMIT 1;
            """,
            [
                new("$household", CoreLedgerTestData.HouseholdId.ToString("D")),
                new("$series", "FX_RATE:USD"),
                new("$asOf", "2026-10-30")
            ]);

        AssertIndexed(details);
        Assert.Contains(details, detail => detail.Contains(SeriesIndex, StringComparison.Ordinal));
        Assert.Contains(
            details,
            detail => detail.Contains("UX_MarketObservation_Predecessor", StringComparison.Ordinal));
    }

    private static void AssertIndexed(IReadOnlyList<string> details)
    {
        Assert.NotEmpty(details);
        Assert.DoesNotContain(
            details,
            detail => detail.StartsWith("SCAN ", StringComparison.Ordinal)
                && !detail.StartsWith("SCAN CONSTANT", StringComparison.Ordinal));
        Assert.DoesNotContain(details, detail => detail.Contains("AUTOMATIC", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(details, detail => detail.Contains("TEMP B-TREE", StringComparison.Ordinal));
    }

    private static async Task<IReadOnlyList<string>> ExplainAsync(
        SqliteTestDatabase database,
        string sql,
        IReadOnlyList<KeyValuePair<string, object?>> parameters)
    {
        await using var connection = new SqliteConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + sql;

        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        var details = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            details.Add(reader.GetString(3));
        }

        return details;
    }

    private sealed class ReaderCommandInterceptor : DbCommandInterceptor
    {
        internal List<(string Text, KeyValuePair<string, object?>[] Parameters)> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add((
                command.CommandText,
                command.Parameters
                    .Cast<DbParameter>()
                    .Select(parameter => KeyValuePair.Create(parameter.ParameterName, parameter.Value))
                    .ToArray()));
            return ValueTask.FromResult(result);
        }
    }
}
