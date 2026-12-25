using System.Globalization;
using WealthLedger.Application.Common;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.FundTrades;
using WealthLedger.Application.Tests.FundTrades;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.Ledger;
using WealthLedger.Domain.Lots;
using WealthLedger.Domain.Portfolios;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.Tests.CoreLedger
{
    public sealed class CoreLedgerUseCaseTests
    {
        private static readonly Guid HouseholdId =
            Guid.Parse("10000000-0000-0000-0000-000000000001");

        private static readonly Guid OtherHouseholdId =
            Guid.Parse("10000000-0000-0000-0000-000000000002");

        private static readonly Guid PortfolioId =
            Guid.Parse("20000000-0000-0000-0000-000000000001");

        private static readonly Guid AccountId =
            Guid.Parse("30000000-0000-0000-0000-000000000001");

        private static readonly Guid CashAssetId =
            Guid.Parse("40000000-0000-0000-0000-000000000001");

        private static readonly Guid FundAssetId =
            Guid.Parse("40000000-0000-0000-0000-000000000002");

        private static readonly Guid HouseholdMemberId =
            Guid.Parse("50000000-0000-0000-0000-000000000001");

        private static readonly DateTimeOffset RecordedAtUtc =
            new(2026, 8, 24, 10, 0, 0, TimeSpan.Zero);

        private static readonly DateOnly ExecutionDate =
            new(2026, 8, 24);

        private const string ContributionIdempotencyKey =
            "contribution-2026-08-24-001";

        private const string FundPurchaseIdempotencyKey =
            "fund-purchase-2026-08-24-001";

        [Fact]
        public async Task Contribution_BuildsAndPostsDomainAggregate()
        {
            var references = CreateReferenceData();
            references.HouseholdMember = new HouseholdMemberReference(
                HouseholdMemberId,
                HouseholdId,
                IsActive: true);
            var store = new StubLedgerSubmissionStore();
            var useCase = new RecordContributionUseCase(
                references,
                store,
                new FixedTimeProvider(RecordedAtUtc));

            var result = await useCase.ExecuteAsync(
                ContributionIdempotencyKey,
                new RecordContributionCommand(
                    HouseholdId,
                    PortfolioId,
                    AccountId,
                    CashAssetId,
                    Money.FromMinorUnits(12_345, CurrencyCode.TRY),
                    CashFlowCategory.Other,
                    ExecutionDate,
                    HouseholdMemberId));

            var transaction = Assert.IsType<LedgerTransaction>(
                store.Transaction);
            var entry = Assert.Single(transaction.Entries);

            Assert.Equal(result.TransactionId, transaction.Id);
            Assert.Equal(TransactionType.Contribution, transaction.Type);
            Assert.Equal(TransactionStatus.Posted, transaction.Status);
            Assert.Equal(12_345_000_000, entry.QuantityDelta.RawE8);
            Assert.Equal(EntryRole.Principal, entry.Role);
            Assert.Equal(
                HouseholdMemberId,
                transaction.CashFlowDetail?.HouseholdMemberId);
            Assert.Empty(store.NewLots);
        }

        [Fact]
        public async Task FundPurchase_BuildsPostedTransactionAndAcquisitionLot()
        {
            var references = CreateFundTradeReferences();
            var store = new StubLedgerSubmissionStore();
            var posting = new FundTradePostingStoreFake();
            var useCase = new RecordFundPurchaseUseCase(
                references,
                store,
                posting,
                new FixedTimeProvider(RecordedAtUtc));
            var quantity = Quantity.FromDecimal(6_412.34918m);
            var unitPrice = UnitPrice.FromDecimal(
                4.678473m,
                CurrencyCode.TRY);
            var consideration = Money.FromMinorUnits(
                3_000_000,
                CurrencyCode.TRY);

            var result = await useCase.ExecuteAsync(
                FundPurchaseIdempotencyKey,
                new RecordFundPurchaseCommand(
                    HouseholdId,
                    PortfolioId,
                    AccountId,
                    FundAssetId,
                    CashAssetId,
                    quantity,
                    unitPrice,
                    consideration,
                    ExecutionDate,
                    ExternalReference: "PURCHASE-TEST",
                    Note: "Synthetic fund purchase"));

            var transaction = Assert.IsType<LedgerTransaction>(
                posting.Transaction);
            var lot = Assert.IsType<AssetLot>(posting.NewLot);
            var principal = transaction.Entries.Single(
                x => x.Role == EntryRole.Principal);
            var cash = transaction.Entries.Single(
                x => x.Role == EntryRole.Consideration);
            var allocation = Assert.Single(lot.Allocations);

            Assert.Equal(
                1,
                posting.CommitCalls);

            var receipt =
                Assert.IsType<LedgerSubmissionReceipt>(
                    posting.AttemptedReceipt);

            Assert.Equal(
                result.TransactionId,
                receipt.TransactionId);

            Assert.Equal(
                result.AssetLotId,
                receipt.AssetLotId);

            Assert.Equal(
                LedgerOperationCodes.RecordFundPurchase,
                receipt.Scope.OperationCode);

            Assert.Equal(
                FundPurchaseIdempotencyKey,
                receipt.Scope.IdempotencyKey);

            Assert.Equal(result.TransactionId, transaction.Id);
            Assert.Equal(result.AssetLotId, lot.Id);
            Assert.Equal(TransactionStatus.Posted, transaction.Status);
            Assert.Equal(quantity.RawE8, principal.QuantityDelta.RawE8);
            Assert.Equal(unitPrice, principal.UnitPrice);
            Assert.Equal(-3_000_000_000_000, cash.QuantityDelta.RawE8);
            Assert.Equal(principal.Id, lot.OpeningTransactionEntryId);
            Assert.Equal(quantity.RawE8, allocation.QuantityDelta.RawE8);
            Assert.Equal(CostBasisStatus.Known, lot.CostBasis.Status);
            Assert.Equal(consideration, lot.CostBasis.Amount);
        }

        [Fact]
        public async Task Contribution_RejectsCrossHouseholdLocationBeforeWriting()
        {
            var references = CreateReferenceData();
            references.Location = references.Location! with
            {
                AccountHouseholdId = OtherHouseholdId
            };
            var store = new StubLedgerSubmissionStore();
            var useCase = new RecordContributionUseCase(
                references,
                store,
                new FixedTimeProvider(RecordedAtUtc));

            var exception = await Assert.ThrowsAsync<ApplicationRuleViolationException>(
                () => useCase.ExecuteAsync(
                    ContributionIdempotencyKey,
                    new RecordContributionCommand(
                        HouseholdId,
                        PortfolioId,
                        AccountId,
                        CashAssetId,
                        Money.FromMinorUnits(100, CurrencyCode.TRY),
                        CashFlowCategory.Other,
                        ExecutionDate)));

            Assert.Contains("same household", exception.Message);
            Assert.Null(store.Transaction);
            Assert.Equal(0, store.TryCommitCalls);
        }

        // The host zone decides the operating date, so each case sits on one
        // side of midnight in UTC or in a zone east or west of it.
        [Theory]
        [InlineData("2026-08-24T23:59:59Z", 0, "2026-08-24")]
        [InlineData("2026-08-25T00:00:00Z", 0, "2026-08-25")]
        [InlineData("2026-08-24T20:59:59Z", 3, "2026-08-24")]
        [InlineData("2026-08-24T21:00:00Z", 3, "2026-08-25")]
        [InlineData("2026-08-25T04:59:59Z", -5, "2026-08-24")]
        [InlineData("2026-08-25T05:00:00Z", -5, "2026-08-25")]
        public async Task Contribution_AcceptsTheOperatingDateAndRefusesTheNextDay(
            string utcNow,
            int hostOffsetHours,
            string operatingDate)
        {
            var clock = new FixedTimeProvider(
                DateTimeOffset.Parse(utcNow, CultureInfo.InvariantCulture),
                TimeZoneInfo.CreateCustomTimeZone(
                    "Synthetic host zone",
                    TimeSpan.FromHours(hostOffsetHours),
                    displayName: null,
                    standardDisplayName: null));
            var today = DateOnly.ParseExact(
                operatingDate,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture);

            var acceptedStore = new StubLedgerSubmissionStore();
            await new RecordContributionUseCase(
                    CreateReferenceData(),
                    acceptedStore,
                    clock)
                .ExecuteAsync(
                    ContributionIdempotencyKey,
                    CreateContributionCommand() with { ExecutionDate = today });

            Assert.Equal(today, acceptedStore.Transaction?.ExecutionDate);
            Assert.Equal(1, acceptedStore.TryCommitCalls);

            var refusedStore = new StubLedgerSubmissionStore();
            var exception = await Assert.ThrowsAsync<ApplicationRuleViolationException>(
                () => new RecordContributionUseCase(
                        CreateReferenceData(),
                        refusedStore,
                        clock)
                    .ExecuteAsync(
                        ContributionIdempotencyKey,
                        CreateContributionCommand() with
                        {
                            ExecutionDate = today.AddDays(1)
                        }));

            Assert.Contains("future", exception.Message, StringComparison.Ordinal);
            Assert.Null(refusedStore.Transaction);
            Assert.Equal(0, refusedStore.TryCommitCalls);
        }

        [Fact]
        public async Task Contribution_ReadsTheClockOnce()
        {
            var clock = new FixedTimeProvider(RecordedAtUtc);
            var store = new StubLedgerSubmissionStore();

            await new RecordContributionUseCase(
                    CreateReferenceData(),
                    store,
                    clock)
                .ExecuteAsync(
                    ContributionIdempotencyKey,
                    CreateContributionCommand());

            Assert.Equal(1, clock.UtcNowReads);
            Assert.Equal(RecordedAtUtc, store.Transaction?.PostedAtUtc);
            Assert.Equal(RecordedAtUtc, store.AttemptedReceipt?.CreatedAtUtc);
        }

        [Fact]
        public async Task Contribution_ReplayOfAFutureDatedReceipt_ReturnsTheOriginal()
        {
            // Recorded before the rule existed: the date is still ahead.
            var command = CreateContributionCommand() with
            {
                ExecutionDate = ExecutionDate.AddDays(7)
            };
            var originalTransactionId = Guid.Parse(
                "60000000-0000-0000-0000-000000000003");
            var store = new StubLedgerSubmissionStore
            {
                ExistingReceipt = new LedgerSubmissionReceipt(
                    new LedgerSubmissionScope(
                        HouseholdId,
                        LedgerOperationCodes.RecordContribution,
                        ContributionIdempotencyKey),
                    RecordContributionCommandFingerprint.ComputeCurrent(command),
                    originalTransactionId,
                    AssetLotId: null,
                    CreatedAtUtc: RecordedAtUtc)
            };

            var result = await new RecordContributionUseCase(
                    CreateReferenceData(),
                    store,
                    new FixedTimeProvider(RecordedAtUtc))
                .ExecuteAsync(ContributionIdempotencyKey, command);

            Assert.Equal(originalTransactionId, result.TransactionId);
            Assert.Equal(0, store.TryCommitCalls);
        }

        [Fact]
        public async Task Contribution_WhenE8ConversionOverflows_DoesNotWrite()
        {
            var references = CreateReferenceData();
            references.Currency = new CurrencyReference(
                CurrencyCode.TRY,
                MinorUnitDigits: 0);
            var store = new StubLedgerSubmissionStore();
            var useCase = new RecordContributionUseCase(
                references,
                store,
                new FixedTimeProvider(RecordedAtUtc));

            await Assert.ThrowsAsync<OverflowException>(
                () => useCase.ExecuteAsync(
                    ContributionIdempotencyKey,
                    new RecordContributionCommand(
                        HouseholdId,
                        PortfolioId,
                        AccountId,
                        CashAssetId,
                        Money.FromMinorUnits(long.MaxValue, CurrencyCode.TRY),
                        CashFlowCategory.Other,
                        ExecutionDate)));

            Assert.Null(store.Transaction);
            Assert.Equal(0, store.TryCommitCalls);
        }

        [Fact]
        public async Task Contribution_EquivalentReplay_ReturnsRecordedResultWithoutPosting()
        {
            var references =
                CreateReferenceData();

            var command =
                CreateContributionCommand();

            var normalized =
                RecordContributionCommandCanonicalizer
                    .Normalize(command);

            var fingerprint =
                RecordContributionCommandFingerprint
                    .ComputeCurrent(normalized);

            var originalTransactionId =
                Guid.Parse(
                    "60000000-0000-0000-0000-000000000001");

            var store =
                new StubLedgerSubmissionStore
                {
                    ExistingReceipt =
                        new LedgerSubmissionReceipt(
                            new LedgerSubmissionScope(
                                HouseholdId,
                                LedgerOperationCodes.RecordContribution,
                                ContributionIdempotencyKey),
                            fingerprint,
                            originalTransactionId,
                            AssetLotId: null,
                            CreatedAtUtc: RecordedAtUtc)
                };

            var useCase =
                new RecordContributionUseCase(
                    references,
                    store,
                    new FixedTimeProvider(RecordedAtUtc));

            var result =
                await useCase.ExecuteAsync(
                    ContributionIdempotencyKey,
                    command);

            Assert.Equal(
                originalTransactionId,
                result.TransactionId);

            Assert.Equal(1, store.FindReceiptCalls);
            Assert.Equal(0, store.TryCommitCalls);

            Assert.Equal(0, references.FindLocationCalls);
            Assert.Equal(0, references.FindAssetCalls);
            Assert.Equal(0, references.FindCurrencyCalls);
            Assert.Equal(
                0,
                references.FindHouseholdMemberCalls);
        }

        [Fact]
        public async Task Contribution_ReusedKeyWithDifferentCommand_ThrowsConflict()
        {
            var references =
                CreateReferenceData();

            var original =
                CreateContributionCommand();

            var changed =
                original with
                {
                    Amount =
                        Money.FromMinorUnits(
                            12_346,
                            CurrencyCode.TRY)
                };

            var receipt =
                new LedgerSubmissionReceipt(
                    new LedgerSubmissionScope(
                        HouseholdId,
                        LedgerOperationCodes.RecordContribution,
                        ContributionIdempotencyKey),
                    RecordContributionCommandFingerprint
                        .ComputeCurrent(original),
                    Guid.Parse(
                        "60000000-0000-0000-0000-000000000001"),
                    AssetLotId: null,
                    CreatedAtUtc: RecordedAtUtc);

            var store =
                new StubLedgerSubmissionStore
                {
                    ExistingReceipt = receipt
                };

            var useCase =
                new RecordContributionUseCase(
                    references,
                    store,
                    new FixedTimeProvider(RecordedAtUtc));

            await Assert.ThrowsAsync<
                IdempotencyConflictException>(
                () => useCase.ExecuteAsync(
                    ContributionIdempotencyKey,
                    changed));

            Assert.Equal(0, store.TryCommitCalls);

            Assert.Equal(0, references.FindLocationCalls);
            Assert.Equal(0, references.FindAssetCalls);
            Assert.Equal(0, references.FindCurrencyCalls);
        }

        [Fact]
        public async Task Contribution_EquivalentConcurrentWinner_ReturnsWinnerTransaction()
        {
            var references =
                CreateReferenceData();

            var command =
                CreateContributionCommand();

            var fingerprint =
                RecordContributionCommandFingerprint
                    .ComputeCurrent(command);

            var winnerTransactionId =
                Guid.Parse(
                    "60000000-0000-0000-0000-000000000002");

            var winnerReceipt =
                new LedgerSubmissionReceipt(
                    new LedgerSubmissionScope(
                        HouseholdId,
                        LedgerOperationCodes.RecordContribution,
                        ContributionIdempotencyKey),
                    fingerprint,
                    winnerTransactionId,
                    AssetLotId: null,
                    CreatedAtUtc: RecordedAtUtc);

            var store =
                new StubLedgerSubmissionStore
                {
                    ExistingReceipt = null,

                    CommitResult =
                        new LedgerSubmissionCommitResult(
                            WasCommitted: false,
                            Receipt: winnerReceipt)
                };

            var useCase =
                new RecordContributionUseCase(
                    references,
                    store,
                    new FixedTimeProvider(RecordedAtUtc));

            var result =
                await useCase.ExecuteAsync(
                    ContributionIdempotencyKey,
                    command);

            Assert.Equal(
                winnerTransactionId,
                result.TransactionId);

            Assert.Equal(1, store.TryCommitCalls);
        }

        [Fact]
        public async Task Contribution_ConflictingConcurrentWinner_ThrowsConflict()
        {
            var references =
                CreateReferenceData();

            var command =
                CreateContributionCommand();

            var differentCommand =
                command with
                {
                    Amount =
                        Money.FromMinorUnits(
                            99_999,
                            CurrencyCode.TRY)
                };

            var winnerReceipt =
                new LedgerSubmissionReceipt(
                    new LedgerSubmissionScope(
                        HouseholdId,
                        LedgerOperationCodes.RecordContribution,
                        ContributionIdempotencyKey),
                    RecordContributionCommandFingerprint
                        .ComputeCurrent(differentCommand),
                    Guid.NewGuid(),
                    AssetLotId: null,
                    CreatedAtUtc: RecordedAtUtc);

            var store =
                new StubLedgerSubmissionStore
                {
                    CommitResult =
                        new LedgerSubmissionCommitResult(
                            WasCommitted: false,
                            Receipt: winnerReceipt)
                };

            var useCase =
                new RecordContributionUseCase(
                    references,
                    store,
                    new FixedTimeProvider(RecordedAtUtc));

            await Assert.ThrowsAsync<
                IdempotencyConflictException>(
                () => useCase.ExecuteAsync(
                    ContributionIdempotencyKey,
                    command));

            Assert.Equal(1, store.TryCommitCalls);
        }

        [Fact]
        public async Task Contribution_ReplayWithUnsupportedStoredFingerprintVersion_Throws()
        {
            var references =
                CreateReferenceData();

            var command =
                CreateContributionCommand();

            var store =
                new StubLedgerSubmissionStore
                {
                    ExistingReceipt =
                        new LedgerSubmissionReceipt(
                            new LedgerSubmissionScope(
                                HouseholdId,
                                LedgerOperationCodes.RecordContribution,
                                ContributionIdempotencyKey),
                            new CommandFingerprint(
                                "SHA256",
                                999,
                                "irrelevant"),
                            Guid.NewGuid(),
                            AssetLotId: null,
                            CreatedAtUtc: RecordedAtUtc)
                };

            var useCase =
                new RecordContributionUseCase(
                    references,
                    store,
                    new FixedTimeProvider(RecordedAtUtc));

            await Assert.ThrowsAsync<
                NotSupportedException>(
                () => useCase.ExecuteAsync(
                    ContributionIdempotencyKey,
                    command));

            Assert.Equal(0, store.TryCommitCalls);
        }

        [Fact]
        public async Task FundPurchase_EquivalentReplay_ReturnsRecordedTransactionAndLot()
        {
            var references =
                CreateFundTradeReferences();

            var posting =
                new FundTradePostingStoreFake();

            var command =
                CreateFundPurchaseCommand();

            var fingerprint =
                RecordFundPurchaseCommandFingerprint
                    .ComputeCurrent(command);

            var transactionId =
                Guid.Parse(
                    "60000000-0000-0000-0000-000000000010");

            var lotId =
                Guid.Parse(
                    "70000000-0000-0000-0000-000000000010");

            var store =
                new StubLedgerSubmissionStore
                {
                    ExistingReceipt =
                        new LedgerSubmissionReceipt(
                            new LedgerSubmissionScope(
                                HouseholdId,
                                LedgerOperationCodes
                                    .RecordFundPurchase,
                                FundPurchaseIdempotencyKey),

                            fingerprint,

                            transactionId,
                            lotId,
                            RecordedAtUtc)
                };

            var useCase =
                new RecordFundPurchaseUseCase(
                    references,
                    store,
                    posting,
                    new FixedTimeProvider(
                        RecordedAtUtc));

            var result =
                await useCase.ExecuteAsync(
                    FundPurchaseIdempotencyKey,
                    command);

            Assert.Equal(
                transactionId,
                result.TransactionId);

            Assert.Equal(
                lotId,
                result.AssetLotId);

            Assert.Equal(
                1,
                store.FindReceiptCalls);

            Assert.Equal(
                0,
                posting.CommitCalls);

            // Receipt lookup precedes every current-state read, so an
            // equivalent retry never touches references at all.
            Assert.Equal(
                0,
                references.ReadCalls);
        }

        [Fact]
        public async Task FundPurchase_ReusedKeyWithDifferentCommand_ThrowsConflict()
        {
            var references =
                CreateFundTradeReferences();

            var posting =
                new FundTradePostingStoreFake();

            var original =
                CreateFundPurchaseCommand();

            var changed =
                original with
                {
                    CashConsideration =
                        Money.FromMinorUnits(
                            original
                                .CashConsideration
                                .MinorUnits + 1,
                            CurrencyCode.TRY)
                };

            var store =
                new StubLedgerSubmissionStore
                {
                    ExistingReceipt =
                        new LedgerSubmissionReceipt(
                            new LedgerSubmissionScope(
                                HouseholdId,
                                LedgerOperationCodes
                                    .RecordFundPurchase,
                                FundPurchaseIdempotencyKey),

                            RecordFundPurchaseCommandFingerprint
                                .ComputeCurrent(original),

                            Guid.NewGuid(),
                            Guid.NewGuid(),
                            RecordedAtUtc)
                };

            var useCase =
                new RecordFundPurchaseUseCase(
                    references,
                    store,
                    posting,
                    new FixedTimeProvider(
                        RecordedAtUtc));

            await Assert.ThrowsAsync<
                IdempotencyConflictException>(
                () => useCase.ExecuteAsync(
                    FundPurchaseIdempotencyKey,
                    changed));

            Assert.Equal(
                0,
                posting.CommitCalls);
        }

        [Fact]
        public async Task FundPurchase_EquivalentConcurrentWinner_ReturnsWinnerTransactionAndLot()
        {
            var references =
                CreateFundTradeReferences();

            var command =
                CreateFundPurchaseCommand();

            var winnerTransactionId =
                Guid.NewGuid();

            var winnerLotId =
                Guid.NewGuid();

            var winnerReceipt =
                new LedgerSubmissionReceipt(
                    new LedgerSubmissionScope(
                        HouseholdId,
                        LedgerOperationCodes
                            .RecordFundPurchase,
                        FundPurchaseIdempotencyKey),

                    RecordFundPurchaseCommandFingerprint
                        .ComputeCurrent(command),

                    winnerTransactionId,
                    winnerLotId,
                    RecordedAtUtc);

            var store = new StubLedgerSubmissionStore();

            var posting =
                new FundTradePostingStoreFake
                {
                    NextStatus =
                        FundSaleCommitStatus.AlreadyRecorded,
                    WinningReceipt = winnerReceipt
                };

            var useCase =
                new RecordFundPurchaseUseCase(
                    references,
                    store,
                    posting,
                    new FixedTimeProvider(
                        RecordedAtUtc));

            var result =
                await useCase.ExecuteAsync(
                    FundPurchaseIdempotencyKey,
                    command);

            Assert.Equal(
                winnerTransactionId,
                result.TransactionId);

            Assert.Equal(
                winnerLotId,
                result.AssetLotId);

            Assert.Equal(
                1,
                posting.CommitCalls);
        }

        private static RecordFundPurchaseCommand CreateFundPurchaseCommand()
        {
            return new RecordFundPurchaseCommand(
                HouseholdId,
                PortfolioId,
                AccountId,
                FundAssetId,
                CashAssetId,

                Quantity.FromDecimal(
                    6_412.34918m),

                UnitPrice.FromDecimal(
                    4.678473m,
                    CurrencyCode.TRY),

                Money.FromMinorUnits(
                    3_000_000,
                    CurrencyCode.TRY),

                ExecutionDate,

                ExternalReference:
                    "PURCHASE-TEST",

                Note:
                    "Synthetic fund purchase");
        }

        /// <summary>
        /// Builds the richer reference set a fund trade validates against.
        /// </summary>
        /// <remarks>
        /// Contribution still uses the narrower legacy reference port, so both
        /// factories coexist rather than one replacing the other.
        /// </remarks>
        private static FundTradeReferenceStoreFake CreateFundTradeReferences()
            => FundTradeReferenceStoreFake.CreateFor(
                HouseholdId,
                PortfolioId,
                fundAccountId: AccountId,
                cashAccountId: AccountId,
                FundAssetId,
                CashAssetId);

        private static StubLedgerReferenceData CreateReferenceData()
        {
            var references = new StubLedgerReferenceData
            {
                Location = new LedgerLocationReference(
                    PortfolioId,
                    HouseholdId,
                    PortfolioStatus.Active,
                    AccountId,
                    HouseholdId,
                    AccountIsActive: true),
                Currency = new CurrencyReference(
                    CurrencyCode.TRY,
                    MinorUnitDigits: 2)
            };

            references.Assets[CashAssetId] = Asset.Create(
                CashAssetId,
                "TRY_CASH",
                "Synthetic Cash",
                AssetType.Cash,
                AssetUnit.CurrencyUnit,
                CurrencyCode.TRY,
                LotTrackingMode.None);

            references.Assets[FundAssetId] = Asset.Create(
                FundAssetId,
                "FUND_TEST",
                "Synthetic Fund",
                AssetType.Fund,
                AssetUnit.FundUnit,
                CurrencyCode.TRY,
                LotTrackingMode.Required);

            return references;
        }

        private static RecordContributionCommand CreateContributionCommand()
        {
            return new RecordContributionCommand(
                HouseholdId,
                PortfolioId,
                AccountId,
                CashAssetId,
                Money.FromMinorUnits(
                    12_345,
                    CurrencyCode.TRY),
                CashFlowCategory.Other,
                ExecutionDate);
        }

        private sealed class StubLedgerSubmissionStore : ILedgerSubmissionStore
        {
            internal LedgerSubmissionReceipt? ExistingReceipt
            {
                get;
                set;
            }

            internal LedgerSubmissionCommitResult? CommitResult
            {
                get;
                set;
            }

            internal LedgerSubmissionScope? LastLookupScope
            {
                get;
                private set;
            }

            internal LedgerSubmissionReceipt? AttemptedReceipt
            {
                get;
                private set;
            }

            internal LedgerTransaction? Transaction
            {
                get;
                private set;
            }

            internal IReadOnlyCollection<AssetLot> NewLots
            {
                get;
                private set;
            } = Array.Empty<AssetLot>();

            internal int FindReceiptCalls
            {
                get;
                private set;
            }

            internal int TryCommitCalls
            {
                get;
                private set;
            }

            public Task<LedgerSubmissionReceipt?>
                FindReceiptAsync(
                    LedgerSubmissionScope scope,
                    CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                FindReceiptCalls++;
                LastLookupScope = scope;

                return Task.FromResult(
                    ExistingReceipt);
            }

            public Task<LedgerSubmissionCommitResult>
                TryCommitAsync(
                    LedgerSubmissionReceipt receipt,
                    LedgerTransaction transaction,
                    IReadOnlyCollection<AssetLot> newLots,
                    CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                TryCommitCalls++;
                AttemptedReceipt = receipt;
                Transaction = transaction;
                NewLots = newLots;

                return Task.FromResult(
                    CommitResult
                    ?? new LedgerSubmissionCommitResult(
                        WasCommitted: true,
                        Receipt: receipt));
            }
        }

        private sealed class StubLedgerReferenceData : ILedgerReferenceData
        {
            internal LedgerLocationReference? Location { get; set; }

            internal CurrencyReference? Currency { get; set; }

            internal HouseholdMemberReference? HouseholdMember { get; set; }

            internal Dictionary<Guid, Asset> Assets { get; } = [];

            internal int FindLocationCalls { get; private set; }

            internal int FindAssetCalls { get; private set; }

            internal int FindCurrencyCalls { get; private set; }

            internal int FindHouseholdMemberCalls { get; private set; }

            public Task<LedgerLocationReference?> FindLocationAsync(
                Guid portfolioId,
                Guid accountId,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                FindLocationCalls++;

                return Task.FromResult(Location);
            }

            public Task<Asset?> FindAssetAsync(
                Guid assetId,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                FindAssetCalls++;

                Assets.TryGetValue(assetId, out var asset);

                return Task.FromResult(asset);
            }

            public Task<CurrencyReference?> FindCurrencyAsync(
                CurrencyCode currency,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                FindCurrencyCalls++;

                return Task.FromResult(Currency);
            }

            public Task<HouseholdMemberReference?> FindHouseholdMemberAsync(
                Guid householdMemberId,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                FindHouseholdMemberCalls++;

                return Task.FromResult(HouseholdMember);
            }
        }

        private sealed class CapturingPostingStore : ILedgerPostingStore
        {
            internal LedgerTransaction? Transaction { get; private set; }

            internal IReadOnlyCollection<AssetLot> NewLots { get; private set; }
                = Array.Empty<AssetLot>();

            public Task SavePostedTransactionAsync(
                LedgerTransaction transaction,
                IReadOnlyCollection<AssetLot> newLots,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Transaction = transaction;
                NewLots = newLots;
                return Task.CompletedTask;
            }
        }

        private sealed class FixedTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _utcNow;
            private readonly TimeZoneInfo _localTimeZone;

            internal FixedTimeProvider(
                DateTimeOffset utcNow,
                TimeZoneInfo? localTimeZone = null)
            {
                _utcNow = utcNow;
                _localTimeZone = localTimeZone ?? TimeZoneInfo.Utc;
            }

            internal int UtcNowReads { get; private set; }

            public override TimeZoneInfo LocalTimeZone => _localTimeZone;

            public override DateTimeOffset GetUtcNow()
            {
                UtcNowReads++;

                return _utcNow;
            }
        }
    }
}