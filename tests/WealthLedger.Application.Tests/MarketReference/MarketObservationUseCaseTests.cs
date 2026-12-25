using System.Text;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.Tests.MarketReference;

public sealed class MarketObservationUseCaseTests
{
    private static readonly Guid HouseholdId = Id("a1");
    private static readonly Guid OtherHouseholdId = Id("a2");
    private static readonly Guid FundId = Id("b1");
    private static readonly Guid UsdEquityId = Id("b2");
    private static readonly Guid GoldAssetId = Id("b3");
    private static readonly Guid FundWithoutCurrencyId = Id("b4");
    private static readonly Guid FundInSharesId = Id("b5");

    // 21:30 UTC is already the next day at +03:00.
    private static readonly DateTimeOffset Now =
        new(2026, 12, 1, 21, 30, 0, TimeSpan.Zero);

    private static readonly DateOnly OperatingToday = new(2026, 12, 2);

    private static readonly DateOnly EffectiveDate = new(2026, 11, 30);

    private static readonly MarketSeriesInput FundSeries =
        new(MarketSeriesKind.FundNav, FundId);

    private static readonly MarketSeriesInput UsdSeries =
        new(MarketSeriesKind.FxRate, ForeignCurrencyCode: "usd");

    private static readonly MarketSeriesInput GoldSeries =
        new(MarketSeriesKind.PhysicalGoldBidAsk);

    private readonly FakeStore _store = new();
    private readonly MutableTimeProvider _clock = new();

    public static TheoryData<MarketSeriesInput, MarketQuoteInput> SupportedShapes
        => new()
        {
            { FundSeries, FundQuote(123_456_789) },
            {
                new(MarketSeriesKind.EquityClose, UsdEquityId),
                new(MarketQuoteUnit.Share, "USD", long.MaxValue)
            },
            { UsdSeries, new(MarketQuoteUnit.ForeignCurrencyUnit, "TRY", 1) },
            { GoldSeries, GoldQuote(500, 500) }
        };

    [Theory]
    [MemberData(nameof(SupportedShapes))]
    public async Task Record_EverySupportedShapeKeepsExactValuesAndOneReceipt(
        MarketSeriesInput series,
        MarketQuoteInput quote)
    {
        var observedAt = new DateTimeOffset(2026, 12, 1, 18, 5, 6, TimeSpan.FromHours(3));
        var result = await RecordAsync(
            "key-1",
            series,
            quote,
            source: new MarketQuoteSourceInput(
                " SYNTHETIC-1 ",
                " Synthetic source ",
                " REF-1 ",
                observedAt));

        var stored = Assert.Single(_store.Revisions);
        Assert.Equal(result.ObservationId, stored.Id);
        Assert.Equal(series.Kind, stored.Series.Kind);
        Assert.Equal(series.AssetId, stored.Series.AssetId);
        Assert.Equal(series.ForeignCurrencyCode?.ToUpperInvariant(), stored.Series.ForeignCurrency?.Value);
        Assert.Equal(EffectiveDate, stored.EffectiveDate);
        Assert.Equal(MarketRevisionKind.Initial, stored.RevisionKind);
        Assert.Equal(quote.Unit, stored.Quote!.Unit);
        Assert.Equal(quote.CurrencyCode, stored.Quote.Currency.Value);
        Assert.Equal(quote.PriceRawE8, stored.Quote.Price?.RawE8);
        Assert.Equal(quote.BidRawE8, stored.Quote.Bid?.RawE8);
        Assert.Equal(quote.AskRawE8, stored.Quote.Ask?.RawE8);
        Assert.Equal("SYNTHETIC-1", stored.Source!.Code);
        Assert.Equal("Synthetic source", stored.Source.Label);
        Assert.Equal("REF-1", stored.Source.Reference);
        Assert.Equal(observedAt, stored.Source.ObservedAtUtc);
        Assert.Equal(TimeSpan.Zero, stored.Source.ObservedAtUtc!.Value.Offset);
        Assert.Equal(MarketCaptureMethod.Manual, stored.CaptureMethod);
        Assert.Equal(Now, stored.RecordedAtUtc);

        var receipt = Assert.Single(_store.Receipts.Values);
        Assert.Equal(MarketObservationOperationCodes.Record, receipt.Scope.OperationCode);
        Assert.Equal(stored.Id, receipt.ObservationId);
        Assert.Equal(Now, receipt.CreatedAtUtc);
    }

    public static TheoryData<string, MarketSeriesInput, MarketQuoteInput> RefusedShapes
        => new()
        {
            { MarketObservationErrorCodes.SeriesInvalid, new(MarketSeriesKind.FundNav), FundQuote(1) },
            { MarketObservationErrorCodes.SeriesInvalid, new(MarketSeriesKind.FundNav, Guid.Empty), FundQuote(1) },
            { MarketObservationErrorCodes.SeriesInvalid, new((MarketSeriesKind)99), FundQuote(1) },
            { MarketObservationErrorCodes.SeriesInvalid, new(MarketSeriesKind.FxRate, ForeignCurrencyCode: "US"), FxQuote("TRY") },
            { MarketObservationErrorCodes.SeriesInvalid, new(MarketSeriesKind.PhysicalGoldBidAsk, GoldAssetId), GoldQuote(1, 1) },
            { MarketObservationErrorCodes.SeriesNotFound, new(MarketSeriesKind.FundNav, Id("ff")), FundQuote(1) },
            { MarketObservationErrorCodes.SeriesNotFound, new(MarketSeriesKind.FxRate, ForeignCurrencyCode: "GBP"), FxQuote("TRY") },
            { MarketObservationErrorCodes.SeriesUnsupported, new(MarketSeriesKind.EquityClose, FundId), new(MarketQuoteUnit.Share, "TRY", 1) },
            { MarketObservationErrorCodes.SeriesUnsupported, new(MarketSeriesKind.FundNav, FundWithoutCurrencyId), FundQuote(1) },
            { MarketObservationErrorCodes.SeriesUnsupported, new(MarketSeriesKind.FundNav, FundInSharesId), FundQuote(1) },
            { MarketObservationErrorCodes.SeriesUnsupported, new(MarketSeriesKind.FxRate, ForeignCurrencyCode: "TRY"), FxQuote("TRY") },
            { MarketObservationErrorCodes.QuoteInvalid, FundSeries, FundQuote(0) },
            { MarketObservationErrorCodes.QuoteInvalid, FundSeries, FundQuote(-1) },
            { MarketObservationErrorCodes.QuoteInvalid, FundSeries, new(MarketQuoteUnit.FundUnit, "TRY") },
            { MarketObservationErrorCodes.QuoteInvalid, FundSeries, new(MarketQuoteUnit.FundUnit, null!, 1) },
            { MarketObservationErrorCodes.QuoteInvalid, FundSeries, new(MarketQuoteUnit.FundUnit, "USD", 1) },
            { MarketObservationErrorCodes.QuoteInvalid, FundSeries, new(MarketQuoteUnit.Share, "TRY", 1) },
            { MarketObservationErrorCodes.QuoteInvalid, FundSeries, GoldQuote(1, 1) },
            { MarketObservationErrorCodes.QuoteInvalid, UsdSeries, FxQuote("USD") },
            { MarketObservationErrorCodes.QuoteInvalid, UsdSeries, FxQuote("EUR") },
            { MarketObservationErrorCodes.QuoteInvalid, GoldSeries, GoldQuote(2, 1) },
            { MarketObservationErrorCodes.QuoteInvalid, GoldSeries, GoldQuote(0, 1) },
            { MarketObservationErrorCodes.QuoteInvalid, GoldSeries, GoldQuote(1, null) },
            { MarketObservationErrorCodes.QuoteInvalid, GoldSeries, new(MarketQuoteUnit.FineGram, "USD", null, 1, 1) }
        };

    [Theory]
    [MemberData(nameof(RefusedShapes))]
    public async Task Record_RefusesBadShapesWithoutRevisionOrReceipt(
        string expectedCode,
        MarketSeriesInput series,
        MarketQuoteInput quote)
    {
        await AssertRefusedAsync(expectedCode, () => RecordAsync("key-1", series, quote));

        Assert.Empty(_store.Revisions);
        Assert.Empty(_store.Receipts);
    }

    [Fact]
    public async Task Record_RefusesBadSourcesAndUnknownHousehold()
    {
        foreach (var source in new MarketQuoteSourceInput?[]
                 {
                     null,
                     new("lower", "Label"),
                     new(new string('A', 65), "Label"),
                     new("SOURCE", " "),
                     new("SOURCE", new string('l', 121)),
                     new("SOURCE", "Label", new string('r', 129))
                 })
        {
            await AssertRefusedAsync(
                MarketObservationErrorCodes.SourceInvalid,
                () => new RecordMarketObservationUseCase(_store, _store, _clock).ExecuteAsync(
                    "key-1",
                    new RecordMarketObservationCommand(
                        HouseholdId,
                        FundSeries,
                        EffectiveDate,
                        FundQuote(1),
                        source!)));
        }

        await AssertRefusedAsync(
            MarketObservationErrorCodes.HouseholdNotFound,
            () => RecordAsync("key-1", householdId: Id("ee")));
        Assert.Empty(_store.Receipts);
    }

    [Fact]
    public async Task Record_UsesTheOperatingDateAndTheServerInstantAsBoundaries()
    {
        await RecordAsync("today", effectiveDate: OperatingToday);
        await AssertRefusedAsync(
            MarketObservationErrorCodes.EffectiveDateInFuture,
            () => RecordAsync("tomorrow", effectiveDate: OperatingToday.AddDays(1)));

        await RecordAsync("now", UsdSeries, FxQuote("TRY"), source: Source(Now));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.SourceInstantInFuture,
            () => RecordAsync("later", GoldSeries, GoldQuote(1, 2), source: Source(Now.AddTicks(1))));

        // The source business date can differ from the instant's UTC day.
        await RecordAsync(
            "date-differs",
            GoldSeries,
            GoldQuote(1, 2),
            effectiveDate: OperatingToday,
            source: Source(new DateTimeOffset(2026, 12, 1, 21, 0, 0, TimeSpan.Zero)));
        Assert.Equal(3, _store.Revisions.Count);
    }

    [Fact]
    public async Task Record_RefusesASecondInitialRevisionForOneSlotOnly()
    {
        await RecordAsync("key-1");

        await AssertRefusedAsync(
            MarketObservationErrorCodes.SlotOccupied,
            () => RecordAsync("key-2", quote: FundQuote(2)));

        await RecordAsync("key-3", effectiveDate: EffectiveDate.AddDays(-1));
        await RecordAsync("key-4", householdId: OtherHouseholdId);
        Assert.Equal(3, _store.Revisions.Count);
    }

    [Fact]
    public async Task ReplaceWithdrawAndRestore_FormOneChain()
    {
        var first = (await RecordAsync("key-1")).ObservationId;
        var second = (await ReplaceAsync("key-2", first, FundQuote(2))).ObservationId;
        var withdrawn = (await WithdrawAsync("key-3", second)).ObservationId;

        await AssertRefusedAsync(
            MarketObservationErrorCodes.AlreadyWithdrawn,
            () => WithdrawAsync("key-4", withdrawn));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.SlotOccupied,
            () => RecordAsync("key-5"));

        var restored = (await ReplaceAsync("key-6", withdrawn, FundQuote(3))).ObservationId;

        Assert.Equal([first, second, withdrawn, restored], _store.Revisions.Select(x => x.Id));
        Assert.Equal([null, first, second, withdrawn], _store.Revisions.Select(x => x.PredecessorId));
        Assert.Equal(1, _store.Revisions[0].Quote!.Price!.RawE8);
        Assert.Null(_store.Revisions[2].Quote);
        Assert.Null(_store.Revisions[2].Source);
        Assert.Equal("Synthetic reason", _store.Revisions[2].Reason);
        Assert.Equal(3, _store.Revisions[3].Quote!.Price!.RawE8);
        Assert.Equal(4, _store.Receipts.Count);
    }

    [Fact]
    public async Task Revise_RefusesStaleUnknownForeignAndMismatchedInput()
    {
        var first = (await RecordAsync("key-1")).ObservationId;
        await ReplaceAsync("key-2", first, FundQuote(2));
        var current = _store.Revisions[^1].Id;

        await AssertRefusedAsync(
            MarketObservationErrorCodes.RevisionNotCurrent,
            () => ReplaceAsync("key-3", first, FundQuote(3)));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.RevisionNotCurrent,
            () => WithdrawAsync("key-3", first));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.NotFound,
            () => WithdrawAsync("key-3", Id("fe")));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.NotFound,
            () => WithdrawAsync("key-3", current, householdId: OtherHouseholdId));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.QuoteInvalid,
            () => ReplaceAsync("key-3", current, FxQuote("TRY")));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.QuoteInvalid,
            () => ReplaceAsync("key-3", current, new(MarketQuoteUnit.FundUnit, "USD", 1)));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.SourceInstantInFuture,
            () => ReplaceAsync("key-3", current, FundQuote(3), source: Source(Now.AddSeconds(1))));

        foreach (var reason in new[] { null, " ", "two\nlines", new string('r', 257) })
        {
            await AssertRefusedAsync(
                MarketObservationErrorCodes.ReasonInvalid,
                () => WithdrawAsync("key-3", current, reason: reason!));
        }

        Assert.Equal(2, _store.Revisions.Count);
        Assert.Equal(2, _store.Receipts.Count);
    }

    [Fact]
    public async Task Replay_ReturnsTheOriginalRevisionAfterLaterRevisions()
    {
        var first = await RecordAsync("key-1");
        var second = await ReplaceAsync("key-1", first.ObservationId, FundQuote(2));
        var third = await WithdrawAsync("key-2", second.ObservationId);

        // The receipt answers before the clock is consulted.
        _clock.UtcNow = Now.AddYears(-1);

        Assert.Equal(first, await RecordAsync("key-1"));
        Assert.Equal(second, await ReplaceAsync("key-1", first.ObservationId, FundQuote(2)));
        Assert.Equal(third, await WithdrawAsync("key-2", second.ObservationId));
        Assert.Equal(3, _store.Revisions.Count);
    }

    [Fact]
    public async Task Replay_TreatsEquivalentInputAsTheSameCommand()
    {
        var instant = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var first = await RecordAsync(
            "key-1",
            UsdSeries,
            FxQuote("TRY"),
            source: Source(instant));

        Assert.Equal(
            first,
            await RecordAsync(
                "key-1",
                UsdSeries with { ForeignCurrencyCode = " USD " },
                FxQuote("try"),
                source: new MarketQuoteSourceInput(
                    " SOURCE ",
                    " Label ",
                    " ",
                    instant.ToOffset(TimeSpan.FromHours(5)))));
    }

    [Fact]
    public async Task ChangedPayloadUnderTheSameKey_Conflicts()
    {
        var first = (await RecordAsync("key-1")).ObservationId;
        var changedRecordings = new Func<Task>[]
        {
            () => RecordAsync("key-1", quote: FundQuote(2)),
            () => RecordAsync("key-1", effectiveDate: EffectiveDate.AddDays(-1)),
            () => RecordAsync("key-1", UsdSeries, FxQuote("TRY")),
            () => RecordAsync("key-1", source: new("SOURCE", "Other label")),
            () => RecordAsync("key-1", source: new("OTHER", "Label")),
            () => RecordAsync("key-1", source: new("SOURCE", "Label", "REF")),
            () => RecordAsync("key-1", source: Source(Now))
        };

        foreach (var changed in changedRecordings)
        {
            await Assert.ThrowsAsync<IdempotencyConflictException>(changed);
        }

        await ReplaceAsync("key-2", first, FundQuote(2));

        // Replacement and withdrawal share one scope, so one key cannot do both.
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => WithdrawAsync("key-2", first));
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => ReplaceAsync("key-2", first, FundQuote(2), reason: "Other reason"));
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => ReplaceAsync("key-2", _store.Revisions[^1].Id, FundQuote(2)));
        Assert.Equal(2, _store.Revisions.Count);
    }

    [Fact]
    public async Task LostRace_ReturnsTheWinnerOnlyForAnEquivalentCommand()
    {
        var winner = await RecordAsync("key-1");
        _store.HideReceiptsFromNextLookup = true;

        Assert.Equal(winner, await RecordAsync("key-1"));

        _store.HideReceiptsFromNextLookup = true;

        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => RecordAsync("key-1", quote: FundQuote(2)));
        Assert.Single(_store.Revisions);
    }

    [Fact]
    public async Task LostRevisionRace_ReturnsTheWinnerInsteadOfNotCurrent()
    {
        var root = (await RecordAsync("key-1")).ObservationId;
        var replaced = (await ReplaceAsync("replace", root, FundQuote(2))).ObservationId;

        // The same-key winner committed after this request's receipt lookup
        // and before it read the expected revision.
        _store.HideReceiptsFromNextLookup = true;
        Assert.Equal(
            replaced,
            (await ReplaceAsync("replace", root, FundQuote(2))).ObservationId);

        _store.HideReceiptsFromNextLookup = true;
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => WithdrawAsync("replace", root));

        var withdrawn = await WithdrawAsync("withdraw", replaced);
        _store.HideReceiptsFromNextLookup = true;
        Assert.Equal(withdrawn, await WithdrawAsync("withdraw", replaced));

        // Without a receipt of its own, a late writer is still refused.
        var refused = await Assert.ThrowsAsync<MarketObservationException>(
            () => WithdrawAsync("other", replaced));
        Assert.Equal(MarketObservationErrorCodes.RevisionNotCurrent, refused.ErrorCode);
        Assert.Equal(3, _store.Revisions.Count);
    }

    [Fact]
    public async Task Commands_RequireKeyAndIdentities()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => RecordAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => RecordAsync(new string('k', 257)));
        await Assert.ThrowsAsync<ArgumentException>(
            () => RecordAsync("key", householdId: Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => WithdrawAsync("key", Guid.Empty));
        await RecordAsync(new string('k', 256));
    }

    [Fact]
    public void FingerprintVersion1_IsPinned()
    {
        var recording = MarketObservationCanonicalizer.Normalize(
            new RecordMarketObservationCommand(
                HouseholdId,
                FundSeries,
                EffectiveDate,
                FundQuote(123),
                Source(Now)));
        var withdrawal = MarketObservationCanonicalizer.Normalize(
            new WithdrawMarketObservationCommand(HouseholdId, Id("c1"), "Reason"));

        Assert.Equal(
            "b2efa02845b8b2abb1bb0390906b440f5acf954d0ef5c79354701da543ddc41a",
            MarketObservationCommandFingerprint.ComputeCurrent(recording).Value);
        Assert.Equal(
            "c16b097377c296f463dbadb48e344c1c10d8a748a284d3d993ca4c36d9400844",
            MarketObservationCommandFingerprint.ComputeCurrent(withdrawal).Value);
        Assert.Throws<NotSupportedException>(
            () => MarketObservationCommandFingerprint.Compute(recording, "SHA256", 2));
    }

    [Fact]
    public async Task Get_ReturnsChainNeighborsInsideTheHouseholdOnly()
    {
        var first = (await RecordAsync("key-1")).ObservationId;
        var second = (await ReplaceAsync("key-2", first, FundQuote(2))).ObservationId;
        var useCase = new GetMarketObservationUseCase(_store);

        var original = await useCase.ExecuteAsync(new(HouseholdId, first));
        var current = await useCase.ExecuteAsync(new(HouseholdId, second));

        Assert.Equal(second, original.SuccessorId);
        Assert.False(original.IsCurrent);
        Assert.Equal(first, current.Observation.PredecessorId);
        Assert.True(current.IsCurrent);

        foreach (var query in new GetMarketObservationQuery[]
                 {
                     new(OtherHouseholdId, first),
                     new(HouseholdId, Id("fe"))
                 })
        {
            await AssertRefusedAsync(
                MarketObservationErrorCodes.NotFound,
                () => useCase.ExecuteAsync(query));
        }
    }

    [Fact]
    public async Task History_PagesByFiftyWithACursorBoundToHouseholdAndSeries()
    {
        for (var day = 0; day < 51; day++)
        {
            await RecordAsync($"day-{day}", effectiveDate: EffectiveDate.AddDays(-day));
        }

        await RecordAsync("usd", UsdSeries, FxQuote("TRY"));
        var useCase = new ListMarketObservationHistoryUseCase(_store);

        var first = await useCase.ExecuteAsync(new(HouseholdId, FundSeries));
        var second = await useCase.ExecuteAsync(new(HouseholdId, FundSeries, first.NextCursor));

        Assert.Equal(50, first.Items.Count);
        Assert.Equal(EffectiveDate, first.Items[0].Observation.EffectiveDate);
        Assert.Equal(
            EffectiveDate.AddDays(-50),
            Assert.Single(second.Items).Observation.EffectiveDate);
        Assert.Null(second.NextCursor);

        await AssertRefusedAsync(
            MarketObservationErrorCodes.CursorScopeMismatch,
            () => useCase.ExecuteAsync(new(HouseholdId, UsdSeries, first.NextCursor)));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.CursorScopeMismatch,
            () => useCase.ExecuteAsync(new(OtherHouseholdId, FundSeries, first.NextCursor)));

        foreach (var cursor in new[]
                 {
                     "",
                     " ",
                     "a",
                     "not a cursor",
                     new string('A', 513),
                     Convert.ToBase64String(Encoding.UTF8.GetBytes("null")).TrimEnd('='),
                     Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"x\":1}")).TrimEnd('='),
                     Convert.ToBase64String([0xff, 0xfe, 0xfd])
                 })
        {
            await AssertRefusedAsync(
                MarketObservationErrorCodes.CursorInvalid,
                () => useCase.ExecuteAsync(new(HouseholdId, FundSeries, cursor)));
        }

        await AssertRefusedAsync(
            MarketObservationErrorCodes.HouseholdNotFound,
            () => useCase.ExecuteAsync(new(Id("ee"), FundSeries)));
        await AssertRefusedAsync(
            MarketObservationErrorCodes.SeriesNotFound,
            () => useCase.ExecuteAsync(new(HouseholdId, new(MarketSeriesKind.FundNav, Id("ff")))));
    }

    [Fact]
    public void Diagnostics_NeverPrintFinancialOrOperatorInput()
    {
        var command = new RecordMarketObservationCommand(
            HouseholdId,
            FundSeries,
            EffectiveDate,
            FundQuote(987_654),
            new("SECRET_SOURCE", "Secret label"));

        Assert.Equal(nameof(RecordMarketObservationCommand), command.ToString());
        Assert.Equal(nameof(MarketQuoteInput), command.Quote.ToString());
        Assert.Equal(nameof(MarketQuoteSourceInput), command.Source.ToString());
        Assert.Equal(
            nameof(NormalizedMarketObservationCommand),
            MarketObservationCanonicalizer.Normalize(command).ToString());
    }

    private Task<MarketObservationCommandResult> RecordAsync(
        string key,
        MarketSeriesInput? series = null,
        MarketQuoteInput? quote = null,
        DateOnly? effectiveDate = null,
        MarketQuoteSourceInput? source = null,
        Guid? householdId = null)
        => new RecordMarketObservationUseCase(_store, _store, _clock).ExecuteAsync(
            key,
            new RecordMarketObservationCommand(
                householdId ?? HouseholdId,
                series ?? FundSeries,
                effectiveDate ?? EffectiveDate,
                quote ?? FundQuote(1),
                source ?? new MarketQuoteSourceInput("SOURCE", "Label")));

    private Task<MarketObservationCommandResult> ReplaceAsync(
        string key,
        Guid expected,
        MarketQuoteInput quote,
        MarketQuoteSourceInput? source = null,
        string reason = "Synthetic reason")
        => new ReplaceMarketObservationUseCase(_store, _store, _clock).ExecuteAsync(
            key,
            new ReplaceMarketObservationCommand(
                HouseholdId,
                expected,
                quote,
                source ?? new MarketQuoteSourceInput("SOURCE", "Label"),
                reason));

    private Task<MarketObservationCommandResult> WithdrawAsync(
        string key,
        Guid expected,
        string reason = "Synthetic reason",
        Guid? householdId = null)
        => new WithdrawMarketObservationUseCase(_store, _store, _clock).ExecuteAsync(
            key,
            new WithdrawMarketObservationCommand(
                householdId ?? HouseholdId,
                expected,
                reason));

    private static async Task AssertRefusedAsync(string expectedCode, Func<Task> action)
        => Assert.Equal(
            expectedCode,
            (await Assert.ThrowsAsync<MarketObservationException>(action)).ErrorCode);

    private static MarketQuoteInput FundQuote(long rawE8)
        => new(MarketQuoteUnit.FundUnit, "TRY", rawE8);

    private static MarketQuoteInput FxQuote(string currency)
        => new(MarketQuoteUnit.ForeignCurrencyUnit, currency, 1);

    private static MarketQuoteInput GoldQuote(long? bid, long? ask)
        => new(MarketQuoteUnit.FineGram, "TRY", null, bid, ask);

    private static MarketQuoteSourceInput Source(DateTimeOffset observedAt)
        => new("SOURCE", "Label", null, observedAt);

    private static Guid Id(string suffix)
        => Guid.Parse($"e1100000-0000-0000-0000-0000000000{suffix}");

    private sealed class MutableTimeProvider : TimeProvider
    {
        private static readonly TimeZoneInfo OperatingZone =
            TimeZoneInfo.CreateCustomTimeZone(
                "Synthetic+03",
                TimeSpan.FromHours(3),
                "Synthetic +03",
                "Synthetic +03");

        internal DateTimeOffset UtcNow { get; set; } = Now;

        public override TimeZoneInfo LocalTimeZone => OperatingZone;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    /// <summary>
    /// Keeps the port contract in memory: atomic commit, one root per slot,
    /// one successor per revision, and the winner's receipt for a lost race.
    /// </summary>
    private sealed class FakeStore : IMarketObservationStore, IMarketObservationReadStore
    {
        private static readonly MarketAssetReference[] Assets =
        [
            new(FundId, AssetType.Fund, AssetUnit.FundUnit, CurrencyCode.TRY),
            new(UsdEquityId, AssetType.Equity, AssetUnit.Share, CurrencyCode.USD),
            new(GoldAssetId, AssetType.PhysicalGold, AssetUnit.GrossGram, CurrencyCode.TRY),
            new(FundWithoutCurrencyId, AssetType.Fund, AssetUnit.FundUnit, null),
            new(FundInSharesId, AssetType.Fund, AssetUnit.Share, CurrencyCode.TRY)
        ];

        internal List<MarketObservation> Revisions { get; } = [];

        internal Dictionary<MarketObservationCommandScope, MarketObservationReceipt> Receipts { get; } = [];

        internal bool HideReceiptsFromNextLookup { get; set; }

        public Task<MarketObservationReceipt?> FindReceiptAsync(
            MarketObservationCommandScope scope,
            CancellationToken cancellationToken = default)
        {
            if (HideReceiptsFromNextLookup)
            {
                HideReceiptsFromNextLookup = false;
                return Task.FromResult<MarketObservationReceipt?>(null);
            }

            return Task.FromResult(Receipts.GetValueOrDefault(scope));
        }

        public Task<MarketObservationCommitResult> TryCommitAsync(
            MarketObservationReceipt receipt,
            MarketObservation observation,
            CancellationToken cancellationToken = default)
        {
            if (Receipts.TryGetValue(receipt.Scope, out var winner))
            {
                return Task.FromResult(new MarketObservationCommitResult(false, winner));
            }

            if (observation.PredecessorId is Guid predecessorId)
            {
                if (Revisions.Any(x => x.PredecessorId == predecessorId))
                {
                    throw MarketObservationException.RevisionNotCurrent();
                }
            }
            else if (Revisions.Any(
                         x => x.HouseholdId == observation.HouseholdId
                              && x.Series == observation.Series
                              && x.EffectiveDate == observation.EffectiveDate))
            {
                throw MarketObservationException.SlotOccupied();
            }

            Revisions.Add(observation);
            Receipts.Add(receipt.Scope, receipt);
            return Task.FromResult(new MarketObservationCommitResult(true, receipt));
        }

        public Task<MarketSeriesReferences> FindSeriesReferencesAsync(
            Guid householdId,
            MarketSeries series,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new MarketSeriesReferences(
                householdId == HouseholdId || householdId == OtherHouseholdId
                    ? CurrencyCode.TRY
                    : null,
                Assets.SingleOrDefault(x => x.AssetId == series.AssetId),
                series.ForeignCurrency?.Value is "TRY" or "USD" or "EUR"));

        public Task<MarketObservationRevision?> FindAsync(
            Guid householdId,
            Guid observationId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(
                Revisions
                    .Where(x => x.HouseholdId == householdId && x.Id == observationId)
                    .Select(ToRevision)
                    .SingleOrDefault());

        public Task<IReadOnlyList<MarketObservationRevision>> ListHistoryAsync(
            Guid householdId,
            MarketSeries series,
            int take,
            MarketObservationCursorKey? after,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<MarketObservationRevision>>(
                Revisions
                    .Where(x => x.HouseholdId == householdId
                                && x.Series == series
                                && (after is null || x.EffectiveDate < after.EffectiveDate))
                    .OrderByDescending(x => x.EffectiveDate)
                    .Take(take)
                    .Select(ToRevision)
                    .ToArray());

        private MarketObservationRevision ToRevision(MarketObservation observation)
            => new(
                observation,
                Revisions.SingleOrDefault(x => x.PredecessorId == observation.Id)?.Id);
    }
}
