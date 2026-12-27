using WealthLedger.Application.Valuation;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.UI.Pages.Assets;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Tests.Assets;

public sealed class ValuationPresentationTests
{
    private const long Unit = 100_000_000;
    private static readonly DateOnly AsOf = new(2026, 9, 18);
    private static readonly Guid AssetId = Guid.NewGuid();
    private static readonly ValuationPresenter Presenter = CreatePresenter();

    [Fact]
    public void Present_Complete_HasATotalOnly()
    {
        var result = Present(ValuationCompleteness.Complete, total: 1_512_50, lines: [Cash(1_250_00)]);

        Assert.Equal(("Tam", "matched"), (result.Completeness.Text, result.Completeness.Modifier));
        Assert.Equal("1.512,50 TRY", result.Total!.Text);
        Assert.Null(result.KnownSubtotal);
        Assert.Null(result.SubtotalNotice);
        Assert.False(result.IsEmpty);
        Assert.Equal("Tüm hane", result.ScopeName);
    }

    [Fact]
    public void Present_CompleteEmpty_IsARealZero()
    {
        var result = Present(ValuationCompleteness.Complete, total: 0);

        Assert.True(result.IsEmpty);
        Assert.Equal(("0,00 TRY", DisplayState.Zero), (result.Total!.Text, result.Total.State));
    }

    [Fact]
    public void Present_Partial_HasASubtotalAndNoTotal()
    {
        var result = Present(
            ValuationCompleteness.Partial,
            subtotal: 1_250_00,
            lines: [Cash(1_250_00), Fund(null, issues: ValuationIssueCodes.PriceMissing)]);

        Assert.Equal(("Kısmi", "open"), (result.Completeness.Text, result.Completeness.Modifier));
        Assert.Null(result.Total);
        Assert.Equal("1.250,00 TRY", result.KnownSubtotal!.Text);
        Assert.Equal(
            "2 satırın yalnızca 1 tanesi değerlenebildi. Bu sayı toplam değer değildir.",
            result.SubtotalNotice);
    }

    [Fact]
    public void Present_Unavailable_HasNeitherSumAndKeepsAZeroGoldLine()
    {
        var result = Present(
            ValuationCompleteness.Unavailable,
            lines:
            [
                Gold(0, fineWeight: 0m),
                Fund(null, issues: ValuationIssueCodes.PriceMissing)
            ]);

        Assert.Equal(
            ("Değerlenemedi", "out-of-tolerance"),
            (result.Completeness.Text, result.Completeness.Modifier));
        Assert.Null(result.Total);
        Assert.Null(result.KnownSubtotal);
        Assert.Equal(
            ("0,00 TRY", "Hesaplanan değer gerçekten sıfır; eksik değil."),
            (result.Lines[0].Amount!.Text, result.Lines[0].AmountNote));
        Assert.Null(result.Lines[1].Amount);
        Assert.Null(result.Lines[1].AmountNote);
    }

    [Fact]
    public void Present_ShowsBothMissingLegsInOrderWithTheirOwnRecordLinks()
    {
        var line = Line(Equity(
            null,
            issues: [ValuationIssueCodes.PriceMissing, ValuationIssueCodes.FxMissing]));

        Assert.Equal(
            [
                ("Bu tarihte veya öncesinde kayıtlı fiyat yok", $"EQUITY_CLOSE:{AssetId:D}"),
                ("Bu tarihte veya öncesinde kayıtlı kur yok", "FX_RATE:USD")
            ],
            line.Issues.Select(issue => (issue.Text, issue.RecordSeriesToken)));
        Assert.Null(line.Amount);
        Assert.Null(line.Price);
        Assert.Null(line.Fx);
    }

    [Fact]
    public void Present_AStaleRateStaysVisibleBesideAFreshPriceWithoutAnAmount()
    {
        var line = Line(Equity(
            null,
            price: Use(EquityClose, 10 * Unit, ageDays: 7),
            fx: Use(DollarRate, 34_50000000, ageDays: 8),
            issues: ValuationIssueCodes.FxStale));

        Assert.Null(line.Amount);
        Assert.Equal(("Bulunan fiyat", "Bulunan kur"), (line.Price!.Heading, line.Fx!.Heading));
        Assert.Equal(
            ("10 USD / pay", "7 gün", "Güncel", "matched"),
            (line.Price!.Quote[0].Value.Text, line.Price.Age, line.Price.Freshness.Text, line.Price.Freshness.Modifier));
        Assert.Equal(
            ("34,5 TRY / USD", "8 gün", "Eskimiş", "stale"),
            (line.Fx!.Quote[0].Value.Text, line.Fx.Age, line.Fx.Freshness.Text, line.Fx.Freshness.Modifier));
        Assert.Equal("10.09.2026", line.Fx.EffectiveDate.Text);
        Assert.Equal(
            ("Kur 7 günden eski; değerlemede kullanılmadı", "FX_RATE:USD"),
            (line.Issues[0].Text, line.Issues[0].RecordSeriesToken));
    }

    [Fact]
    public void Present_AStaleGoldQuoteIsNeverCalledUsed()
    {
        var line = Line(Gold(null, fineWeight: 18.32m) with
        {
            Price = GoldQuote(ageDays: 8),
            IssueCodes = [ValuationIssueCodes.PriceStale]
        });

        Assert.Equal("Bulunan fiyat", line.Price!.Heading);
        Assert.Equal(
            ["Alış", "Satış (yalnızca bilgi)"],
            line.Price.Quote.Select(leg => leg.Label));
        Assert.Equal("Fiyat 7 günden eski; değerlemede kullanılmadı", line.Issues[0].Text);
    }

    [Fact]
    public void Present_AValuedLineCallsBothLegsUsed()
    {
        var line = Line(Equity(
            345_00,
            price: Use(EquityClose, 10 * Unit, ageDays: 1),
            fx: Use(DollarRate, 34_50000000, ageDays: 0)));

        Assert.Equal(("Kullanılan fiyat", "Kullanılan kur"), (line.Price!.Heading, line.Fx!.Heading));
    }

    [Fact]
    public void StaleTexts_NameTheAcceptedThreshold()
    {
        var values = new ValuePresenter(PresentationCulture.CreateDefault());

        foreach (var code in new[] { ValuationIssueCodes.PriceStale, ValuationIssueCodes.FxStale })
        {
            Assert.Contains(
                $"{ValuationPolicy.MaximumFreshAgeDays} günden eski",
                values.ValuationIssue(code).Text);
        }
    }

    [Fact]
    public void Present_AnUnsupportedShapeOffersNoRecordLink()
    {
        var line = Line(Asset(
            AssetType.Land, AssetUnit.LandParcel, "TRY", null, issues: ValuationIssueCodes.AssetShapeUnsupported));

        Assert.Equal(
            "Bu varlık türü veya birimi değerleme tarafından desteklenmiyor",
            Assert.Single(line.Issues).Text);
        Assert.Null(line.Issues[0].RecordSeriesToken);
        Assert.Null(line.Amount);
        Assert.Null(line.AmountNote);
    }

    [Fact]
    public void Present_NegativeLinesKeepTheirSignsAndWarn()
    {
        var result = Present(
            ValuationCompleteness.Complete,
            total: -100_00,
            lines: Cash(-100_00) with
            {
                QuantityRawE8 = -100 * Unit,
                WarningCodes = [ValuationWarningCodes.NegativeQuantity]
            });

        Assert.True(result.HasNegativeQuantity);
        Assert.Equal("-100,00 TRY", result.Total!.Text);
        Assert.Equal(
            ("-100 para birimi", "-100,00 TRY"),
            (result.Lines[0].Quantity.Text, result.Lines[0].Amount!.Text));
        Assert.Equal("Tarihli geçmiş negatif miktara ulaşıyor", result.Lines[0].Warning);
    }

    [Fact]
    public void Present_ANegativeFineWeightWarnsWithoutANegativeGrossWeight()
    {
        var result = Present(
            ValuationCompleteness.Complete,
            total: -5_000_00,
            lines: Gold(-5_000_00, fineWeight: -1m) with
            {
                QuantityRawE8 = 0,
                WarningCodes = [ValuationWarningCodes.NegativeQuantity]
            });

        Assert.True(result.HasNegativeQuantity);
        Assert.Equal(
            ("0 gram", "-1 gram saf altın"),
            (result.Lines[0].Quantity.Text, result.Lines[0].FineWeight));
        Assert.NotNull(result.Lines[0].Warning);
    }

    [Fact]
    public void Present_GoldShowsExactFineWeightTheUsedBidAndTheAskAsInformation()
    {
        var line = Line(Gold(91_600_00, fineWeight: 18.32m) with
        {
            Price = GoldQuote(ageDays: 0)
        });

        Assert.Equal(("20 gram", "18,32 gram saf altın"), (line.Quantity.Text, line.FineWeight));
        Assert.Equal(
            [
                ("Alış (değerlemede kullanıldı)", "5.000 TRY / gram saf altın"),
                ("Satış (yalnızca bilgi)", "5.100 TRY / gram saf altın")
            ],
            line.Price!.Quote.Select(leg => (leg.Label, leg.Value.Text)));
        Assert.Equal("Aynı gün", line.Price.Age);
    }

    [Theory]
    [InlineData(0, "123.456 TRY")]
    [InlineData(2, "1.234,56 TRY")]
    [InlineData(8, "0,00123456 TRY")]
    public void Present_UsesTheCurrencyMinorUnitDigits(int digits, string expected)
    {
        var result = Presenter.Present(
            Valuation(ValuationCompleteness.Complete, 123_456, null, Cash(123_456)) with
            {
                BaseCurrencyMinorUnitDigits = digits
            },
            portfolioName: null);

        Assert.Equal((expected, expected), (result.Total!.Text, result.Lines[0].Amount!.Text));
    }

    [Fact]
    public void Present_OnlyBaseCashSaysThatNoQuoteIsNeeded()
    {
        const string note = "Ana para biriminde nakit; fiyat veya kur gerekmez.";

        Assert.Equal(note, Line(Cash(1_00)).AmountNote);
        Assert.Null(Line(Asset(
            AssetType.Currency, AssetUnit.CurrencyUnit, "USD", 34_50, fx: Use(DollarRate, 34_50000000, 1))).AmountNote);
        Assert.Null(Line(Asset(
            AssetType.Currency, AssetUnit.CurrencyUnit, "USD", null, issues: ValuationIssueCodes.FxMissing)).AmountNote);
        Assert.Null(Line(Fund(null, issues: ValuationIssueCodes.PriceMissing)).AmountNote);
    }

    [Fact]
    public void Present_NeverShowsAnUnlistedPortfolioAsTheWholeHousehold()
    {
        var valuation = Valuation(ValuationCompleteness.Complete, 0, null) with { PortfolioId = Guid.NewGuid() };

        Assert.Equal(
            "Seçili kapsam (listede gösterilmiyor)",
            Presenter.Present(valuation, portfolioName: null).ScopeName);
        Assert.Equal("Synthetic Portfolio", Presenter.Present(valuation, "Synthetic Portfolio").ScopeName);
    }

    private static MarketSeries EquityClose => MarketSeries.Create(MarketSeriesKind.EquityClose, AssetId);

    private static MarketSeries DollarRate
        => MarketSeries.Create(MarketSeriesKind.FxRate, foreignCurrency: new CurrencyCode("USD"));

    private static ValuationLine Cash(long? amount)
        => Asset(AssetType.Cash, AssetUnit.CurrencyUnit, "TRY", amount);

    private static ValuationLine Fund(long? amount, params string[] issues)
        => Asset(AssetType.Fund, AssetUnit.FundUnit, "TRY", amount, issues: issues);

    private static ValuationLine Equity(
        long? amount,
        ValuationObservation? price = null,
        ValuationObservation? fx = null,
        params string[] issues)
        => Asset(AssetType.Equity, AssetUnit.Share, "USD", amount, price, fx, issues);

    private static ValuationLine Gold(long? amount, decimal fineWeight)
        => Asset(AssetType.PhysicalGold, AssetUnit.GrossGram, "TRY", amount) with
        {
            QuantityRawE8 = 20 * Unit,
            FineWeightGrams = fineWeight
        };

    private static ValuationObservation GoldQuote(int ageDays)
        => Use(
            MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk),
            MarketQuote.Create(
                MarketQuoteUnit.FineGram,
                CurrencyCode.TRY,
                bidRawE8: 5_000 * Unit,
                askRawE8: 5_100 * Unit),
            ageDays);

    private static ValuationLine Asset(
        AssetType type,
        AssetUnit unit,
        string? currency,
        long? amount,
        ValuationObservation? price = null,
        ValuationObservation? fx = null,
        params string[] issues)
        => new(
            AssetId,
            "SYNTHETIC",
            "Synthetic asset",
            type,
            unit,
            currency,
            AssetIsActive: true,
            Unit,
            FineWeightGrams: null,
            amount,
            price,
            fx,
            issues,
            WarningCodes: []);

    private static ValuationObservation Use(MarketSeries series, long price, int ageDays)
        => Use(
            series,
            MarketQuote.Create(
                series.QuoteUnit,
                new CurrencyCode(series.Kind == MarketSeriesKind.EquityClose ? "USD" : "TRY"),
                priceRawE8: price),
            ageDays);

    private static ValuationObservation Use(MarketSeries series, MarketQuote quote, int ageDays)
        => new(
            Guid.NewGuid(),
            series,
            AsOf.AddDays(-ageDays),
            ageDays,
            ageDays > ValuationPolicy.MaximumFreshAgeDays
                ? ObservationFreshness.Stale
                : ObservationFreshness.Fresh,
            quote,
            MarketQuoteSource.Create("SYN-SOURCE_1", "Synthetic bulletin"));

    private static ValuationLineDisplay Line(ValuationLine line)
        => Assert.Single(Present(ValuationCompleteness.Complete, total: 0, lines: line).Lines);

    private static ValuationDisplay Present(
        ValuationCompleteness completeness,
        long? total = null,
        long? subtotal = null,
        params ValuationLine[] lines)
        => Presenter.Present(
            Valuation(completeness, total, subtotal, lines),
            portfolioName: null);

    private static DatedValuation Valuation(
        ValuationCompleteness completeness,
        long? total,
        long? subtotal,
        params ValuationLine[] lines)
        => new(
            Guid.NewGuid(),
            PortfolioId: null,
            AsOf,
            "TRY",
            2,
            DateTimeOffset.UnixEpoch,
            ValuationPolicy.MethodCode,
            ValuationPolicy.FreshnessCode,
            ValuationPolicy.MaximumFreshAgeDays,
            completeness,
            total,
            subtotal,
            lines);

    private static ValuationPresenter CreatePresenter()
    {
        var culture = PresentationCulture.CreateDefault();
        var values = new ValuePresenter(culture);
        var text = new UiText(culture);

        return new ValuationPresenter(
            values,
            new InventoryPresenter(values, text, culture),
            new MarketObservationPresenter(values, text),
            text,
            culture);
    }
}
