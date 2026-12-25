using WealthLedger.Application.Common;
using WealthLedger.Application.Inventory;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Valuation;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.Ledger;
using WealthLedger.Domain.Lots;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.Portfolios;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.Tests.Valuation;

/// <summary>
/// Dated valuation over synthetic Posted history: which facts count, how they
/// net per scope, and which requests are refused.
/// </summary>
public sealed class DeriveDatedValuationUseCaseTests
{
    private const long Unit = 100_000_000L;

    private static readonly Guid HouseholdId =
        Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid CorePortfolioId =
        Guid.Parse("40000000-0000-0000-0000-000000000001");
    private static readonly Guid SidePortfolioId =
        Guid.Parse("40000000-0000-0000-0000-000000000002");
    private static readonly Guid CashId =
        Guid.Parse("60000000-0000-0000-0000-000000000001");
    private static readonly Guid FundId =
        Guid.Parse("60000000-0000-0000-0000-000000000002");
    private static readonly Guid GoldId =
        Guid.Parse("60000000-0000-0000-0000-000000000003");
    private static readonly DateOnly Start = new(2026, 9, 1);
    private static readonly DateOnly AsOf = new(2026, 9, 10);
    private static readonly DateTimeOffset Now =
        new(2026, 9, 30, 22, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Holdings_IncludeOnlyEffectsThroughTheDate()
    {
        var history = new History()
            .Enter(CorePortfolioId, Fund, Start, 10 * Unit)
            .Enter(CorePortfolioId, Fund, AsOf, 5 * Unit)
            .Enter(CorePortfolioId, Fund, AsOf.AddDays(1), 100 * Unit)
            .Observe(Nav(AsOf, 2 * Unit));

        Assert.Equal(1_000, (await history.ValueAsync(AsOf.AddDays(-1), Nav(AsOf.AddDays(-1), Unit))).TotalMinorUnits);
        Assert.Equal(3_000, (await history.ValueAsync(AsOf)).TotalMinorUnits);
        Assert.Equal(23_000, (await history.ValueAsync(AsOf.AddDays(1))).TotalMinorUnits);
    }

    [Fact]
    public async Task DatedReversal_RemovesItsOriginalFromTheSameDate()
    {
        // A reversal keeps the original execution date.
        var history = new History()
            .Enter(CorePortfolioId, Cash, Start, 10 * Unit)
            .Enter(CorePortfolioId, Cash, AsOf, 7 * Unit)
            .Enter(CorePortfolioId, Cash, AsOf, -7 * Unit);

        Assert.Equal(1_000, (await history.ValueAsync(AsOf)).TotalMinorUnits);
    }

    [Fact]
    public async Task Scope_IsTheHouseholdOrOnePortfolio()
    {
        var history = new History()
            .Enter(CorePortfolioId, Cash, Start, 10 * Unit)
            .Enter(SidePortfolioId, Cash, Start, 3 * Unit)
            .Enter(SidePortfolioId, Fund, Start, 2 * Unit)
            .Enter(CorePortfolioId, Fund, Start, -2 * Unit);

        var household = await history.ValueAsync(AsOf);
        var side = await history.ValueAsync(AsOf, portfolioId: SidePortfolioId);

        // One signed line per asset; the fund nets to nothing and needs no quote.
        Assert.Equal(1_300, household.TotalMinorUnits);
        Assert.Equal(CashId, Assert.Single(household.Lines).AssetId);
        Assert.Null(household.PortfolioId);

        Assert.Equal(["CASH", "FUND"], side.Lines.Select(line => line.AssetCode));
        Assert.Equal(300, side.KnownSubtotalMinorUnits);
        Assert.Equal(ValuationCompleteness.Partial, side.Completeness);
        Assert.Equal(SidePortfolioId, side.PortfolioId);
    }

    [Fact]
    public async Task EmptyScope_IsACompleteZero()
    {
        var result = await new History().ValueAsync(AsOf);

        Assert.Empty(result.Lines);
        Assert.Equal(ValuationCompleteness.Complete, result.Completeness);
        Assert.Equal(0, result.TotalMinorUnits);
        Assert.Null(result.KnownSubtotalMinorUnits);
    }

    [Fact]
    public async Task InactiveAndClosedMasters_StillCount()
    {
        var closed = Fund with
        {
            AssetIsActive = false,
            AccountIsActive = false,
            PortfolioStatus = PortfolioStatus.Closed
        };

        var line = Assert.Single(
            (await new History()
                .Enter(CorePortfolioId, closed, Start, Unit)
                .Observe(Nav(AsOf, Unit))
                .ValueAsync(AsOf)).Lines);

        Assert.Equal(100, line.AmountMinorUnits);
        Assert.False(line.AssetIsActive);
    }

    [Fact]
    public async Task Gold_UsesEachLotsFinenessWithinThePortfolio()
    {
        var history = new History()
            .Allocate(CorePortfolioId, lot: 1, 916_000, Start, 10 * Unit)
            .Allocate(CorePortfolioId, lot: 2, 995_000, Start, 5 * Unit)
            .Allocate(CorePortfolioId, lot: 2, 995_000, AsOf, -2 * Unit)
            .Allocate(SidePortfolioId, lot: 2, 995_000, AsOf, 2 * Unit)
            .Observe(GoldQuote(AsOf, 1_000 * Unit));

        var household = Assert.Single((await history.ValueAsync(AsOf)).Lines);
        var side = Assert.Single(
            (await history.ValueAsync(AsOf, portfolioId: SidePortfolioId)).Lines);

        Assert.Equal(15 * Unit, household.QuantityRawE8);
        Assert.Equal(14.135m, household.FineWeightGrams);
        Assert.Equal(1_413_500, household.AmountMinorUnits);

        // The matching lot also has custody in the other portfolio.
        Assert.Equal(2 * Unit, side.QuantityRawE8);
        Assert.Equal(1.99m, side.FineWeightGrams);
        Assert.Equal(199_000, side.AmountMinorUnits);
    }

    [Fact]
    public async Task Gold_CountsALotThatIsAtGlobalZero()
    {
        // The disposal is dated before the transfer that supplied it.
        var history = new History()
            .Allocate(CorePortfolioId, lot: 1, 1_000_000, Start, 10 * Unit)
            .Allocate(SidePortfolioId, lot: 1, 1_000_000, Start, -10 * Unit)
            .Observe(GoldQuote(AsOf, 100 * Unit));

        var core = await history.ValueAsync(AsOf, portfolioId: CorePortfolioId);
        var side = await history.ValueAsync(AsOf, portfolioId: SidePortfolioId);

        Assert.Equal(100_000, core.TotalMinorUnits);
        Assert.Equal(-100_000, side.TotalMinorUnits);
        Assert.Equal(
            [ValuationWarningCodes.NegativeQuantity],
            Assert.Single(side.Lines).WarningCodes);
        Assert.Empty((await history.ValueAsync(AsOf)).Lines);
    }

    [Fact]
    public async Task Gold_WithZeroGrossAndFineExposure_KeepsItsLine()
    {
        var history = new History()
            .Allocate(CorePortfolioId, lot: 1, 995_000, Start, 10 * Unit)
            .Allocate(CorePortfolioId, lot: 2, 916_000, Start, -10 * Unit)
            .Observe(GoldQuote(AsOf, 100 * Unit));

        var line = Assert.Single((await history.ValueAsync(AsOf)).Lines);

        Assert.Equal(0, line.QuantityRawE8);
        Assert.Equal(0.79m, line.FineWeightGrams);
        Assert.Equal(7_900, line.AmountMinorUnits);
    }

    [Fact]
    public async Task Gold_ThatItsLotsDoNotExplain_FailsClosed()
    {
        var history = new History()
            .Enter(CorePortfolioId, Cash, Start, Unit)
            .Allocate(CorePortfolioId, lot: 1, 995_000, Start, 10 * Unit)
            .Enter(CorePortfolioId, Gold, Start, 1);

        await AssertRefusedAsync(
            ValuationErrorCodes.InputInconsistent,
            ValuationErrorCategory.Unavailable,
            () => history.ValueAsync(AsOf));
    }

    [Fact]
    public async Task Gold_MisplacedBetweenAccountsThatNetOut_FailsClosed()
    {
        // The asset total agrees, but each custody scope is off by one gram.
        var history = new History()
            .Allocate(CorePortfolioId, lot: 1, 995_000, Start, 10 * Unit)
            .Enter(CorePortfolioId, Gold, Start, Unit)
            .Enter(SidePortfolioId, Gold, Start, -Unit);

        await AssertRefusedAsync(
            ValuationErrorCodes.InputInconsistent,
            ValuationErrorCategory.Unavailable,
            () => history.ValueAsync(AsOf));
    }

    [Theory]
    [InlineData(CostBasisStatus.Known)]
    [InlineData(CostBasisStatus.Unknown)]
    public async Task AcquisitionCost_NeverChangesTheMark(CostBasisStatus status)
    {
        var history = new History { CostStatus = status }
            .Allocate(CorePortfolioId, lot: 1, 995_000, Start, 10 * Unit);

        var unpriced = await history.ValueAsync(AsOf);
        var priced = await history.ValueAsync(AsOf, GoldQuote(AsOf, 100 * Unit));

        Assert.Equal(ValuationCompleteness.Unavailable, unpriced.Completeness);
        Assert.Equal(
            [ValuationIssueCodes.PriceMissing],
            Assert.Single(unpriced.Lines).IssueCodes);
        Assert.Equal(99_500, priced.TotalMinorUnits);
    }

    [Fact]
    public async Task OnlyNeededSeries_AreRequested()
    {
        var history = new History()
            .Enter(CorePortfolioId, Cash, Start, Unit)
            .Enter(CorePortfolioId, Fund with { AssetBaseCurrencyCode = "USD" }, Start, Unit)
            .Enter(CorePortfolioId, Dollar, Start, Unit);

        _ = await history.ValueAsync(AsOf);

        // The two dollar holdings share one rate.
        Assert.Equal(
            [
                MarketSeries.Create(MarketSeriesKind.FundNav, FundId),
                MarketSeries.Create(
                    MarketSeriesKind.FxRate,
                    foreignCurrency: CurrencyCode.USD)
            ],
            history.RequestedSeries.OrderBy(series => series.Kind));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(501)]
    public async Task MoreThanFiveHundredLines_AreRefusedWithoutATotal(int assetCount)
    {
        var history = new History();

        for (var index = 0; index < assetCount; index++)
        {
            history.Enter(
                CorePortfolioId,
                Cash with
                {
                    AssetId = Guid.Parse($"60000000-0000-0000-0001-{index:D12}"),
                    AssetCode = $"CASH{index:D3}"
                },
                Start,
                Unit);
        }

        // An asset that nets to zero is not a line and does not count.
        history
            .Enter(CorePortfolioId, Fund, Start, Unit)
            .Enter(CorePortfolioId, Fund, Start, -Unit);

        if (assetCount == ValuationPolicy.MaximumLineCount)
        {
            var result = await history.ValueAsync(AsOf);

            Assert.Equal(500, result.Lines.Count);
            Assert.Equal(50_000, result.TotalMinorUnits);
            return;
        }

        await AssertRefusedAsync(
            ValuationErrorCodes.ScopeTooLarge,
            ValuationErrorCategory.Validation,
            () => history.ValueAsync(AsOf));
        Assert.Empty(history.RequestedSeries);
    }

    [Fact]
    public async Task Lines_AreOrderedByAssetCodeAndRepeatable()
    {
        var history = new History()
            .Enter(CorePortfolioId, Fund, Start, Unit)
            .Enter(CorePortfolioId, Dollar, Start, Unit)
            .Enter(CorePortfolioId, Cash, Start, Unit);

        var first = await history.ValueAsync(AsOf);
        var second = await history.ValueAsync(AsOf);

        Assert.Equal(["CASH", "DOLLAR", "FUND"], first.Lines.Select(line => line.AssetCode));
        Assert.Equal(
            first.Lines.Select(line => (line.AssetId, line.AmountMinorUnits)),
            second.Lines.Select(line => (line.AssetId, line.AmountMinorUnits)));
    }

    // 22:30 UTC on 30 September is already 1 October three hours further east.
    [Theory]
    [InlineData(0, 30, 9)]
    [InlineData(3, 1, 10)]
    public async Task Date_MayBeTheHostOperatingDateButNotLater(
        int hostOffsetHours,
        int day,
        int month)
    {
        var today = new DateOnly(2026, month, day);
        var history = new History { HostOffset = TimeSpan.FromHours(hostOffsetHours) };

        Assert.Equal(today, (await history.ValueAsync(today)).AsOf);
        Assert.Equal(Now, (await history.ValueAsync(today)).DerivedAtUtc);
        await AssertRefusedAsync(
            ValuationErrorCodes.DateInFuture,
            ValuationErrorCategory.Validation,
            () => history.ValueAsync(today.AddDays(1)));
    }

    [Fact]
    public async Task UnknownScopes_ShareOneError()
    {
        var history = new History().Enter(CorePortfolioId, Cash, Start, Unit);
        var messages = new List<string>();

        foreach (var (householdId, portfolioId) in new (Guid, Guid?)[]
                 {
                     (Guid.NewGuid(), null),
                     (Guid.Empty, null),
                     (HouseholdId, Guid.NewGuid()),
                     (HouseholdId, Guid.Empty)
                 })
        {
            var exception = await AssertRefusedAsync(
                ValuationErrorCodes.ScopeNotFound,
                ValuationErrorCategory.NotFound,
                () => history.ValueAsync(
                    AsOf,
                    portfolioId: portfolioId,
                    householdId: householdId));

            messages.Add(exception.Message);
        }

        Assert.Single(messages.Distinct());
    }

    [Fact]
    public async Task QuantityOverflow_IsASanitizedUnavailableError()
    {
        var acrossAccounts = new History()
            .Enter(CorePortfolioId, Cash, Start, long.MaxValue)
            .Enter(SidePortfolioId, Cash, Start, 1);
        var withinOneAccount = new History()
            .Enter(CorePortfolioId, Cash, Start, long.MaxValue)
            .Enter(CorePortfolioId, Cash, Start, 1);

        foreach (var history in new[] { acrossAccounts, withinOneAccount })
        {
            var exception = await AssertRefusedAsync(
                ValuationErrorCodes.ArithmeticOverflow,
                ValuationErrorCategory.Unavailable,
                () => history.ValueAsync(AsOf));

            Assert.DoesNotContain(exception.Message, character => char.IsDigit(character));
        }
    }

    [Fact]
    public async Task UnreadableStoredInputs_AreASanitizedUnavailableError()
    {
        var history = new History()
            .Enter(CorePortfolioId, Fund, Start, Unit);

        history.ObservationFailure =
            new MarketObservationPersistenceException("Unsupported stored shape.");

        await AssertRefusedAsync(
            ValuationErrorCodes.InputInconsistent,
            ValuationErrorCategory.Unavailable,
            () => history.ValueAsync(AsOf));

        // Gold whose lot lost its fineness is refused by the M010 derivation.
        await AssertRefusedAsync(
            ValuationErrorCodes.InputInconsistent,
            ValuationErrorCategory.Unavailable,
            () => new History()
                .Allocate(CorePortfolioId, lot: 1, finenessPpm: null, Start, Unit)
                .ValueAsync(AsOf));
    }

    [Fact]
    public async Task EveryRead_HappensInsideOneSnapshot()
    {
        var history = new History()
            .Allocate(CorePortfolioId, lot: 1, 995_000, Start, Unit)
            .Observe(GoldQuote(AsOf, Unit));

        _ = await history.ValueAsync(AsOf);

        Assert.Equal(1, history.SnapshotCount);
        Assert.Equal(0, history.ReadsOutsideSnapshot);
    }

    private static async Task<ValuationException> AssertRefusedAsync(
        string errorCode,
        ValuationErrorCategory category,
        Func<Task<DatedValuation>> value)
    {
        var exception = await Assert.ThrowsAsync<ValuationException>(value);

        Assert.Equal(errorCode, exception.ErrorCode);
        Assert.Equal(category, exception.Category);

        return exception;
    }

    private static InventoryScopeContext Cash
        => Master(CashId, "CASH", AssetType.Cash, AssetUnit.CurrencyUnit);

    private static InventoryScopeContext Dollar
        => Master(
            Guid.Parse("60000000-0000-0000-0000-000000000004"),
            "DOLLAR",
            AssetType.Currency,
            AssetUnit.CurrencyUnit) with
        {
            AssetBaseCurrencyCode = "USD"
        };

    private static InventoryScopeContext Fund
        => Master(FundId, "FUND", AssetType.Fund, AssetUnit.FundUnit);

    private static InventoryScopeContext Gold
        => Master(GoldId, "GOLD", AssetType.PhysicalGold, AssetUnit.GrossGram);

    private static InventoryScopeContext Master(
        Guid assetId,
        string assetCode,
        AssetType type,
        AssetUnit unit)
        => new(
            Guid.Empty,
            "PORTFOLIO",
            "Synthetic portfolio",
            PortfolioStatus.Active,
            Guid.Empty,
            "ACCOUNT",
            "Synthetic account",
            AccountType.Other,
            AccountIsActive: true,
            InstitutionId: null,
            InstitutionCode: null,
            InstitutionName: null,
            InstitutionType: null,
            InstitutionIsActive: null,
            assetId,
            assetCode,
            assetCode,
            type,
            unit,
            "TRY",
            LotTrackingMode.None,
            AssetIsActive: true);

    private static MarketObservation Nav(DateOnly date, long priceRawE8)
    {
        var series = MarketSeries.Create(MarketSeriesKind.FundNav, FundId);

        return Observation(
            series,
            date,
            MarketQuote.Create(series.QuoteUnit, CurrencyCode.TRY, priceRawE8));
    }

    private static MarketObservation GoldQuote(DateOnly date, long bidRawE8)
    {
        var series = MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk);

        return Observation(
            series,
            date,
            MarketQuote.Create(
                series.QuoteUnit,
                CurrencyCode.TRY,
                bidRawE8: bidRawE8,
                askRawE8: bidRawE8 + 1));
    }

    private static MarketObservation Observation(
        MarketSeries series,
        DateOnly date,
        MarketQuote quote)
        => MarketObservation.Record(
            Guid.NewGuid(),
            HouseholdId,
            series,
            date,
            quote,
            MarketQuoteSource.Create("SYNTHETIC", "Synthetic source", null, null),
            Now);

    /// <summary>
    /// Synthetic Posted history behind the ports one valuation reads.
    /// </summary>
    private sealed class History
        : IInventoryReadStore, IValuationReadStore, IReadSnapshot
    {
        private readonly List<InventoryEntryFact> _entries = [];
        private readonly List<InventoryLotAllocationFact> _allocations = [];
        private readonly Dictionary<Guid, InventoryLotDescriptor> _lots = [];
        private readonly List<MarketObservation> _observations = [];
        private bool _inSnapshot;
        private int _ordinal;

        internal CostBasisStatus CostStatus { get; init; } = CostBasisStatus.Unknown;

        internal TimeSpan HostOffset { get; init; }

        internal Exception? ObservationFailure { get; set; }

        internal IReadOnlyCollection<MarketSeries> RequestedSeries { get; private set; } = [];

        internal int SnapshotCount { get; private set; }

        internal int ReadsOutsideSnapshot { get; private set; }

        internal History Enter(
            Guid portfolioId,
            InventoryScopeContext master,
            DateOnly executionDate,
            long deltaRawE8)
        {
            _entries.Add(
                new InventoryEntryFact(
                    NextId(),
                    NextId(),
                    executionDate,
                    Now,
                    EntrySequence: 1,
                    Place(master, portfolioId),
                    deltaRawE8));

            return this;
        }

        internal History Allocate(
            Guid portfolioId,
            int lot,
            int? finenessPpm,
            DateOnly executionDate,
            long deltaRawE8)
        {
            _ = Enter(portfolioId, Gold, executionDate, deltaRawE8);
            var entry = _entries[^1];
            var lotId = Guid.Parse($"80000000-0000-0000-0000-{lot:D12}");
            var isKnown = CostStatus == CostBasisStatus.Known;

            _lots.TryAdd(
                lotId,
                new InventoryLotDescriptor(
                    lotId,
                    entry.TransactionId,
                    entry.EntryId,
                    GoldId,
                    "GOLD",
                    "GOLD",
                    AssetType.PhysicalGold,
                    AssetUnit.GrossGram,
                    "TRY",
                    LotTrackingMode.Required,
                    AssetIsActive: true,
                    executionDate,
                    CostStatus,
                    isKnown ? 123_456 : null,
                    isKnown ? "TRY" : null,
                    OriginalQuantityRawE8: 100 * Unit,
                    finenessPpm,
                    OriginalPieceCount: 1,
                    Hallmark: null,
                    CertificateReference: null,
                    Note: null));
            _allocations.Add(
                new InventoryLotAllocationFact(
                    lotId,
                    NextId(),
                    entry.EntryId,
                    entry.TransactionId,
                    TransactionType.Transfer,
                    executionDate,
                    Now,
                    EntrySequence: 1,
                    entry.Scope,
                    deltaRawE8,
                    PieceDelta: 0));

            return this;
        }

        internal History Observe(MarketObservation observation)
        {
            _observations.Add(observation);
            return this;
        }

        internal Task<DatedValuation> ValueAsync(
            DateOnly asOf,
            MarketObservation? observation = null,
            Guid? portfolioId = null,
            Guid? householdId = null)
        {
            if (observation is not null)
            {
                _ = Observe(observation);
            }

            return new DeriveDatedValuationUseCase(
                    this,
                    this,
                    this,
                    new HostClock(HostOffset))
                .ExecuteAsync(
                    new DatedValuationQuery(
                        householdId ?? HouseholdId,
                        asOf,
                        portfolioId));
        }

        public async Task<T> ReadAsync<T>(
            Func<CancellationToken, Task<T>> read,
            CancellationToken cancellationToken = default)
        {
            SnapshotCount++;
            _inSnapshot = true;

            try
            {
                return await read(cancellationToken);
            }
            finally
            {
                _inSnapshot = false;
            }
        }

        public Task<ValuationScope?> FindScopeAsync(
            Guid householdId,
            Guid? portfolioId,
            CancellationToken cancellationToken = default)
            => Read(
                householdId == HouseholdId
                && (portfolioId is null
                    || portfolioId == CorePortfolioId
                    || portfolioId == SidePortfolioId)
                    ? new ValuationScope(CurrencyCode.TRY, 2)
                    : null);

        // Which revision is current is the store's rule and is tested against
        // SQLite. Here every observation is an unrevised one.
        public Task<IReadOnlyList<MarketObservation>> ListLatestEligibleAsync(
            Guid householdId,
            IReadOnlyCollection<MarketSeries> series,
            DateOnly asOf,
            CancellationToken cancellationToken = default)
        {
            RequestedSeries = series;

            return ObservationFailure is not null
                ? Task.FromException<IReadOnlyList<MarketObservation>>(ObservationFailure)
                : Read<IReadOnlyList<MarketObservation>>(
                    _observations
                        .Where(item => series.Contains(item.Series)
                                       && item.EffectiveDate <= asOf)
                        .GroupBy(item => item.Series)
                        .Select(group => group.MaxBy(item => item.EffectiveDate)!)
                        .ToArray());
        }

        public Task<bool> HouseholdExistsAsync(
            Guid householdId,
            CancellationToken cancellationToken = default)
            => Read(householdId == HouseholdId);

        public Task<bool> FilterScopeExistsAsync(
            Guid householdId,
            Guid? portfolioId,
            Guid? accountId,
            Guid? institutionId,
            Guid? assetId,
            CancellationToken cancellationToken = default)
            => Read(true);

        public Task<InventoryScopeContext?> FindExactPositionScopeAsync(
            Guid householdId,
            Guid portfolioId,
            Guid accountId,
            Guid assetId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<InventoryEntryFact>> ListPositionEntryFactsAsync(
            Guid householdId,
            Guid? portfolioId,
            Guid? accountId,
            Guid? institutionId,
            Guid? assetId,
            DateOnly? asOf,
            CancellationToken cancellationToken = default)
            => Read<IReadOnlyList<InventoryEntryFact>>(
                _entries
                    .Where(entry => entry.ExecutionDate <= asOf
                                    && (portfolioId is null
                                        || entry.Scope.PortfolioId == portfolioId))
                    .ToArray());

        public Task<InventoryLotFactSet> ListLotFactsAsync(
            Guid householdId,
            Guid? assetId,
            DateOnly? asOf,
            CancellationToken cancellationToken = default)
            => Read(
                new InventoryLotFactSet(
                    _lots.Values.ToArray(),
                    _allocations
                        .Where(allocation => allocation.ExecutionDate <= asOf)
                        .ToArray()));

        private Task<T> Read<T>(T value)
        {
            ReadsOutsideSnapshot += _inSnapshot ? 0 : 1;
            return Task.FromResult(value);
        }

        private Guid NextId()
            => Guid.Parse($"90000000-0000-0000-0000-{++_ordinal:D12}");

        // One account per portfolio keeps custody scopes distinct.
        private static InventoryScopeContext Place(
            InventoryScopeContext master,
            Guid portfolioId)
            => master with
            {
                PortfolioId = portfolioId,
                PortfolioCode = portfolioId == CorePortfolioId ? "CORE" : "SIDE",
                AccountId = portfolioId == CorePortfolioId
                    ? Guid.Parse("50000000-0000-0000-0000-000000000001")
                    : Guid.Parse("50000000-0000-0000-0000-000000000002")
            };
    }

    private sealed class HostClock(TimeSpan offset) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("Host", offset, "Host", "Host");

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
