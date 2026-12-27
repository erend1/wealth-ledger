using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.FundTrades;
using WealthLedger.Application.PhysicalGold;
using WealthLedger.Domain.Ledger;
using WealthLedger.Domain.Lots;
using WealthLedger.Domain.Portfolios;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.Infrastructure.Persistence;
using WealthLedger.Infrastructure.Persistence.Rows;

namespace WealthLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Proves ADR-006 replay for a trade whose own same-key winner commits after
/// the late request looked its receipt up and before it opened its write
/// transaction.
/// </summary>
/// <remarks>
/// The order is forced, not raced: the late request's first receipt lookup
/// reads the real store, then the winner posts completely on its own context
/// and connection, and only then does the late request continue. In every
/// scenario the winner consumes exactly the state that the late request is
/// checked against, so the write transaction reaches one named refusal.
/// </remarks>
public sealed class TradeRetryReplayTests
{
    private const string WinnerKey = "trade-retry-winner";

    private const string OtherKey = "trade-retry-other";

    private static readonly Guid SourceVaultId =
        Guid.Parse("50000000-0000-0000-0000-0000000000d1");

    private static readonly Guid DestinationVaultId =
        Guid.Parse("50000000-0000-0000-0000-0000000000d2");

    private static readonly DateOnly ExecutionDate =
        CoreLedgerTestData.ExecutionDate;

    private static readonly TimeProvider Clock =
        new EvidenceTestData.FixedTimeProvider(
            new DateTimeOffset(2026, 8, 24, 12, 0, 0, TimeSpan.Zero));

    public enum LateRequest
    {
        /// <summary>Same key, same content: replays the original.</summary>
        SameCommand,

        /// <summary>Same key, other content: an idempotency conflict.</summary>
        ChangedContent,

        /// <summary>Another key: the refusal stands.</summary>
        DifferentKey
    }

    public static TheoryData<string, LateRequest> FundPurchaseRefusals
        => EveryLateRequest(FundTradeErrorCodes.NegativeCashNoteRequired);

    public static TheoryData<string, LateRequest> FundSaleRefusals
        => EveryLateRequest(
            FundTradeErrorCodes.StaleReviewedPlan,
            FundTradeErrorCodes.InsufficientFundQuantity,
            FundTradeErrorCodes.NegativeCashNoteRequired);

    public static TheoryData<string, LateRequest> GoldPurchaseRefusals
        => EveryLateRequest(PhysicalGoldErrorCodes.NegativeCashNoteRequired);

    public static TheoryData<string, LateRequest> GoldDisposalRefusals
        => EveryLateRequest(
            PhysicalGoldErrorCodes.InsufficientGrossWeight,
            PhysicalGoldErrorCodes.InsufficientPieces,
            PhysicalGoldErrorCodes.NegativeCashNoteRequired);

    [Theory]
    [MemberData(nameof(FundPurchaseRefusals))]
    public async Task FundPurchase_AfterItsWinnerCommitted_ReplaysOnlyTheSameCommand(
        string refusal,
        LateRequest late)
    {
        await using var database = await CreateSeededDatabaseAsync();
        await ContributeAsync(database, minorUnits: 100_00);

        await AssertLateRequestAsync(
            database,
            FundPurchaseCommand(10m, note: null),
            command => command with { ExternalReference = "RETRY-CHANGED" },
            RecordFundPurchaseAsync,
            refusal,
            late);
    }

    [Theory]
    [MemberData(nameof(FundSaleRefusals))]
    public async Task FundSale_AfterItsWinnerCommitted_ReplaysOnlyTheSameCommand(
        string refusal,
        LateRequest late)
    {
        await using var database = await CreateSeededDatabaseAsync();
        FundSaleCommand command;

        switch (refusal)
        {
            case FundTradeErrorCodes.StaleReviewedPlan:
                // The winner empties the oldest lot. The holding still covers
                // the quantity, but only from the newer lot.
                await PurchaseFundAsync(
                    database, 10m, new DateOnly(2026, 8, 10));
                await PurchaseFundAsync(database, 50m, ExecutionDate);
                command = FundSaleCommand(10m);
                break;

            case FundTradeErrorCodes.InsufficientFundQuantity:
                await PurchaseFundAsync(database, 50m, ExecutionDate);
                command = FundSaleCommand(40m);
                break;

            default:
                // 550.00 in, 500.00 out: the winner's net outflow of 50.00
                // uses up the cash while its lot keeps covering the plan.
                await ContributeAsync(database, minorUnits: 550_00);
                await PurchaseFundAsync(database, 50m, ExecutionDate);
                command = FundSaleCommand(10m) with
                {
                    Costs =
                    [
                        new FundTradeCostInput(
                            CostType.Commission,
                            CostTreatment.AdditionalCashOutflow,
                            Try(150_00))
                    ],
                    Note = null
                };
                break;
        }

        await using (var context = database.CreateContext())
        {
            var preview = await new PreviewFundSaleUseCase(
                    new EfCoreOpeningBalanceReferenceStore(context),
                    new EfCoreFundLotCustodyReadStore(
                        new EfCoreLedgerPostingStore(context)),
                    new EfCoreFundRealizedCostReadStore(context),
                    new LotAllocationService(),
                    Clock)
                .ExecuteAsync(command);

            command = command with
            {
                ReviewedPlan = preview.Plan
                    .Select(x => new ReviewedLotAllocation(
                        x.AssetLotId,
                        Quantity.FromRaw(x.ConsumedQuantityRawE8)))
                    .ToList(),
                ReviewedPlanFingerprint = preview.PlanFingerprint
            };
        }

        await AssertLateRequestAsync(
            database,
            command,
            x => x with { ExternalReference = "RETRY-CHANGED" },
            (context, submissions, key, x) =>
                new RecordFundSaleUseCase(
                        new EfCoreOpeningBalanceReferenceStore(context),
                        submissions,
                        new EfCoreLedgerPostingStore(context),
                        Clock)
                    .ExecuteAsync(key, x),
            refusal,
            late);
    }

    [Theory]
    [MemberData(nameof(GoldPurchaseRefusals))]
    public async Task GoldPurchase_AfterItsWinnerCommitted_ReplaysOnlyTheSameCommand(
        string refusal,
        LateRequest late)
    {
        await using var database = await CreateSeededDatabaseAsync();
        await ContributeAsync(database, minorUnits: 2_000_00);

        await AssertLateRequestAsync(
            database,
            GoldPurchaseCommand(pieceCount: 2, note: null),
            command => command with { ExternalReference = "RETRY-CHANGED" },
            RecordGoldPurchaseAsync,
            refusal,
            late);
    }

    [Theory]
    [MemberData(nameof(GoldDisposalRefusals))]
    public async Task GoldSale_AfterItsWinnerCommitted_ReplaysOnlyTheSameCommand(
        string refusal,
        LateRequest late)
    {
        await using var database = await CreateSeededDatabaseAsync();
        var selection = await PrepareGoldCustodyAsync(database, refusal);
        var needsCash =
            refusal == PhysicalGoldErrorCodes.NegativeCashNoteRequired;

        var command = new PhysicalGoldSaleCommand(
            CoreLedgerTestData.HouseholdId,
            CoreLedgerTestData.PortfolioId,
            SourceVaultId,
            CoreLedgerTestData.DestinationAccountId,
            CoreLedgerTestData.GoldAssetId,
            CoreLedgerTestData.CashAssetId,
            selection.GrossWeight,
            selection.PieceCount,
            [selection],
            Try(100_00),
            ExecutionDate,
            Costs: needsCash ? [GoldCommission(150_00)] : null,
            ExternalReference: "RETRY-GOLD-SALE",
            Note: needsCash ? null : "Synthetic retry sale.");

        await using (var context = database.CreateContext())
        {
            var preview = await new PreviewPhysicalGoldSaleUseCase(
                    new EfCoreOpeningBalanceReferenceStore(context),
                    new EfCorePhysicalGoldCustodyReadStore(
                        new EfCoreLedgerPostingStore(context)),
                    new EfCorePhysicalGoldRealizedCostReadStore(context),
                    Clock)
                .ExecuteAsync(command);

            command = command with
            {
                ReviewedPlanFingerprint = preview.PlanFingerprint
            };
        }

        await AssertLateRequestAsync(
            database,
            command,
            x => x with { ExternalReference = "RETRY-CHANGED" },
            (context, submissions, key, x) =>
                new RecordPhysicalGoldSaleUseCase(
                        new EfCoreOpeningBalanceReferenceStore(context),
                        submissions,
                        new EfCoreLedgerPostingStore(context),
                        Clock)
                    .ExecuteAsync(key, x),
            refusal,
            late);
    }

    [Theory]
    [MemberData(nameof(GoldDisposalRefusals))]
    public async Task GoldTransfer_AfterItsWinnerCommitted_ReplaysOnlyTheSameCommand(
        string refusal,
        LateRequest late)
    {
        await using var database = await CreateSeededDatabaseAsync();
        var selection = await PrepareGoldCustodyAsync(database, refusal);
        var needsCash =
            refusal == PhysicalGoldErrorCodes.NegativeCashNoteRequired;

        var command = new PhysicalGoldTransferCommand(
            CoreLedgerTestData.HouseholdId,
            CoreLedgerTestData.PortfolioId,
            SourceVaultId,
            CoreLedgerTestData.PortfolioId,
            DestinationVaultId,
            CoreLedgerTestData.GoldAssetId,
            selection.GrossWeight,
            selection.PieceCount,
            [selection],
            ExecutionDate,
            CashPortfolioId:
                needsCash ? CoreLedgerTestData.PortfolioId : null,
            CashAccountId:
                needsCash ? CoreLedgerTestData.DestinationAccountId : null,
            CashAssetId:
                needsCash ? CoreLedgerTestData.CashAssetId : null,
            Costs: needsCash ? [GoldCommission(50_00)] : null,
            ExternalReference: "RETRY-GOLD-TRANSFER",
            Note: needsCash ? null : "Synthetic retry transfer.");

        await using (var context = database.CreateContext())
        {
            var preview = await new PreviewPhysicalGoldTransferUseCase(
                    new EfCoreOpeningBalanceReferenceStore(context),
                    new EfCorePhysicalGoldCustodyReadStore(
                        new EfCoreLedgerPostingStore(context)),
                    Clock)
                .ExecuteAsync(command);

            command = command with
            {
                ReviewedPlanFingerprint = preview.PlanFingerprint
            };
        }

        await AssertLateRequestAsync(
            database,
            command,
            x => x with { ExternalReference = "RETRY-CHANGED" },
            (context, submissions, key, x) =>
                new RecordPhysicalGoldTransferUseCase(
                        new EfCoreOpeningBalanceReferenceStore(context),
                        submissions,
                        new EfCoreLedgerPostingStore(context),
                        Clock)
                    .ExecuteAsync(key, x),
            refusal,
            late);
    }

    /// <summary>
    /// Runs the late request around its winner and checks its answer, and that
    /// the winner's posting is the only one retained.
    /// </summary>
    private static async Task AssertLateRequestAsync<TCommand, TResult>(
        SqliteTestDatabase database,
        TCommand command,
        Func<TCommand, TCommand> changeContent,
        Func<WealthLedgerDbContext, ILedgerSubmissionStore, string, TCommand,
            Task<TResult>> record,
        string refusal,
        LateRequest late)
        where TResult : class
    {
        TResult? winner = null;
        PersistedFacts? afterWinner = null;

        await using var lateContext = database.CreateContext();
        var lateSubmissions = new InterleavingSubmissionStore(
            new EfCoreLedgerPostingStore(lateContext),
            async () =>
            {
                await using var context = database.CreateContext();
                winner = await record(
                    context,
                    new EfCoreLedgerPostingStore(context),
                    WinnerKey,
                    command);
                afterWinner = await ReadFactsAsync(database);
            });

        Task<TResult> RecordLateAsync()
            => record(
                lateContext,
                lateSubmissions,
                late == LateRequest.DifferentKey ? OtherKey : WinnerKey,
                late == LateRequest.ChangedContent
                    ? changeContent(command)
                    : command);

        switch (late)
        {
            case LateRequest.SameCommand:
                var replay = await RecordLateAsync();
                Assert.NotNull(winner);
                Assert.Equal(winner, replay);
                break;

            case LateRequest.ChangedContent:
                await Assert.ThrowsAsync<IdempotencyConflictException>(
                    RecordLateAsync);
                break;

            default:
                var failure = await Assert.ThrowsAnyAsync<Exception>(
                    RecordLateAsync);
                Assert.Equal(
                    refusal,
                    failure switch
                    {
                        FundTradeException fund => fund.ErrorCode,
                        PhysicalGoldException gold => gold.ErrorCode,
                        _ => failure.ToString()
                    });
                break;
        }

        Assert.NotNull(afterWinner);
        Assert.Equal(afterWinner, await ReadFactsAsync(database));
    }

    private static TheoryData<string, LateRequest> EveryLateRequest(
        params string[] refusals)
    {
        var data = new TheoryData<string, LateRequest>();

        foreach (var refusal in refusals)
        {
            foreach (var late in Enum.GetValues<LateRequest>())
            {
                data.Add(refusal, late);
            }
        }

        return data;
    }

    private static async Task<PersistedFacts> ReadFactsAsync(
        SqliteTestDatabase database)
    {
        await using var context = database.CreateContext();

        return new PersistedFacts(
            await context.LedgerTransactions.CountAsync(),
            await context.TransactionEntries.CountAsync(),
            await context.TransactionCostComponents.CountAsync(),
            await context.AssetLots.CountAsync(),
            await context.LotEntryAllocations.CountAsync(),
            await context.PhysicalGoldLotAllocationDetails.CountAsync(),
            await context.CommandReceipts.CountAsync());
    }

    private static async Task<SqliteTestDatabase> CreateSeededDatabaseAsync()
    {
        var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        await CoreLedgerTestData.SeedMasterDataAsync(context);

        context.Accounts.AddRange(
            Vault(SourceVaultId, "RETRY_VAULT_A"),
            Vault(DestinationVaultId, "RETRY_VAULT_B"));
        await context.SaveChangesAsync();

        return database;
    }

    private static AccountRow Vault(Guid id, string code)
        => new()
        {
            Id = id,
            HouseholdId = CoreLedgerTestData.HouseholdId,
            Code = code,
            Name = "Synthetic Retry Vault",
            Type = AccountType.PhysicalVault,
            IsActive = true,
            OpenedOn = new DateOnly(2026, 1, 1)
        };

    private static async Task ContributeAsync(
        SqliteTestDatabase database,
        long minorUnits)
        => await ReconciliationTestData.RecordContributionAsync(
            database.CreateContext,
            "trade-retry-contribution",
            minorUnits,
            ExecutionDate,
            accountId: CoreLedgerTestData.DestinationAccountId);

    private static async Task PurchaseFundAsync(
        SqliteTestDatabase database,
        decimal quantity,
        DateOnly executionDate)
    {
        await using var context = database.CreateContext();
        await RecordFundPurchaseAsync(
            context,
            new EfCoreLedgerPostingStore(context),
            $"trade-retry-setup-{executionDate:yyyyMMdd}",
            FundPurchaseCommand(quantity, "Synthetic retry setup.") with
            {
                ExecutionDate = executionDate
            });
    }

    /// <summary>
    /// Buys the custody lot and selects a part of it that runs the winner into
    /// the named refusal for any later request.
    /// </summary>
    private static async Task<PhysicalGoldSelectedLot> PrepareGoldCustodyAsync(
        SqliteTestDatabase database,
        string refusal)
    {
        // Twenty grams in five pieces, paid with 2,000.00.
        var (grams, pieces) = refusal switch
        {
            PhysicalGoldErrorCodes.InsufficientGrossWeight => (15m, 1),
            PhysicalGoldErrorCodes.InsufficientPieces => (5m, 3),
            _ => (5m, 1)
        };

        if (refusal == PhysicalGoldErrorCodes.NegativeCashNoteRequired)
        {
            // Leaves exactly the 50.00 that the winner's net outflow uses up.
            await ContributeAsync(database, minorUnits: 2_050_00);
        }

        await using var context = database.CreateContext();
        var purchase = await RecordGoldPurchaseAsync(
            context,
            new EfCoreLedgerPostingStore(context),
            "trade-retry-setup-gold",
            GoldPurchaseCommand(pieceCount: 5, "Synthetic retry setup."));

        return new PhysicalGoldSelectedLot(
            purchase.AssetLotId,
            Quantity.FromDecimal(grams),
            pieces);
    }

    private static Task<RecordFundPurchaseResult> RecordFundPurchaseAsync(
        WealthLedgerDbContext context,
        ILedgerSubmissionStore submissions,
        string idempotencyKey,
        RecordFundPurchaseCommand command)
        => new RecordFundPurchaseUseCase(
                new EfCoreOpeningBalanceReferenceStore(context),
                submissions,
                new EfCoreLedgerPostingStore(context),
                Clock)
            .ExecuteAsync(idempotencyKey, command);

    private static Task<RecordPhysicalGoldPurchaseResult>
        RecordGoldPurchaseAsync(
            WealthLedgerDbContext context,
            ILedgerSubmissionStore submissions,
            string idempotencyKey,
            PhysicalGoldPurchaseCommand command)
        => new RecordPhysicalGoldPurchaseUseCase(
                new EfCoreOpeningBalanceReferenceStore(context),
                submissions,
                new EfCoreLedgerPostingStore(context),
                Clock)
            .ExecuteAsync(idempotencyKey, command);

    private static RecordFundPurchaseCommand FundPurchaseCommand(
        decimal quantity,
        string? note)
        => new(
            CoreLedgerTestData.HouseholdId,
            CoreLedgerTestData.PortfolioId,
            CoreLedgerTestData.AccountId,
            CoreLedgerTestData.FundAssetId,
            CoreLedgerTestData.CashAssetId,
            Quantity.FromDecimal(quantity),
            UnitPrice.FromDecimal(10m, CurrencyCode.TRY),
            Try((long)(quantity * 10m * 100m)),
            ExecutionDate,
            ExternalReference: "RETRY-FUND-PURCHASE",
            Note: note,
            CashAccountId: CoreLedgerTestData.DestinationAccountId);

    private static FundSaleCommand FundSaleCommand(decimal quantity)
        => new(
            CoreLedgerTestData.HouseholdId,
            CoreLedgerTestData.PortfolioId,
            CoreLedgerTestData.AccountId,
            CoreLedgerTestData.DestinationAccountId,
            CoreLedgerTestData.FundAssetId,
            CoreLedgerTestData.CashAssetId,
            Quantity.FromDecimal(quantity),
            UnitPrice.FromDecimal(10m, CurrencyCode.TRY),
            Try((long)(quantity * 10m * 100m)),
            ExecutionDate,
            ExternalReference: "RETRY-FUND-SALE",
            Note: "Synthetic retry sale.");

    private static PhysicalGoldPurchaseCommand GoldPurchaseCommand(
        int pieceCount,
        string? note)
        => new(
            CoreLedgerTestData.HouseholdId,
            CoreLedgerTestData.PortfolioId,
            SourceVaultId,
            CoreLedgerTestData.DestinationAccountId,
            CoreLedgerTestData.GoldAssetId,
            CoreLedgerTestData.CashAssetId,
            Quantity.FromDecimal(20m),
            new Fineness(916_000),
            pieceCount,
            Try(2_000_00),
            ExecutionDate,
            ExternalReference: "RETRY-GOLD-PURCHASE",
            Note: note);

    private static PhysicalGoldCostInput GoldCommission(long minorUnits)
        => new(
            CostType.Commission,
            CostTreatment.AdditionalCashOutflow,
            Try(minorUnits));

    private static Money Try(long minorUnits)
        => Money.FromMinorUnits(minorUnits, CurrencyCode.TRY);

    private sealed record PersistedFacts(
        int Transactions,
        int Entries,
        int Costs,
        int Lots,
        int Allocations,
        int PieceMovements,
        int Receipts);

    /// <summary>
    /// Lets another writer commit after this request's first receipt lookup
    /// and before anything else it does.
    /// </summary>
    private sealed class InterleavingSubmissionStore(
        ILedgerSubmissionStore inner,
        Func<Task> afterFirstLookup)
        : ILedgerSubmissionStore
    {
        private bool _interleaved;

        public async Task<LedgerSubmissionReceipt?> FindReceiptAsync(
            LedgerSubmissionScope scope,
            CancellationToken cancellationToken = default)
        {
            var receipt = await inner.FindReceiptAsync(
                scope, cancellationToken);

            if (!_interleaved)
            {
                _interleaved = true;
                Assert.Null(receipt);
                await afterFirstLookup();
            }

            return receipt;
        }

        public Task<LedgerSubmissionCommitResult> TryCommitAsync(
            LedgerSubmissionReceipt receipt,
            LedgerTransaction transaction,
            IReadOnlyCollection<AssetLot> newLots,
            CancellationToken cancellationToken = default)
            => inner.TryCommitAsync(
                receipt, transaction, newLots, cancellationToken);
    }
}
