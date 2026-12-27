using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Valuation;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.UI.Pages.Assets;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Tests.Assets;

public sealed class MarketObservationPresentationTests
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 9, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly PresentationCulture Culture = PresentationCulture.CreateDefault();
    private static readonly UiText Text = new(Culture);
    private static readonly MarketObservationPresenter Presenter =
        new(new ValuePresenter(Culture), Text);

    [Fact]
    public void Present_DistinguishesCurrentReplacedAndWithdrawn()
    {
        var initial = Record(3_450_000_000);
        var withdrawal = initial.Withdraw(Guid.NewGuid(), "Synthetic withdrawal.", RecordedAt);

        var current = Detail(new MarketObservationRevision(initial, SuccessorId: null));
        var replaced = Detail(new MarketObservationRevision(initial, withdrawal.Id));
        var withdrawn = Detail(new MarketObservationRevision(withdrawal, SuccessorId: null));

        Assert.Equal(
            [("Geçerli", "matched"), ("Yerini yeni kayıt aldı", "stale"), ("Geri çekildi", "open")],
            new[] { current, replaced, withdrawn }
                .Select(detail => (detail.Revision.State.Text, detail.Revision.State.Modifier)));
        Assert.Equal((true, true), (current.CanReplace, current.CanWithdraw));
        Assert.Equal((false, false), (replaced.CanReplace, replaced.CanWithdraw));
        Assert.Equal((true, false), (withdrawn.CanReplace, withdrawn.CanWithdraw));
        Assert.Equal((withdrawal.Id, initial.Id), (replaced.SuccessorId, withdrawn.PredecessorId));
    }

    [Fact]
    public void Present_AWithdrawalHasNoQuoteSourceOrZero()
    {
        var withdrawal = Record(3_450_000_000)
            .Withdraw(Guid.NewGuid(), "Synthetic withdrawal.", RecordedAt);

        var detail = Detail(new MarketObservationRevision(withdrawal, SuccessorId: null));

        Assert.Empty(detail.Revision.Quote);
        Assert.Null(detail.Revision.SourceLabel);
        Assert.Null(detail.Revision.SourceCode);
        Assert.Null(detail.QuoteUnit);
        Assert.Null(detail.CaptureMethod);
        Assert.Equal("Synthetic withdrawal.", detail.Revision.Reason);
        Assert.Equal("Geri çekme", detail.Revision.RevisionKind.Text);
    }

    [Fact]
    public void Present_OnlyACurrentWithdrawalSaysThatTheDateHasNoValue()
    {
        var initial = Record(3_450_000_000);
        var withdrawal = initial.Withdraw(Guid.NewGuid(), "Synthetic withdrawal.", RecordedAt);

        Assert.Null(Note(initial, withdrawal.Id));
        Assert.Equal("Bu tarih için geçerli değer yok; kayıt geri çekildi.", Note(withdrawal, successorId: null));
        Assert.Equal("Bu kayıt bir geri çekmedir; değer içermez.", Note(withdrawal, Guid.NewGuid()));

        static string? Note(MarketObservation observation, Guid? successorId)
            => Presenter.PresentRow(new MarketObservationRevision(observation, successorId)).NoQuoteNote;
    }

    [Fact]
    public void Present_KeepsAllEightDecimalsWithTheUnitAndDirection()
    {
        var rate = Presenter.PresentRow(
            new MarketObservationRevision(Record(3_450_000_001), SuccessorId: null));
        var fund = MarketSeries.Create(MarketSeriesKind.FundNav, Guid.NewGuid());
        var gold = MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk);

        Assert.Equal(
            [("Kur", "34,50000001 TRY / USD", 3_450_000_001L)],
            rate.Quote.Select(leg => (leg.Label, leg.Value.Text, leg.RawE8)));
        Assert.Equal(
            [("Fiyat", "0,00000001 TRY / fon birimi")],
            Presenter.PresentQuote(
                    fund,
                    MarketQuote.Create(MarketQuoteUnit.FundUnit, CurrencyCode.TRY, priceRawE8: 1))
                .Select(leg => (leg.Label, leg.Value.Text)));
        Assert.Equal(
            [("Alış", "5.000 TRY / gram saf altın"), ("Satış", "5.100 TRY / gram saf altın")],
            Presenter.PresentQuote(
                    gold,
                    MarketQuote.Create(
                        MarketQuoteUnit.FineGram,
                        CurrencyCode.TRY,
                        bidRawE8: 500_000_000_000,
                        askRawE8: 510_000_000_000))
                .Select(leg => (leg.Label, leg.Value.Text)));
    }

    [Fact]
    public void Present_LeavesAnUnrecordedReferenceAndInstantAbsent()
    {
        var detail = Detail(new MarketObservationRevision(Record(1), SuccessorId: null));

        Assert.Null(detail.SourceReference);
        Assert.Null(detail.SourceObservedAt);
        Assert.Equal("Elle giriş", detail.CaptureMethod!.Text);
    }

    [Fact]
    public void PresentSeries_NeverShowsAnIdentityForAMissingName()
    {
        var assetId = Guid.NewGuid();

        var display = Presenter.PresentSeries(
            MarketSeries.Create(MarketSeriesKind.EquityClose, assetId),
            asset: null,
            currencies: [],
            quoteCurrencyCode: null);

        Assert.Equal("Görüntülenemiyor", display.Name);
        Assert.Equal("1 pay = ? Görüntülenemiyor", display.QuoteBasis);
        Assert.Equal($"EQUITY_CLOSE:{assetId:D}", display.Token);
    }

    [Fact]
    public void EveryErrorCode_HasATurkishMessageAndItsApiStatus()
    {
        foreach (var code in typeof(MarketObservationErrorCodes)
                     .GetFields()
                     .Concat(typeof(ValuationErrorCodes).GetFields())
                     .Select(field => (string)field.GetRawConstantValue()!))
        {
            Assert.False(string.IsNullOrWhiteSpace(Text[MarketReferenceErrorText.ResourceKey(code)]));
        }

        Assert.Equal(
            [404, 409, 422],
            new[]
            {
                MarketObservationErrorCategory.NotFound,
                MarketObservationErrorCategory.Conflict,
                MarketObservationErrorCategory.Validation
            }.Select(MarketReferenceErrorText.StatusCode));
        Assert.Equal(
            [404, 422, 409],
            new[]
            {
                ValuationErrorCategory.NotFound,
                ValuationErrorCategory.Validation,
                ValuationErrorCategory.Unavailable
            }.Select(MarketReferenceErrorText.StatusCode));
    }

    private static ObservationDetailDisplay Detail(MarketObservationRevision revision)
        => Presenter.PresentDetail(
            revision,
            Presenter.PresentSeries(revision.Observation.Series, null, [], "TRY"));

    private static MarketObservation Record(long rateRawE8)
        => MarketObservation.Record(
            Guid.NewGuid(),
            Guid.NewGuid(),
            MarketSeries.Create(MarketSeriesKind.FxRate, foreignCurrency: new CurrencyCode("USD")),
            new DateOnly(2026, 9, 18),
            MarketQuote.Create(MarketQuoteUnit.ForeignCurrencyUnit, CurrencyCode.TRY, priceRawE8: rateRawE8),
            MarketQuoteSource.Create("SYN-SOURCE_1", "Synthetic bulletin"),
            RecordedAt);
}
