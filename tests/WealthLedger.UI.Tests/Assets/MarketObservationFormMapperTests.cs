using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Navigation;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.UI.Pages;
using WealthLedger.UI.Pages.Assets;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Tests.Assets;

public sealed class MarketObservationFormMapperTests
{
    private static readonly Guid HouseholdId = Guid.NewGuid();
    private static readonly Guid AssetId = Guid.NewGuid();
    private static readonly Guid RevisionId = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 9, 18);
    private static readonly DateTimeOffset NowUtc = new(2026, 9, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly PresentationCulture Culture = PresentationCulture.CreateDefault();

    [Theory]
    [InlineData("12,34567891", 1_234_567_891)]
    [InlineData("12.34567891", 1_234_567_891)]
    [InlineData("0,00000001", 1)]
    [InlineData("210", 21_000_000_000)]
    [InlineData("92233720368,54775807", long.MaxValue)]
    public void TryMapRecord_ParsesExactLocalizedDecimalsWithoutRounding(string price, long expected)
    {
        Assert.True(Record(Form(price), Fund, out var command, out var key, out _));

        Assert.Equal(
            new MarketQuoteInput(MarketQuoteUnit.FundUnit, "TRY", PriceRawE8: expected),
            command!.Quote);
        Assert.Equal(new MarketSeriesInput(MarketSeriesKind.FundNav, AssetId), command.Series);
        Assert.Equal((HouseholdId, Today), (command.HouseholdId, command.EffectiveDate));
        Assert.Equal(new MarketQuoteSourceInput("SYN-SOURCE_1", "Synthetic bulletin"), command.Source);
        Assert.True(Guid.TryParseExact(key, "D", out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0,00")]
    [InlineData("-1")]
    [InlineData("1.234,56")]
    [InlineData("1 234")]
    [InlineData("1e2")]
    [InlineData("0,000000001")]
    [InlineData("92233720368,54775808")]
    public void TryMapRecord_RefusesZeroNegativeGroupedAndOverPreciseValues(string? price)
    {
        Assert.False(Record(Form(price), Fund, out var command, out var key, out var errors));

        Assert.Null(command);
        Assert.Null(key);
        Assert.Equal(
            [new MarketObservationFormError("Price", "MarketObservation_Validation_Price")],
            errors);
    }

    [Fact]
    public void TryMapRecord_ReadsAGoldPairAndRefusesABidAboveTheAsk()
    {
        var form = Form(null);
        form.Bid = "5000";
        form.Ask = "5000";

        Assert.True(Record(form, Gold, out var command, out _, out _));
        Assert.Equal(
            new MarketQuoteInput(
                MarketQuoteUnit.FineGram,
                "TRY",
                BidRawE8: 500_000_000_000,
                AskRawE8: 500_000_000_000),
            command!.Quote);

        form.Ask = "4999,99999999";

        Assert.False(Record(form, Gold, out _, out _, out var errors));
        Assert.Equal(
            [new MarketObservationFormError("Ask", "MarketObservation_Validation_BidAboveAsk")],
            errors);
    }

    [Theory]
    [InlineData("tcmb")]
    [InlineData("İSBANK")]
    [InlineData("SYN SOURCE")]
    [InlineData("")]
    public void TryMapRecord_RefusesASourceCodeInsteadOfChangingItsCase(string code)
    {
        var form = Form("1");
        form.SourceCode = code;

        Assert.False(Record(form, Fund, out _, out _, out var errors));
        Assert.Equal(
            [new MarketObservationFormError("SourceCode", "MarketObservation_Validation_SourceCode")],
            errors);
    }

    [Fact]
    public void TryMapRecord_ReportsEveryInvalidFieldAtOnce()
    {
        var form = new NewObservationForm
        {
            EffectiveDate = "18.09.2026",
            SourceLabel = "two\nlines",
            SourceReference = new string('x', MarketQuoteSource.MaximumReferenceLength + 1),
            SourceObservedAt = "yesterday",
            IdempotencyKey = "not-a-key"
        };

        Assert.False(Record(form, Fund, out _, out _, out var errors));
        Assert.Equal(
            ["EffectiveDate", "Price", "SourceCode", "SourceLabel", "SourceReference", "SourceObservedAt", ""],
            errors.Select(error => error.Field));

        form.EffectiveDate = "2026-09-19";
        Record(form, Fund, out _, out _, out errors);
        Assert.Equal(
            "M011Error_MARKET_OBSERVATION_EFFECTIVE_DATE_IN_FUTURE",
            errors[0].ResourceKey);
    }

    [Theory]
    [InlineData("2026-09-18T11:30", 8, 30, 0)]
    [InlineData("2026-09-18T12:00:00", 9, 0, 0)]
    public void TryMapRecord_ReadsTheSourceTimeInTheDisplayZone(
        string value,
        int hour,
        int minute,
        int second)
    {
        var form = Form("1");
        form.SourceObservedAt = value;

        Assert.True(Record(form, Fund, out var command, out _, out _));
        Assert.Equal(
            new DateTimeOffset(2026, 9, 18, hour, minute, second, TimeSpan.Zero),
            command!.Source.ObservedAt);
        Assert.Equal(TimeSpan.Zero, command.Source.ObservedAt!.Value.Offset);
    }

    [Theory]
    // Istanbul skipped 03:00-04:00 on 2015-03-29 and repeated 03:00-04:00 on
    // 2015-11-08, so neither local time names one instant.
    [InlineData("2015-03-29T03:30", "MarketObservation_Validation_SourceInstant")]
    [InlineData("2015-11-08T03:30", "MarketObservation_Validation_SourceInstant")]
    [InlineData("2026-09-18T12:00:01", "M011Error_MARKET_OBSERVATION_SOURCE_INSTANT_IN_FUTURE")]
    public void TryMapRecord_RefusesASourceTimeItWouldHaveToGuess(string value, string resourceKey)
    {
        var form = Form("1");
        form.SourceObservedAt = value;

        Assert.False(Record(form, Fund, out _, out _, out var errors));
        Assert.Equal([new MarketObservationFormError("SourceObservedAt", resourceKey)], errors);
    }

    [Fact]
    public void TryMapReplaceAndWithdraw_RequireAReasonAndTheirOwnKey()
    {
        var replace = new ReplaceObservationForm
        {
            Price = "34,5",
            SourceCode = "SYN-SOURCE_1",
            SourceLabel = "Synthetic bulletin",
            IdempotencyKey = Guid.NewGuid().ToString("D")
        };
        var withdraw = new WithdrawObservationForm { Next = WithdrawObservationForm.RecordNext };

        Assert.False(MarketObservationFormMapper.TryMapReplace(
            replace, HouseholdId, RevisionId, MarketQuoteUnit.ForeignCurrencyUnit, "TRY",
            NowUtc, Culture.DisplayTimeZone, out _, out _, out var errors));
        Assert.Equal(
            [new MarketObservationFormError("Reason", "MarketObservation_Validation_Reason")],
            errors);
        Assert.False(MarketObservationFormMapper.TryMapWithdraw(
            withdraw, HouseholdId, RevisionId, out _, out _, out errors));
        Assert.Equal(["Reason", ""], errors.Select(error => error.Field));

        replace.Reason = " Synthetic correction. ";
        withdraw.Reason = "Synthetic withdrawal.";
        withdraw.IdempotencyKey = Guid.NewGuid().ToString("D");

        Assert.True(MarketObservationFormMapper.TryMapReplace(
            replace, HouseholdId, RevisionId, MarketQuoteUnit.ForeignCurrencyUnit, "TRY",
            NowUtc, Culture.DisplayTimeZone, out var replacement, out _, out _));
        Assert.Equal(
            new ReplaceMarketObservationCommand(
                HouseholdId,
                RevisionId,
                new MarketQuoteInput(MarketQuoteUnit.ForeignCurrencyUnit, "TRY", 3_450_000_000),
                new MarketQuoteSourceInput("SYN-SOURCE_1", "Synthetic bulletin"),
                "Synthetic correction."),
            replacement);
        Assert.True(MarketObservationFormMapper.TryMapWithdraw(
            withdraw, HouseholdId, RevisionId, out var withdrawal, out _, out _));
        Assert.Equal(
            new WithdrawMarketObservationCommand(HouseholdId, RevisionId, "Synthetic withdrawal."),
            withdrawal);
    }

    [Fact]
    public void SeriesSelection_RoundTripsEveryKind()
    {
        foreach (var token in new[]
                 {
                     $"FUND_NAV:{AssetId:D}",
                     $"EQUITY_CLOSE:{AssetId:D}",
                     "FX_RATE:USD",
                     "PHYSICAL_GOLD_BID_ASK"
                 })
        {
            Assert.True(MarketSeriesSelection.TryParse(token, out var selection));
            Assert.Equal(token, selection!.Token);
            Assert.Equal(selection, MarketSeriesSelection.From(selection.Series));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("FUND_NAV")]
    [InlineData("FUND_NAV:")]
    [InlineData("FUND_NAV:00000000-0000-0000-0000-000000000000")]
    [InlineData("FUND_NAV:USD")]
    [InlineData("fund_nav:62000000-0000-0000-0000-0000000000b1")]
    [InlineData("FUND_NAV:62000000000000000000000000000001")]
    [InlineData("FX_RATE:usd")]
    [InlineData("FX_RATE:USDT")]
    [InlineData("FX_RATE:US1")]
    [InlineData("FX_RATE")]
    [InlineData("PHYSICAL_GOLD_BID_ASK:")]
    [InlineData("PHYSICAL_GOLD_BID_ASK:TRY")]
    [InlineData("SILVER")]
    public void SeriesSelection_RefusesAnyOtherToken(string? token)
    {
        Assert.False(MarketSeriesSelection.TryParse(token, out var selection));
        Assert.Null(selection);
    }

    [Fact]
    public void SeriesOptions_OfferOnlySupportedSeriesAndAlwaysGold()
    {
        var text = new UiText(Culture);
        var choices = new ScopeChoices(
            [],
            [],
            [],
            [
                Asset("FUND", AssetType.Fund, AssetUnit.FundUnit, "TRY", isActive: false),
                Asset("NO_CURRENCY", AssetType.Fund, AssetUnit.FundUnit, null),
                Asset("WRONG_UNIT", AssetType.Equity, AssetUnit.Piece, "USD"),
                Asset("EQUITY", AssetType.Equity, AssetUnit.Share, "USD"),
                Asset("LAND", AssetType.Land, AssetUnit.LandParcel, "TRY")
            ])
        {
            Currencies =
            [
                new CurrencyNavigationItem("TRY", "Synthetic Lira", 2),
                new CurrencyNavigationItem("USD", "Synthetic Dollar", 2)
            ]
        };

        var groups = MarketSeriesOptions.Build(choices, "TRY", text);

        Assert.Equal(
            [
                ("Synthetic FUND (FUND) · TRY", false),
                ("Synthetic EQUITY (EQUITY) · USD", true),
                ("Synthetic Dollar · 1 USD = ? TRY", true),
                ("Fiziki altın (alış/satış) · TRY", true)
            ],
            groups.SelectMany(group => group.Options)
                .Select(option => (option.Label, option.IsActive)));

        var onlyGold = MarketSeriesOptions.Build(new ScopeChoices([], [], [], []), "TRY", text);
        Assert.Equal("PHYSICAL_GOLD_BID_ASK", Assert.Single(Assert.Single(onlyGold).Options).Value);
    }

    private static MarketSeriesSelection Fund
        => MarketSeriesSelection.From(MarketSeries.Create(MarketSeriesKind.FundNav, AssetId));

    private static MarketSeriesSelection Gold
        => MarketSeriesSelection.From(MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk));

    private static NewObservationForm Form(string? price)
        => new()
        {
            EffectiveDate = "2026-09-18",
            Price = price,
            SourceCode = "SYN-SOURCE_1",
            SourceLabel = " Synthetic bulletin ",
            IdempotencyKey = Guid.NewGuid().ToString("D")
        };

    private static bool Record(
        NewObservationForm form,
        MarketSeriesSelection series,
        out RecordMarketObservationCommand? command,
        out string? key,
        out IReadOnlyList<MarketObservationFormError> errors)
        => MarketObservationFormMapper.TryMapRecord(
            form,
            HouseholdId,
            series,
            "TRY",
            Today,
            NowUtc,
            Culture.DisplayTimeZone,
            out command,
            out key,
            out errors);

    private static AssetNavigationItem Asset(
        string code,
        AssetType type,
        AssetUnit unit,
        string? currency,
        bool isActive = true)
        => new(
            Guid.NewGuid(),
            code,
            "Synthetic " + code,
            type,
            unit,
            currency,
            LotTrackingMode.None,
            isActive,
            DateTimeOffset.UnixEpoch);
}
