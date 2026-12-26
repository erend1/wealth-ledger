using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.Common;
using WealthLedger.Application.Inventory;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.OpeningBalances;
using WealthLedger.Application.Valuation;
using WealthLedger.Domain.Lots;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.Infrastructure.Persistence;
using Lifecycle = WealthLedger.Infrastructure.Tests.Persistence.InventoryLifecycleTests;
using Market = WealthLedger.Infrastructure.Tests.Persistence.MarketObservationTestData;

namespace WealthLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Dated valuation over real SQLite history, posted through the M007-M009 and
/// M003 use cases and priced through the M011 observation commands.
/// </summary>
public sealed class DatedValuationTests
{
    private const long Unit = 100_000_000L;

    private static readonly DateOnly AsOf = new(2026, 9, 30);
    private static readonly MarketSeriesInput EquitySeries =
        new(MarketSeriesKind.EquityClose, Lifecycle.EquityAssetId);

    [Fact]
    public async Task MixedHoldings_ReconcileToTheirObservationsAndTotal()
    {
        await using var database = await SeedHoldingsAsync();
        var nav = await PriceAsync(database, Market.Fund, AsOf.AddDays(-1), 16_12345600);
        var close = await PriceAsync(database, EquitySeries, AsOf.AddDays(-2), 99_99500000);
        var rate = await PriceAsync(database, Market.Fx, AsOf.AddDays(-3), 41_12345678);
        var gold = await PriceAsync(database, Market.Gold, AsOf.AddDays(-7), 4_000_12000000);

        var result = await ValueAsync(database, AsOf);
        var lines = result.Lines.ToDictionary(line => line.AssetCode);

        // 700 cash; 250 USD x 41.12345678; 20 units x 16.123456;
        // 5 shares x 99.995; (30 g at 916 + 4 g at 995) x 4,000.12.
        Assert.Equal(70_000, lines["TRY_CASH"].AmountMinorUnits);
        Assert.Equal(1_028_086, lines["USD_CASH"].AmountMinorUnits);
        Assert.Equal(32_247, lines["FUND_A"].AmountMinorUnits);
        Assert.Equal(49_998, lines["EQUITY_INVENTORY"].AmountMinorUnits);
        Assert.Equal(12_584_378, lines["GOLD_TEST"].AmountMinorUnits);
        Assert.Equal(31.46m, lines["GOLD_TEST"].FineWeightGrams);
        Assert.Equal(13_764_709, result.TotalMinorUnits);
        Assert.Equal(ValuationCompleteness.Complete, result.Completeness);
        Assert.Equal(
            result.Lines.Select(line => line.AssetCode).Order(StringComparer.Ordinal),
            result.Lines.Select(line => line.AssetCode));

        Assert.Equal((nav, 1), LegOf(lines["FUND_A"].Price));
        Assert.Equal((close, 2), LegOf(lines["EQUITY_INVENTORY"].Price));
        Assert.Equal((rate, 3), LegOf(lines["USD_CASH"].Fx));
        Assert.Equal((gold, 7), LegOf(lines["GOLD_TEST"].Price));
        Assert.Null(lines["TRY_CASH"].Price);
        Assert.Equal("SYN-SOURCE_1", lines["FUND_A"].Price!.Source.Code);

        static (Guid, int) LegOf(ValuationObservation? observation)
            => (observation!.ObservationId, observation.AgeDays);
    }

    [Fact]
    public async Task Quantities_EqualTheM010InventoryOnEveryDateAndScope()
    {
        await using var database = await SeedHoldingsAsync();

        for (var date = Lifecycle.OpeningDate.AddDays(-1); date <= AsOf; date = date.AddDays(1))
        {
            foreach (var portfolioId in new Guid?[]
                     {
                         null,
                         CoreLedgerTestData.PortfolioId,
                         Lifecycle.SidePortfolioId
                     })
            {
                await using var context = database.CreateContext();
                var inventory = await new ListPositionInventoryUseCase(
                        new EfCoreInventoryReadStore(context))
                    .ExecuteAsync(
                        new ListPositionInventoryQuery(
                            CoreLedgerTestData.HouseholdId,
                            portfolioId,
                            AsOf: date));
                var valuation = await ValueAsync(database, date, portfolioId);

                Assert.Equal(
                    inventory.Items
                        .GroupBy(item => item.AssetId)
                        .Select(group => (group.Key, group.Sum(item => item.QuantityRawE8)))
                        .Where(item => item.Item2 != 0)
                        .Order(),
                    valuation.Lines
                        .Select(line => (line.AssetId, line.QuantityRawE8))
                        .Order());
            }
        }
    }

    [Fact]
    public async Task ReversedSale_IsNettedOutOnItsOwnExecutionDate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var history = await Lifecycle.SeedLifecycleAsync(database);

        var cashBefore = history.GoldSaleDateBeforeReversal.Items
            .Single(item => item.AssetId == CoreLedgerTestData.CashAssetId);
        var after = (await ValueAsync(database, Lifecycle.GoldSaleDate)).Lines
            .Single(line => line.AssetId == CoreLedgerTestData.CashAssetId);

        Assert.Equal(750 * Unit, cashBefore.QuantityRawE8);
        Assert.Equal(65_000, after.AmountMinorUnits);
    }

    [Fact]
    public async Task Selection_FollowsRevisionsWithdrawalsAndBackfills()
    {
        await using var database = await SeedHoldingsAsync();
        var first = await PriceAsync(database, Market.Fund, AsOf.AddDays(-5), 10 * Unit);
        var second = await PriceAsync(database, Market.Fund, AsOf.AddDays(-2), 20 * Unit);

        // Another date, series and household never supply this price.
        _ = await PriceAsync(database, Market.Fund, AsOf.AddDays(1), 90 * Unit);
        _ = await PriceAsync(
            database,
            new MarketSeriesInput(MarketSeriesKind.FundNav, CoreLedgerTestData.OtherFundAssetId),
            AsOf,
            91 * Unit);
        _ = await PriceAsync(
            database, Market.Fund, AsOf, 92 * Unit, CoreLedgerTestData.OtherHouseholdId);

        Assert.Equal((second, 40_000L), await FundAsync());
        Assert.Equal((first, 20_000L), await FundAsync(AsOf.AddDays(-3)));
        Assert.Equal((null, null), await FundAsync(AsOf.AddDays(-6)));

        var corrected = await Market.ReplaceAsync(
            database.CreateContext, Key(), Market.ReplaceCommand(second, Market.Fund, 21 * Unit));
        Assert.Equal((corrected, 42_000L), await FundAsync());

        // A withdrawn date falls back to the earlier one, still by its own age.
        var withdrawn = await Market.WithdrawAsync(
            database.CreateContext, Key(), Market.WithdrawCommand(corrected));
        Assert.Equal((first, 20_000L), await FundAsync());
        Assert.Equal((first, null), await FundAsync(AsOf.AddDays(3), skipLater: true));

        var restored = await Market.ReplaceAsync(
            database.CreateContext, Key(), Market.ReplaceCommand(withdrawn, Market.Fund, 22 * Unit));
        Assert.Equal((restored, 44_000L), await FundAsync());

        // A backfill between both dates wins only where it is the latest.
        var backfill = await PriceAsync(database, Market.Fund, AsOf.AddDays(-4), 11 * Unit);
        Assert.Equal((restored, 44_000L), await FundAsync());
        Assert.Equal((backfill, 22_000L), await FundAsync(AsOf.AddDays(-3)));

        async Task<(Guid?, long?)> FundAsync(DateOnly? asOf = null, bool skipLater = false)
        {
            if (skipLater)
            {
                var later = (await Market.ListAsync(database.CreateContext, Market.Fund)).Items
                    .Single(item => item.IsCurrent
                                    && item.Observation.EffectiveDate == AsOf.AddDays(1));
                _ = await Market.WithdrawAsync(
                    database.CreateContext,
                    Key(),
                    Market.WithdrawCommand(later.Observation.Id));
            }

            var line = (await ValueAsync(database, asOf ?? AsOf)).Lines
                .Single(item => item.AssetId == CoreLedgerTestData.FundAssetId);

            return (line.Price?.ObservationId, line.AmountMinorUnits);
        }
    }

    [Fact]
    public async Task ConcurrentWrites_AreSeenByTheNextReadOnly()
    {
        await using var database = await SeedHoldingsAsync();
        Assert.Equal("wal", await database.ExecuteScalarAsync("PRAGMA journal_mode;"));
        _ = await PriceAsync(database, Market.Fund, AsOf, 10 * Unit);

        // Both writes commit after the snapshot's first read and before its
        // holdings and observations are read. That they can commit at all
        // shows that the snapshot holds no write lock.
        var during = await ValueAsync(
            database,
            AsOf,
            CoreLedgerTestData.PortfolioId,
            afterScopeRead: async () =>
            {
                _ = await PriceAsync(database, Market.Gold, AsOf, 100 * Unit);
                _ = await Lifecycle.RecordOpeningAsync(
                    database,
                    Key(),
                    Lifecycle.Opening(
                        CoreLedgerTestData.AccountId,
                        CoreLedgerTestData.CashAssetId,
                        1m,
                        []));
            });
        var after = await ValueAsync(database, AsOf, CoreLedgerTestData.PortfolioId);

        Assert.Equal((65_000L, null), CashAndGold(during));
        Assert.Equal((65_100L, 274_800L), CashAndGold(after));

        static (long?, long?) CashAndGold(DatedValuation result)
            => (
                result.Lines.Single(line => line.AssetCode == "TRY_CASH").AmountMinorUnits,
                result.Lines.Single(line => line.AssetCode == "GOLD_TEST").AmountMinorUnits);
    }

    // A restored database is in DELETE mode, where readers block a commit.
    [Fact]
    public async Task InDeleteJournalMode_AWriteWaitsForTheSnapshotToEnd()
    {
        await using var database = await SeedHoldingsAsync();
        Assert.Equal(
            "delete",
            await database.ExecuteScalarAsync("PRAGMA journal_mode = DELETE;"));
        await using var context = database.CreateContext();
        Task<Guid>? write = null;

        var inside = await new EfCoreReadSnapshot(context).ReadAsync(async token =>
        {
            _ = await context.MarketObservations.CountAsync(token);
            write = Task.Run(() => PriceAsync(database, Market.Fund, AsOf, Unit), token);

            // Well below the five-second busy timeout of the writer.
            await Task.WhenAny(write, Task.Delay(TimeSpan.FromSeconds(1), token));
            Assert.False(write.IsCompleted);

            return await context.MarketObservations.CountAsync(token);
        });
        _ = await write!;

        Assert.Equal(0, inside);
        Assert.Equal(1, await context.MarketObservations.CountAsync());
    }

    [Fact]
    public async Task Snapshot_IsJoinedByNestedReadsAndReleasedAfterwards()
    {
        await using var database = await SeedHoldingsAsync();
        await using var context = database.CreateContext();
        var snapshot = new EfCoreReadSnapshot(context);

        var (before, inside) = await snapshot.ReadAsync(async token =>
        {
            var first = await CountAsync(token);
            _ = await PriceAsync(database, Market.Fund, AsOf, Unit);

            return (first, await snapshot.ReadAsync(CountAsync, token));
        });

        Assert.Equal((0, 0), (before, inside));
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(1, await snapshot.ReadAsync(CountAsync));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => snapshot.ReadAsync<int>(
                _ => throw new InvalidOperationException("Synthetic read failure.")));
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(1, await snapshot.ReadAsync(CountAsync));

        Task<int> CountAsync(CancellationToken token)
            => context.MarketObservations.CountAsync(token);
    }

    [Fact]
    public async Task Result_IsEqualFromAFreshContextAndChangesNoStoredFact()
    {
        await using var database = await SeedHoldingsAsync();
        _ = await PriceAsync(database, Market.Fund, AsOf, 16_12345600);
        _ = await PriceAsync(database, Market.Gold, AsOf.AddDays(-9), 4_000 * Unit);
        var facts = await SnapshotAsync();

        var first = await ValueAsync(database, AsOf);
        var second = await ValueAsync(database, AsOf);

        Assert.Equal(ValuationCompleteness.Partial, first.Completeness);
        Assert.Equal(Describe(first), Describe(second));
        Assert.Equal(facts, await SnapshotAsync());

        async Task<(string, long, long)> SnapshotAsync()
            => (
                await Market.SnapshotOtherTablesAsync(database),
                await Market.CountAsync(database, "MarketObservation"),
                await Market.CountAsync(database, "MarketObservationCommandReceipt"));

        static string Describe(DatedValuation result)
            => string.Join(
                '\n',
                result.Lines
                    .Select(line => string.Join(
                        '|',
                        line.AssetId,
                        line.QuantityRawE8,
                        line.FineWeightGrams,
                        line.AmountMinorUnits,
                        line.Price?.ObservationId,
                        line.Price?.AgeDays,
                        line.Fx?.ObservationId,
                        string.Join(',', line.IssueCodes)))
                    .Append($"{result.Completeness}|{result.KnownSubtotalMinorUnits}|{result.TotalMinorUnits}"));
    }

    [Fact]
    public async Task Selection_IsOneIndexSearchPerSeriesWithoutASort()
    {
        await using var database = await SeedHoldingsAsync();

        for (var day = 0; day < 20; day++)
        {
            _ = await PriceAsync(database, Market.Fund, AsOf.AddDays(-day), (day + 1) * Unit);
            _ = await PriceAsync(database, Market.Gold, AsOf.AddDays(-day), (day + 1) * Unit);
        }

        var commands = await QueryPlanCapture.CaptureAsync(
            database,
            context => new EfCoreValuationReadStore(context).ListLatestEligibleAsync(
                CoreLedgerTestData.HouseholdId,
                [
                    MarketSeries.Create(
                        MarketSeriesKind.FundNav, CoreLedgerTestData.FundAssetId),
                    MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk)
                ],
                AsOf.AddDays(-10)));

        Assert.Equal(2, commands.Count);

        foreach (var command in commands)
        {
            var details = await QueryPlanCapture.ExplainAsync(database, command);

            Assert.Contains(
                details,
                detail => detail.Contains(
                              "IX_MarketObservation_Series_Effective_Recorded_Id",
                              StringComparison.Ordinal)
                          && detail.Contains(
                              "SeriesKey=? AND EffectiveDate<?",
                              StringComparison.Ordinal));
            Assert.Contains(
                details,
                detail => detail.Contains(
                    "UX_MarketObservation_Predecessor", StringComparison.Ordinal));
            Assert.DoesNotContain(
                details,
                detail => detail.StartsWith("SCAN ", StringComparison.Ordinal)
                          || detail.Contains("TEMP B-TREE", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task UnknownAndForeignScopes_AreOneNotFoundError()
    {
        await using var database = await SeedHoldingsAsync();
        var foreign = await Refuse(
            CoreLedgerTestData.HouseholdId, CoreLedgerTestData.OtherPortfolioId);
        var unknownPortfolio = await Refuse(CoreLedgerTestData.HouseholdId, Guid.NewGuid());
        var unknownHousehold = await Refuse(Guid.NewGuid(), null);

        Assert.Equal(ValuationErrorCodes.ScopeNotFound, foreign.ErrorCode);
        Assert.Equal(foreign.ErrorCode, unknownPortfolio.ErrorCode);
        Assert.Equal(foreign.ErrorCode, unknownHousehold.ErrorCode);
        Assert.Single(
            new[] { foreign.Message, unknownPortfolio.Message, unknownHousehold.Message }
                .Distinct());

        // A household without holdings is a valid scope.
        var empty = await ValueAsync(
            database, AsOf, householdId: CoreLedgerTestData.OtherHouseholdId);
        Assert.Equal(0, empty.TotalMinorUnits);

        Task<ValuationException> Refuse(Guid householdId, Guid? portfolioId)
            => Assert.ThrowsAsync<ValuationException>(
                () => ValueAsync(database, AsOf, portfolioId, householdId));
    }

    // The M010 lifecycle, a side portfolio, and gold of a second fineness.
    private static async Task<SqliteTestDatabase> SeedHoldingsAsync()
    {
        var database = await SqliteTestDatabase.CreateAsync();
        _ = await Lifecycle.SeedLifecycleAsync(database);
        _ = await Lifecycle.SeedSideScopeAsync(database);
        _ = await Lifecycle.RecordOpeningAsync(
            database,
            Key(),
            Lifecycle.Opening(
                Lifecycle.SourceVaultId,
                CoreLedgerTestData.GoldAssetId,
                4m,
                [
                    new OpeningBalanceLotCommand(
                        Quantity.FromDecimal(4m),
                        AcquiredOn: null,
                        CostBasis.Unknown(),
                        new PhysicalGoldLotDetail(new Fineness(995_000), pieceCount: 1))
                ],
                Lifecycle.SidePortfolioId));

        return database;
    }

    private static Task<Guid> PriceAsync(
        SqliteTestDatabase database,
        MarketSeriesInput series,
        DateOnly effectiveDate,
        long priceRawE8,
        Guid? householdId = null)
    {
        // The lifecycle equity is quoted in TRY, unlike the shared test equity.
        var command = Market.RecordCommand(series, effectiveDate, priceRawE8, householdId);

        return Market.RecordAsync(
            database.CreateContext,
            Key(),
            command with { Quote = command.Quote with { CurrencyCode = "TRY" } });
    }

    private static async Task<DatedValuation> ValueAsync(
        SqliteTestDatabase database,
        DateOnly asOf,
        Guid? portfolioId = null,
        Guid? householdId = null,
        Func<Task>? afterScopeRead = null)
    {
        await using var context = database.CreateContext();

        return await new DeriveDatedValuationUseCase(
                new EfCoreReadSnapshot(context),
                new InterruptedReadStore(new EfCoreValuationReadStore(context), afterScopeRead),
                new EfCoreInventoryReadStore(context),
                Market.Clock())
            .ExecuteAsync(
                new DatedValuationQuery(
                    householdId ?? CoreLedgerTestData.HouseholdId,
                    asOf,
                    portfolioId));
    }

    private static string Key() => Guid.NewGuid().ToString("N");

    private sealed class InterruptedReadStore(
        IValuationReadStore inner,
        Func<Task>? afterScopeRead) : IValuationReadStore
    {
        public async Task<ValuationScope?> FindScopeAsync(
            Guid householdId,
            Guid? portfolioId,
            CancellationToken cancellationToken = default)
        {
            var scope = await inner.FindScopeAsync(householdId, portfolioId, cancellationToken);

            if (afterScopeRead is not null)
            {
                await afterScopeRead();
            }

            return scope;
        }

        public Task<IReadOnlyList<MarketObservation>> ListLatestEligibleAsync(
            Guid householdId,
            IReadOnlyCollection<MarketSeries> series,
            DateOnly asOf,
            CancellationToken cancellationToken = default)
            => inner.ListLatestEligibleAsync(householdId, series, asOf, cancellationToken);
    }
}
