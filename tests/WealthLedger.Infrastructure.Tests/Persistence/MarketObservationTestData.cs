using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Infrastructure.Persistence;
using WealthLedger.Infrastructure.Persistence.Rows;

namespace WealthLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Synthetic market observation helpers over real SQLite files.
/// </summary>
internal static class MarketObservationTestData
{
    internal const string PreviousMigration =
        "20261028082512_010_ReconciliationPersistence";

    internal const string CurrentMigration =
        "20261225065940_011_MarketObservationPersistence";

    internal static readonly Guid EquityAssetId =
        Guid.Parse("60000000-0000-0000-0000-0000000000f1");

    internal static readonly DateTimeOffset Now =
        new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    internal static readonly DateOnly EffectiveDate = new(2026, 10, 30);

    internal static readonly MarketSeriesInput Fund =
        new(MarketSeriesKind.FundNav, CoreLedgerTestData.FundAssetId);

    internal static readonly MarketSeriesInput Equity =
        new(MarketSeriesKind.EquityClose, EquityAssetId);

    internal static readonly MarketSeriesInput Fx =
        new(MarketSeriesKind.FxRate, ForeignCurrencyCode: "USD");

    internal static readonly MarketSeriesInput Gold =
        new(MarketSeriesKind.PhysicalGoldBidAsk);

    internal static async Task SeedAsync(Func<WealthLedgerDbContext> createContext)
    {
        await using var context = createContext();
        await CoreLedgerTestData.SeedMasterDataAsync(context);
        await AddEquityAsync(context);
    }

    internal static async Task AddEquityAsync(WealthLedgerDbContext context)
    {
        context.Assets.Add(new AssetRow
        {
            Id = EquityAssetId,
            Code = "EQUITY_A",
            Name = "Test Equity A",
            Type = AssetType.Equity,
            BaseUnit = AssetUnit.Share,
            BaseCurrencyCode = "USD",
            LotTrackingMode = LotTrackingMode.Required,
            IsActive = true,
            CreatedAtUtc = CoreLedgerTestData.CreatedAtUtc
        });
        await context.SaveChangesAsync();
    }

    internal static MarketQuoteInput Quote(MarketSeriesInput series, long price = 12_345_678_901)
        => series.Kind switch
        {
            MarketSeriesKind.FundNav => new(MarketQuoteUnit.FundUnit, "TRY", price),
            MarketSeriesKind.EquityClose => new(MarketQuoteUnit.Share, "USD", price),
            MarketSeriesKind.FxRate => new(MarketQuoteUnit.ForeignCurrencyUnit, "TRY", price),
            _ => new(MarketQuoteUnit.FineGram, "TRY", BidRawE8: price, AskRawE8: price + 1)
        };

    internal static MarketQuoteSourceInput Source(string label = "Synthetic bulletin")
        => new("SYN-SOURCE_1", label);

    internal static RecordMarketObservationCommand RecordCommand(
        MarketSeriesInput series,
        DateOnly? effectiveDate = null,
        long price = 12_345_678_901,
        Guid? householdId = null)
        => new(
            householdId ?? CoreLedgerTestData.HouseholdId,
            series,
            effectiveDate ?? EffectiveDate,
            Quote(series, price),
            Source());

    internal static ReplaceMarketObservationCommand ReplaceCommand(
        Guid expected,
        MarketSeriesInput series,
        long price = 22_345_678_901)
        => new(
            CoreLedgerTestData.HouseholdId,
            expected,
            Quote(series, price),
            Source("Synthetic corrected bulletin"),
            "Synthetic correction.");

    internal static WithdrawMarketObservationCommand WithdrawCommand(Guid expected)
        => new(CoreLedgerTestData.HouseholdId, expected, "Synthetic withdrawal.");

    internal static async Task<Guid> RecordAsync(
        Func<WealthLedgerDbContext> createContext,
        string key,
        RecordMarketObservationCommand command,
        DateTimeOffset? now = null)
    {
        await using var context = createContext();
        return (await new RecordMarketObservationUseCase(
                new EfCoreMarketObservationStore(context),
                new EfCoreMarketObservationReadStore(context),
                Clock(now))
            .ExecuteAsync(key, command)).ObservationId;
    }

    internal static async Task<Guid> ReplaceAsync(
        Func<WealthLedgerDbContext> createContext,
        string key,
        ReplaceMarketObservationCommand command,
        DateTimeOffset? now = null)
    {
        await using var context = createContext();
        return (await new ReplaceMarketObservationUseCase(
                new EfCoreMarketObservationStore(context),
                new EfCoreMarketObservationReadStore(context),
                Clock(now))
            .ExecuteAsync(key, command)).ObservationId;
    }

    internal static async Task<Guid> WithdrawAsync(
        Func<WealthLedgerDbContext> createContext,
        string key,
        WithdrawMarketObservationCommand command,
        DateTimeOffset? now = null)
    {
        await using var context = createContext();
        return (await new WithdrawMarketObservationUseCase(
                new EfCoreMarketObservationStore(context),
                new EfCoreMarketObservationReadStore(context),
                Clock(now))
            .ExecuteAsync(key, command)).ObservationId;
    }

    internal static async Task<MarketObservationRevision> GetAsync(
        Func<WealthLedgerDbContext> createContext,
        Guid observationId,
        Guid? householdId = null)
    {
        await using var context = createContext();
        return await new GetMarketObservationUseCase(
                new EfCoreMarketObservationReadStore(context))
            .ExecuteAsync(new GetMarketObservationQuery(
                householdId ?? CoreLedgerTestData.HouseholdId,
                observationId));
    }

    internal static async Task<MarketObservationHistoryPage> ListAsync(
        Func<WealthLedgerDbContext> createContext,
        MarketSeriesInput series,
        string? cursor = null,
        Guid? householdId = null)
    {
        await using var context = createContext();
        return await new ListMarketObservationHistoryUseCase(
                new EfCoreMarketObservationReadStore(context))
            .ExecuteAsync(new ListMarketObservationHistoryQuery(
                householdId ?? CoreLedgerTestData.HouseholdId,
                series,
                cursor));
    }

    internal static TimeProvider Clock(DateTimeOffset? now = null)
        => new EvidenceTestData.FixedTimeProvider(now ?? Now);

    internal static async Task<long> CountAsync(SqliteTestDatabase database, string table)
        => Convert.ToInt64(
            await database.ExecuteScalarAsync($"SELECT COUNT(*) FROM \"{table}\";"),
            CultureInfo.InvariantCulture);

    /// <summary>
    /// Every row of every table outside the market region, so a test can prove
    /// that observation commands leave all other facts unchanged.
    /// </summary>
    internal static async Task<string> SnapshotOtherTablesAsync(SqliteTestDatabase database)
    {
        await using var connection = new SqliteConnection(database.ConnectionString);
        await connection.OpenAsync();
        var tables = new List<string>();

        await using (var list = connection.CreateCommand())
        {
            list.CommandText =
                """
                SELECT name FROM sqlite_master
                WHERE type = 'table' AND name NOT LIKE 'MarketObservation%' AND name NOT LIKE 'sqlite_%'
                ORDER BY name;
                """;
            await using var reader = await list.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var snapshot = new StringBuilder();

        foreach (var table in tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM \"{table}\";";
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();

            while (await reader.ReadAsync())
            {
                rows.Add(string.Join(
                    '|',
                    Enumerable.Range(0, reader.FieldCount).Select(index => reader.GetValue(index) switch
                    {
                        DBNull => "NULL",
                        byte[] bytes => Convert.ToHexString(bytes),
                        var value => Convert.ToString(value, CultureInfo.InvariantCulture)
                    })));
            }

            rows.Sort(StringComparer.Ordinal);
            snapshot.Append(table).Append(':').Append(rows.Count).Append('\n')
                .AppendJoin('\n', rows).Append('\n');
        }

        return snapshot.ToString();
    }
}
