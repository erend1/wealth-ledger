using System.Numerics;
using WealthLedger.Application.Valuation;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.Tests.Valuation;

/// <summary>
/// The exact arithmetic, freshness and completeness of one valuation, without
/// any store.
/// </summary>
public sealed class ValuationCalculatorTests
{
    private const long Unit = 100_000_000L;

    private static readonly Guid HouseholdId =
        Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly DateOnly AsOf = new(2026, 9, 30);
    private static readonly DateTimeOffset DerivedAt =
        new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 1_235)]
    [InlineData(2, 123_457)]
    [InlineData(8, 123_456_789_012)]
    public void BaseCash_IsItsOwnValueInHouseholdMinorUnits(
        int minorUnitDigits,
        long expected)
    {
        var line = Assert.Single(
            Calculate([Cash(123_456_789_012)], [], minorUnitDigits).Lines);

        Assert.Equal(expected, line.AmountMinorUnits);
        Assert.Null(line.Price);
        Assert.Null(line.Fx);
        Assert.Empty(line.IssueCodes);
        Assert.Empty(line.WarningCodes);
    }

    // With two digits, half a minor unit is 0.005.
    [Theory]
    [InlineData(500_000, 0)]
    [InlineData(500_001, 1)]
    [InlineData(1_500_000, 2)]
    [InlineData(2_500_000, 2)]
    [InlineData(2_499_999, 2)]
    [InlineData(-500_000, 0)]
    [InlineData(-500_001, -1)]
    [InlineData(-1_500_000, -2)]
    [InlineData(-2_500_000, -2)]
    [InlineData(-3_500_000, -4)]
    public void Midpoint_RoundsToEvenForBothSigns(long quantityRawE8, long expected)
        => Assert.Equal(expected, AmountOf([Cash(quantityRawE8)], []));

    [Fact]
    public void RoundedZero_IsAGenuineAmount()
    {
        var result = Calculate([Cash(1)], []);

        Assert.Equal(0, Assert.Single(result.Lines).AmountMinorUnits);
        Assert.Equal(0, result.TotalMinorUnits);
        Assert.Equal(ValuationCompleteness.Complete, result.Completeness);
    }

    [Fact]
    public void ForeignCash_IsMultipliedByItsDirectRate()
    {
        var usd = Cash(250 * Unit, "USD", AssetType.Currency);
        var fx = Fx("USD", 41_12345678);

        var line = Assert.Single(Calculate([usd], [fx]).Lines);

        // 250 x 41.12345678 = 10,280.864195
        Assert.Equal(1_028_086, line.AmountMinorUnits);
        Assert.Null(line.Price);
        Assert.Equal(fx.Id, line.Fx!.ObservationId);
    }

    [Fact]
    public void FundAndEquity_InBaseCurrency_NeedNoRate()
    {
        var fund = Holding("FUND", AssetType.Fund, AssetUnit.FundUnit, 15 * Unit);
        var equity = Holding("SHARE", AssetType.Equity, AssetUnit.Share, 3 * Unit);

        var result = Calculate(
            [fund, equity],
            [
                Priced(fund, MarketSeriesKind.FundNav, 2_34567800),
                Priced(equity, MarketSeriesKind.EquityClose, 10_01000000)
            ]);

        // 15 x 2.345678 = 35.18517 and 3 x 10.01 = 30.03
        Assert.Equal([3_519L, 3_003L], result.Lines.Select(line => line.AmountMinorUnits!.Value));
        Assert.Equal(6_522, result.TotalMinorUnits);
        Assert.All(result.Lines, line => Assert.Null(line.Fx));
    }

    [Fact]
    public void ForeignSecurity_IsRoundedOnceAfterBothFactors()
    {
        var share = Holding("SHARE", AssetType.Equity, AssetUnit.Share, Unit, "USD");

        // 0.005 USD x 3 = 0.015 TRY, which is 2 minor units half-even.
        // Rounding the USD price first would give 0.00 or 0.03.
        Assert.Equal(
            2,
            AmountOf(
                [share],
                [
                    Priced(share, MarketSeriesKind.EquityClose, 500_000, currency: "USD"),
                    Fx("USD", 3 * Unit)
                ]));
    }

    [Fact]
    public void Gold_IsMarkedAtTheBidOnItsExactFineWeight()
    {
        // 10 g at 916 and 5 g at 995: 9.16 + 4.975 = 14.135 fine grams.
        var gold = Gold(15 * Unit, (10 * Unit, 916_000), (5 * Unit, 995_000));
        var quote = GoldQuote(4_000_12000000, 4_100 * Unit);

        var line = Assert.Single(Calculate([gold], [quote]).Lines);

        // 14.135 x 4,000.12 = 56,541.6962
        Assert.Equal(5_654_170, line.AmountMinorUnits);
        Assert.Equal(14.135m, line.FineWeightGrams);
        Assert.Equal(15 * Unit, line.QuantityRawE8);
        Assert.Equal(4_100 * Unit, line.Price!.Quote.Ask!.RawE8);
    }

    [Fact]
    public void Gold_KeepsFineWeightBelowTheE8GridUntilTheFinalRounding()
    {
        // 0.00000001 g at 1 ppm is 1E-14 fine grams. A bid of 5E8 per gram
        // gives 0.000005, which is 500 units of an eight-digit currency.
        var gold = Gold(1, (1, 1));

        Assert.Equal(
            500,
            AmountOf(
                [gold],
                [GoldQuote(500_000_000 * Unit, 500_000_000 * Unit)],
                minorUnitDigits: 8));
        Assert.Equal(
            0.00000000000001m,
            Assert.Single(Calculate([gold], []).Lines).FineWeightGrams);
    }

    [Fact]
    public void Gold_WithZeroGrossButFineExposure_IsValuedAndWarnsBySign()
    {
        var owed = Gold(0, (10 * Unit, 916_000), (-10 * Unit, 995_000));
        var held = Gold(0, (10 * Unit, 995_000), (-10 * Unit, 916_000));
        var quote = GoldQuote(100 * Unit, 100 * Unit);

        var negative = Assert.Single(Calculate([owed], [quote]).Lines);
        var positive = Assert.Single(Calculate([held], [quote]).Lines);

        Assert.Equal(-7_900, negative.AmountMinorUnits);
        Assert.Equal([ValuationWarningCodes.NegativeQuantity], negative.WarningCodes);
        Assert.Equal(7_900, positive.AmountMinorUnits);
        Assert.Empty(positive.WarningCodes);
    }

    [Fact]
    public void Gold_WithExactlyZeroFineWeight_IsZeroWithoutAQuote()
    {
        // 10 g at 500 against -5 g at 1000: 5 g gross and no fine weight.
        var gold = Gold(5 * Unit, (10 * Unit, 500_000), (-5 * Unit, 1_000_000));

        var alone = Calculate([gold], []);
        var line = Assert.Single(alone.Lines);

        Assert.Equal(0, line.AmountMinorUnits);
        Assert.Null(line.Price);
        Assert.Empty(line.IssueCodes);
        Assert.Equal(ValuationCompleteness.Complete, alone.Completeness);

        // It is not a valued exposure, so it cannot make a result partial.
        var fund = Holding("FUND", AssetType.Fund, AssetUnit.FundUnit, Unit);
        var mixed = Calculate([fund, gold], []);

        Assert.Equal(ValuationCompleteness.Unavailable, mixed.Completeness);
        Assert.Null(mixed.TotalMinorUnits);
        Assert.Null(mixed.KnownSubtotalMinorUnits);
    }

    [Fact]
    public void Gold_InAnotherBaseCurrency_UsesTheSameHouseholdQuoteWithoutFx()
    {
        var lira = Gold(10 * Unit, (10 * Unit, 995_000));
        var dollar = lira with { AssetBaseCurrency = CurrencyCode.USD };
        var quote = GoldQuote(100 * Unit, 101 * Unit);

        var expected = Assert.Single(Calculate([lira], [quote]).Lines);
        var line = Assert.Single(Calculate([dollar], [quote]).Lines);

        Assert.Equal(99_500, expected.AmountMinorUnits);
        Assert.Equal(expected.AmountMinorUnits, line.AmountMinorUnits);
        Assert.Equal("USD", line.AssetBaseCurrencyCode);
        Assert.Null(line.Fx);
        Assert.Empty(line.IssueCodes);

        // Without the gold quote, only the price is missing.
        Assert.Equal(
            [ValuationIssueCodes.PriceMissing],
            Assert.Single(Calculate([dollar], []).Lines).IssueCodes);
    }

    [Theory]
    [InlineData(0, ObservationFreshness.Fresh)]
    [InlineData(7, ObservationFreshness.Fresh)]
    [InlineData(8, ObservationFreshness.Stale)]
    [InlineData(400, ObservationFreshness.Stale)]
    public void Freshness_EndsAfterTheSeventhDay(
        int ageDays,
        ObservationFreshness expected)
    {
        var fund = Holding("FUND", AssetType.Fund, AssetUnit.FundUnit, Unit);
        var nav = Priced(fund, MarketSeriesKind.FundNav, Unit, ageDays);

        var line = Assert.Single(Calculate([fund], [nav]).Lines);

        // A stale quote stays visible with its age while its amount does not.
        Assert.Equal(nav.Id, line.Price!.ObservationId);
        Assert.Equal(nav.EffectiveDate, line.Price.EffectiveDate);
        Assert.Equal(ageDays, line.Price.AgeDays);
        Assert.Equal(expected, line.Price.Freshness);

        if (expected == ObservationFreshness.Fresh)
        {
            Assert.Equal(100, line.AmountMinorUnits);
            Assert.Empty(line.IssueCodes);
        }
        else
        {
            Assert.Null(line.AmountMinorUnits);
            Assert.Equal([ValuationIssueCodes.PriceStale], line.IssueCodes);
        }
    }

    [Theory]
    [InlineData(2, 5, new string[0])]
    [InlineData(8, 0, new[] { ValuationIssueCodes.PriceStale })]
    [InlineData(0, 8, new[] { ValuationIssueCodes.FxStale })]
    [InlineData(9, 8, new[] { ValuationIssueCodes.PriceStale, ValuationIssueCodes.FxStale })]
    [InlineData(null, 0, new[] { ValuationIssueCodes.PriceMissing })]
    [InlineData(0, null, new[] { ValuationIssueCodes.FxMissing })]
    [InlineData(null, 8, new[] { ValuationIssueCodes.PriceMissing, ValuationIssueCodes.FxStale })]
    [InlineData(null, null, new[] { ValuationIssueCodes.PriceMissing, ValuationIssueCodes.FxMissing })]
    public void EachLeg_IsJudgedOnItsOwn(
        int? priceAge,
        int? fxAge,
        string[] expectedIssues)
    {
        var share = Holding("SHARE", AssetType.Equity, AssetUnit.Share, Unit, "USD");
        var observations = new List<MarketObservation>();

        if (priceAge is int age)
        {
            observations.Add(
                Priced(share, MarketSeriesKind.EquityClose, 2 * Unit, age, "USD"));
        }

        if (fxAge is int rateAge)
        {
            observations.Add(Fx("USD", 3 * Unit, rateAge));
        }

        var line = Assert.Single(Calculate([share], observations).Lines);

        Assert.Equal(expectedIssues, line.IssueCodes);
        Assert.Equal(expectedIssues.Length == 0 ? 600 : null, line.AmountMinorUnits);
        Assert.Equal(priceAge, line.Price?.AgeDays);
        Assert.Equal(fxAge, line.Fx?.AgeDays);
    }

    [Fact]
    public void Completeness_SeparatesATotalASubtotalAndNoSum()
    {
        var fund = Holding("FUND", AssetType.Fund, AssetUnit.FundUnit, Unit);
        var nav = Priced(fund, MarketSeriesKind.FundNav, 5 * Unit);

        var empty = Calculate([], []);
        var complete = Calculate([Cash(Unit), fund], [nav]);
        var partial = Calculate([Cash(Unit), fund], []);
        var unavailable = Calculate([fund], []);

        Assert.Equal(
            (ValuationCompleteness.Complete, 0L, null),
            SumsOf(empty));
        Assert.Equal(
            (ValuationCompleteness.Complete, 600L, null),
            SumsOf(complete));
        Assert.Equal(
            (ValuationCompleteness.Partial, null, 100L),
            SumsOf(partial));
        Assert.Equal(
            (ValuationCompleteness.Unavailable, null, null),
            SumsOf(unavailable));
    }

    [Fact]
    public void Total_IsTheSumOfTheRoundedLines()
    {
        // Each line is 0.006 and rounds to 1. The unrounded sum is 0.018.
        var result = Calculate(
            [Cash(600_000), Cash(600_000, code: "B"), Cash(600_000, code: "C")],
            []);

        Assert.Equal(3, result.TotalMinorUnits);
    }

    [Theory]
    [InlineData(AssetType.RealEstate, AssetUnit.Property)]
    [InlineData(AssetType.Other, AssetUnit.Other)]
    [InlineData(AssetType.Fund, AssetUnit.Share)]
    [InlineData(AssetType.Equity, AssetUnit.FundUnit)]
    [InlineData(AssetType.Cash, AssetUnit.Piece)]
    public void UnsupportedShape_KeepsItsQuantityWithoutAnAmount(
        AssetType type,
        AssetUnit unit)
    {
        var line = Assert.Single(
            Calculate([Holding("X", type, unit, 7 * Unit)], []).Lines);

        Assert.Equal(7 * Unit, line.QuantityRawE8);
        Assert.Null(line.AmountMinorUnits);
        Assert.Equal([ValuationIssueCodes.AssetShapeUnsupported], line.IssueCodes);
    }

    [Fact]
    public void AssetWithoutABaseCurrency_IsUnsupported()
    {
        var fund = Holding("FUND", AssetType.Fund, AssetUnit.FundUnit, Unit) with
        {
            AssetBaseCurrency = null
        };

        Assert.Equal(
            [ValuationIssueCodes.AssetShapeUnsupported],
            Assert.Single(Calculate([fund], []).Lines).IssueCodes);
    }

    [Fact]
    public void ExtremeFactors_StayExactWhenTheAmountFits()
    {
        // The raw factors alone need 126 bits, and 189 with a large price.
        var share = Holding(
            "SHARE", AssetType.Equity, AssetUnit.Share, long.MaxValue, "USD");
        var huge = Fx("USD", long.MaxValue);

        // 92,233,720,368.54775807 squared x 0.00000001 = 85,070,591,730,234.6
        Assert.Equal(
            85_070_591_730_235,
            AmountOf(
                [share],
                [Priced(share, MarketSeriesKind.EquityClose, 1, currency: "USD"), huge],
                minorUnitDigits: 0));

        Assert.Throws<OverflowException>(
            () => Calculate(
                [share],
                [
                    Priced(share, MarketSeriesKind.EquityClose, long.MaxValue, currency: "USD"),
                    huge
                ]));
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void LineAmount_IsBoundedByMoney(long quantityRawE8)
    {
        // With eight digits the amount equals the raw quantity exactly.
        Assert.Equal(
            quantityRawE8,
            AmountOf([Cash(quantityRawE8)], [], minorUnitDigits: 8));

        var usd = Cash(quantityRawE8, "USD", AssetType.Currency);

        Assert.Throws<OverflowException>(
            () => Calculate([usd], [Fx("USD", Unit + 1)], minorUnitDigits: 8));
    }

    [Fact]
    public void Total_IsBoundedByMoneyAlthoughEveryLineFits()
        => Assert.Throws<OverflowException>(
            () => Calculate(
                [Cash(long.MaxValue), Cash(1, code: "B")],
                [],
                minorUnitDigits: 8));

    [Fact]
    public void Total_NetsSignedLinesBeyondTheRangeOfOneSide()
        => Assert.Equal(
            1,
            Calculate(
                [Cash(long.MaxValue), Cash(2, code: "B"), Cash(-long.MaxValue, code: "C"), Cash(-1, code: "D")],
                [],
                minorUnitDigits: 8).TotalMinorUnits);

    [Fact]
    public void NegativeHolding_KeepsItsSignAndWarns()
    {
        var fund = Holding("FUND", AssetType.Fund, AssetUnit.FundUnit, -2 * Unit);

        var line = Assert.Single(
            Calculate([fund], [Priced(fund, MarketSeriesKind.FundNav, 3 * Unit)]).Lines);

        Assert.Equal(-600, line.AmountMinorUnits);
        Assert.Equal([ValuationWarningCodes.NegativeQuantity], line.WarningCodes);
        Assert.Empty(line.IssueCodes);
    }

    [Fact]
    public void ImpossibleSelections_FailClosed()
    {
        var fund = Holding("FUND", AssetType.Fund, AssetUnit.FundUnit, Unit);
        var nav = Priced(fund, MarketSeriesKind.FundNav, Unit);

        AssertInconsistent([Priced(fund, MarketSeriesKind.FundNav, Unit, ageDays: -1)]);
        AssertInconsistent([nav, Priced(fund, MarketSeriesKind.FundNav, Unit, ageDays: 1)]);
        AssertInconsistent([Priced(fund, MarketSeriesKind.FundNav, Unit, currency: "USD")]);
        AssertInconsistent([nav.Withdraw(Guid.NewGuid(), "Wrong value", nav.RecordedAtUtc)]);
        AssertInconsistent([nav], householdId: Guid.NewGuid());
        AssertInconsistent([nav, Fx("USD", Unit)]);
        AssertInconsistent([nav], minorUnitDigits: 9);

        void AssertInconsistent(
            IReadOnlyList<MarketObservation> observations,
            Guid? householdId = null,
            int minorUnitDigits = 2)
        {
            var exception = Assert.Throws<ValuationException>(
                () => Calculate([fund], observations, minorUnitDigits, householdId));

            Assert.Equal(ValuationErrorCodes.InputInconsistent, exception.ErrorCode);
            Assert.Equal(ValuationErrorCategory.Unavailable, exception.Category);
        }
    }

    [Fact]
    public void Result_NamesItsMethodAndPolicyAndNeverPrintsValues()
    {
        var fund = Holding("FUND", AssetType.Fund, AssetUnit.FundUnit, Unit);
        var result = Calculate([fund], [Priced(fund, MarketSeriesKind.FundNav, Unit)]);

        Assert.Equal("SIGNED_REFERENCE_MARK_V1", result.MethodCode);
        Assert.Equal("CALENDAR_DAYS_7_V1", result.FreshnessPolicyCode);
        Assert.Equal(7, result.MaximumFreshAgeDays);
        Assert.Equal(DerivedAt, result.DerivedAtUtc);
        Assert.Equal("TRY", result.BaseCurrencyCode);
        Assert.Equal("SYNTHETIC", result.Lines[0].Price!.Source.Code);
        Assert.Equal(nameof(DatedValuation), result.ToString());
        Assert.Equal(nameof(ValuationLine), result.Lines[0].ToString());
        Assert.Equal(nameof(ValuationObservation), result.Lines[0].Price!.ToString());
    }

    private static (ValuationCompleteness, long?, long?) SumsOf(DatedValuation result)
        => (result.Completeness, result.TotalMinorUnits, result.KnownSubtotalMinorUnits);

    private static long? AmountOf(
        IReadOnlyList<ValuationHolding> holdings,
        IReadOnlyList<MarketObservation> observations,
        int minorUnitDigits = 2)
        => Assert.Single(
            Calculate(holdings, observations, minorUnitDigits).Lines).AmountMinorUnits;

    private static DatedValuation Calculate(
        IReadOnlyList<ValuationHolding> holdings,
        IReadOnlyList<MarketObservation> observations,
        int minorUnitDigits = 2,
        Guid? householdId = null)
        => ValuationCalculator.Calculate(
            new ValuationInputs(
                householdId ?? HouseholdId,
                PortfolioId: null,
                AsOf,
                new ValuationScope(CurrencyCode.TRY, minorUnitDigits),
                holdings,
                observations),
            DerivedAt);

    private static ValuationHolding Cash(
        long quantityRawE8,
        string currency = "TRY",
        AssetType type = AssetType.Cash,
        string? code = null)
        => Holding(
            code ?? currency,
            type,
            AssetUnit.CurrencyUnit,
            quantityRawE8,
            currency);

    private static ValuationHolding Holding(
        string code,
        AssetType type,
        AssetUnit unit,
        long quantityRawE8,
        string currency = "TRY")
        => new(
            Guid.NewGuid(),
            code,
            code,
            type,
            unit,
            new CurrencyCode(currency),
            AssetIsActive: true,
            quantityRawE8,
            FineWeightRaw: null);

    private static ValuationHolding Gold(
        long quantityRawE8,
        params (long GrossRawE8, int FinenessPpm)[] lots)
        => Holding("GOLD", AssetType.PhysicalGold, AssetUnit.GrossGram, quantityRawE8) with
        {
            FineWeightRaw = lots.Aggregate(
                BigInteger.Zero,
                (sum, lot) => sum + (BigInteger)lot.GrossRawE8 * lot.FinenessPpm)
        };

    private static MarketObservation Priced(
        ValuationHolding holding,
        MarketSeriesKind kind,
        long priceRawE8,
        int ageDays = 0,
        string currency = "TRY")
    {
        var series = MarketSeries.Create(kind, holding.AssetId);

        return Record(
            series,
            MarketQuote.Create(series.QuoteUnit, new CurrencyCode(currency), priceRawE8),
            ageDays);
    }

    private static MarketObservation Fx(string currency, long rateRawE8, int ageDays = 0)
    {
        var series = MarketSeries.Create(
            MarketSeriesKind.FxRate,
            foreignCurrency: new CurrencyCode(currency));

        return Record(
            series,
            MarketQuote.Create(series.QuoteUnit, CurrencyCode.TRY, rateRawE8),
            ageDays);
    }

    private static MarketObservation GoldQuote(long bidRawE8, long askRawE8)
    {
        var series = MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk);

        return Record(
            series,
            MarketQuote.Create(
                series.QuoteUnit,
                CurrencyCode.TRY,
                bidRawE8: bidRawE8,
                askRawE8: askRawE8),
            ageDays: 0);
    }

    private static MarketObservation Record(
        MarketSeries series,
        MarketQuote quote,
        int ageDays)
        => MarketObservation.Record(
            Guid.NewGuid(),
            HouseholdId,
            series,
            AsOf.AddDays(-ageDays),
            quote,
            MarketQuoteSource.Create("SYNTHETIC", "Synthetic source", null, null),
            DerivedAt);
}
