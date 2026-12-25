using WealthLedger.Application.OpeningBalances;
using WealthLedger.Domain.Lots;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.Infrastructure.Persistence;
using Xunit.Abstractions;
using static WealthLedger.Infrastructure.Tests.Persistence.QueryPlanCapture;

namespace WealthLedger.Infrastructure.Tests.Persistence;

public sealed class InventoryQueryPlanTests
{
    private readonly ITestOutputHelper _output;

    public InventoryQueryPlanTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task Inventory_ProductionQueriesUseExistingIndexesWithoutScans()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var seed = database.CreateContext())
        {
            await CoreLedgerTestData.SeedMasterDataAsync(seed);
            await new RecordOpeningBalanceUseCase(
                    new EfCoreOpeningBalanceReferenceStore(seed),
                    new EfCoreOpeningBalanceEffectiveHistoryReadStore(seed),
                    new EfCoreLedgerPostingStore(seed),
                    new EfCoreLedgerTransactionReadStore(seed),
                    new FixedTimeProvider(
                        new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero)))
                .ExecuteAsync(
                    "inventory-plan-fund-opening",
                    new RecordOpeningBalanceCommand(
                        CoreLedgerTestData.HouseholdId,
                        CoreLedgerTestData.PortfolioId,
                        CoreLedgerTestData.AccountId,
                        CoreLedgerTestData.FundAssetId,
                        new DateOnly(2026, 9, 1),
                        Quantity.FromDecimal(10m),
                        "SYNTHETIC-PLAN-OPENING",
                        "Synthetic query-plan opening.",
                        [
                            new OpeningBalanceLotCommand(
                                Quantity.FromDecimal(10m),
                                AcquiredOn: null,
                                CostBasis.Unknown())
                        ]));
        }

        // EF emits different SQL for null and non-null parameters, so each
        // representative shape is explained on its own.
        (Guid? AccountId, Guid? AssetId, DateOnly? AsOf)[] shapes =
        [
            (null, null, new DateOnly(2026, 9, 30)),
            (null, null, null),
            (
                CoreLedgerTestData.AccountId,
                CoreLedgerTestData.FundAssetId,
                new DateOnly(2026, 9, 30))
        ];

        foreach (var (accountId, assetId, asOf) in shapes)
        {
            var commands = await CaptureInventoryCommandsAsync(
                database,
                accountId,
                assetId,
                asOf);

            // Position entries, lot roots, then lot allocations.
            Assert.Equal(3, commands.Count);

            foreach (var captured in commands)
            {
                var details = await ExplainAsync(database, captured);
                _output.WriteLine(string.Join(Environment.NewLine, details));

                // M010 adds no inventory index: every table access must be a
                // search on an existing index, never a scan or an automatic
                // (temporary) index.
                Assert.DoesNotContain(
                    details,
                    detail => detail.StartsWith("SCAN ", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    details,
                    detail => detail.Contains(
                        "AUTOMATIC",
                        StringComparison.OrdinalIgnoreCase));
            }

            if (accountId is null)
            {
                Assert.Contains(
                    await ExplainAsync(database, commands[0]),
                    detail => detail.Contains(
                        "IX_LedgerTransaction_Household_Status_Date",
                        StringComparison.Ordinal));
            }
        }
    }

    private static Task<IReadOnlyList<CapturedCommand>>
        CaptureInventoryCommandsAsync(
            SqliteTestDatabase database,
            Guid? accountId,
            Guid? assetId,
            DateOnly? asOf)
        => CaptureAsync(database, async context =>
        {
            var store = new EfCoreInventoryReadStore(context);
            _ = await store.ListPositionEntryFactsAsync(
                CoreLedgerTestData.HouseholdId,
                null,
                accountId,
                null,
                assetId,
                asOf);
            _ = await store.ListLotFactsAsync(
                CoreLedgerTestData.HouseholdId,
                assetId,
                asOf);
        });

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        internal FixedTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
