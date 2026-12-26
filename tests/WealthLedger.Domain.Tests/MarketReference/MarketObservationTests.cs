using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Domain.Tests.MarketReference;

public sealed class MarketObservationTests
{
    private static readonly Guid HouseholdId =
        Guid.Parse("a1000000-0000-0000-0000-000000000001");

    private static readonly Guid AssetId =
        Guid.Parse("a2000000-0000-0000-0000-000000000001");

    private static readonly DateOnly EffectiveDate = new(2026, 12, 1);

    private static readonly DateTimeOffset RecordedAt =
        new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(MarketSeriesKind.FundNav, true, null, MarketQuoteUnit.FundUnit)]
    [InlineData(MarketSeriesKind.EquityClose, true, null, MarketQuoteUnit.Share)]
    [InlineData(MarketSeriesKind.FxRate, false, "USD", MarketQuoteUnit.ForeignCurrencyUnit)]
    [InlineData(MarketSeriesKind.PhysicalGoldBidAsk, false, null, MarketQuoteUnit.FineGram)]
    public void Series_AcceptsOnlyTheIdentityOfItsKind(
        MarketSeriesKind kind,
        bool hasAsset,
        string? currency,
        MarketQuoteUnit unit)
    {
        var asset = hasAsset ? AssetId : (Guid?)null;
        var foreign = currency is null ? null : new CurrencyCode(currency);

        Assert.Equal(unit, MarketSeries.Create(kind, asset, foreign).QuoteUnit);
        Assert.Throws<ArgumentException>(
            () => MarketSeries.Create(kind, hasAsset ? null : AssetId, foreign));
        Assert.Throws<ArgumentException>(
            () => MarketSeries.Create(
                kind,
                asset,
                foreign is null ? CurrencyCode.EUR : null));
        Assert.Throws<ArgumentException>(
            () => MarketSeries.Create(kind, Guid.Empty, foreign));
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(long.MaxValue)]
    public void Quote_KeepsThePositiveE8RangeExactly(long rawE8)
    {
        Assert.Equal(rawE8, Price(rawE8).Price!.RawE8);

        var pair = Pair(rawE8, rawE8);

        Assert.Equal(rawE8, pair.Bid!.RawE8);
        Assert.Equal(rawE8, pair.Ask!.RawE8);
        Assert.Null(pair.Price);
    }

    [Fact]
    public void Quote_RefusesNonPositiveCrossedAndMixedShapes()
    {
        Assert.Throws<ArgumentException>(() => Price(0));
        Assert.Throws<ArgumentException>(() => Price(-1));
        Assert.Throws<ArgumentException>(() => Pair(0, 1));
        Assert.Throws<ArgumentException>(() => Pair(1, 0));
        Assert.Throws<ArgumentException>(() => Pair(2, 1));
        Assert.Throws<ArgumentException>(() => Pair(1, null));
        Assert.Throws<ArgumentException>(() => Pair(null, 1));
        Assert.Throws<ArgumentException>(
            () => MarketQuote.Create(MarketQuoteUnit.FineGram, CurrencyCode.TRY, 1));
        Assert.Throws<ArgumentException>(
            () => MarketQuote.Create(MarketQuoteUnit.Share, CurrencyCode.TRY, 1, 1, 1));
        Assert.Throws<ArgumentException>(
            () => MarketQuote.Create(MarketQuoteUnit.Share, CurrencyCode.TRY));
    }

    [Fact]
    public void Source_EnforcesTextLimitsAndNormalizesTheInstant()
    {
        var source = MarketQuoteSource.Create(
            $" {new string('A', 64)} ",
            new string('b', 120),
            new string('c', 128),
            new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.FromHours(3)));

        Assert.Equal(new string('A', 64), source.Code);
        Assert.Equal(TimeSpan.Zero, source.ObservedAtUtc!.Value.Offset);
        Assert.Equal(15, source.ObservedAtUtc.Value.Hour);
        Assert.Null(MarketQuoteSource.Create("A-1_B", "Label", "  ").Reference);

        foreach (var code in new[] { null, "", " ", "lower", "A B", "İ", "A.B", new string('A', 65) })
        {
            Assert.Throws<ArgumentException>(
                () => MarketQuoteSource.Create(code, "Label"));
        }

        foreach (var label in new[] { null, " ", "two\nlines", "bidi\u202Etext", "\uD800", new string('b', 121) })
        {
            Assert.Throws<ArgumentException>(
                () => MarketQuoteSource.Create("SOURCE", label));
        }

        Assert.Throws<ArgumentException>(
            () => MarketQuoteSource.Create("SOURCE", "Label", new string('c', 129)));
    }

    [Fact]
    public void Chain_KeepsTheSlotAndRestoresAfterWithdrawal()
    {
        var initial = Record(Price(100));
        var withdrawal = initial.Withdraw(Guid.NewGuid(), " Wrong date ", RecordedAt);
        var restored = withdrawal.Replace(
            Guid.NewGuid(),
            Price(200),
            Source(),
            "Confirmed",
            RecordedAt);

        Assert.Null(initial.PredecessorId);
        Assert.Null(initial.Reason);
        Assert.Equal(initial.Id, withdrawal.PredecessorId);
        Assert.Equal("Wrong date", withdrawal.Reason);
        Assert.Null(withdrawal.Quote);
        Assert.Null(withdrawal.Source);
        Assert.Null(withdrawal.CaptureMethod);
        Assert.Equal(withdrawal.Id, restored.PredecessorId);
        Assert.Equal(initial.Series, restored.Series);
        Assert.Equal(initial.EffectiveDate, restored.EffectiveDate);
        Assert.Equal(MarketCaptureMethod.Manual, restored.CaptureMethod);
        Assert.Throws<InvalidOperationException>(
            () => withdrawal.Withdraw(Guid.NewGuid(), "Again", RecordedAt));
        Assert.Throws<ArgumentException>(
            () => initial.Withdraw(Guid.NewGuid(), " ", RecordedAt));
        Assert.Throws<ArgumentException>(
            () => initial.Withdraw(Guid.NewGuid(), new string('r', 257), RecordedAt));
        Assert.Throws<ArgumentException>(
            () => initial.Withdraw(initial.Id, "Self", RecordedAt));
    }

    [Fact]
    public void Observation_RefusesWrongUnitInverseFxAndLaterSourceInstant()
    {
        var fx = MarketSeries.Create(
            MarketSeriesKind.FxRate,
            foreignCurrency: CurrencyCode.USD);

        Assert.Throws<ArgumentException>(
            () => Record(MarketQuote.Create(MarketQuoteUnit.Share, CurrencyCode.TRY, 1)));
        Assert.Throws<ArgumentException>(
            () => MarketObservation.Record(
                Guid.NewGuid(),
                HouseholdId,
                fx,
                EffectiveDate,
                MarketQuote.Create(MarketQuoteUnit.ForeignCurrencyUnit, CurrencyCode.USD, 1),
                Source(),
                RecordedAt));
        Assert.Throws<ArgumentException>(
            () => MarketObservation.Record(
                Guid.NewGuid(),
                HouseholdId,
                MarketSeries.Create(MarketSeriesKind.FundNav, AssetId),
                EffectiveDate,
                Price(1),
                MarketQuoteSource.Create("SOURCE", "Label", null, RecordedAt.AddTicks(1)),
                RecordedAt));
    }

    [Fact]
    public void Diagnostics_NeverPrintQuotesOrSourceText()
    {
        Assert.Equal(nameof(MarketQuote), Price(123).ToString());
        Assert.Equal(nameof(MarketQuoteSource), Source().ToString());
    }

    private static MarketObservation Record(MarketQuote quote)
        => MarketObservation.Record(
            Guid.NewGuid(),
            HouseholdId,
            MarketSeries.Create(MarketSeriesKind.FundNav, AssetId),
            EffectiveDate,
            quote,
            Source(),
            RecordedAt);

    private static MarketQuoteSource Source()
        => MarketQuoteSource.Create("SOURCE", "Label");

    private static MarketQuote Price(long rawE8)
        => MarketQuote.Create(MarketQuoteUnit.FundUnit, CurrencyCode.TRY, rawE8);

    private static MarketQuote Pair(long? bid, long? ask)
        => MarketQuote.Create(MarketQuoteUnit.FineGram, CurrencyCode.TRY, null, bid, ask);
}
