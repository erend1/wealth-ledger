using System.Globalization;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Navigation;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.UI.Pages.Reconcile;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>One series with its current display names.</summary>
public sealed record SeriesDisplay(
    string Token,
    string Kind,
    string Name,
    string? Code,
    bool IsInactive,
    string QuoteBasis,
    string TechnicalKindCode);

public sealed record QuoteLegDisplay(string Label, DisplayValue Value, long RawE8);

/// <param name="NoQuoteNote">
/// Says why there is no quote, or null when <paramref name="Quote"/> has one.
/// </param>
public sealed record ObservationRowDisplay(
    Guid ObservationId,
    DisplayValue EffectiveDate,
    DisplayValue RevisionKind,
    StatusBadge State,
    IReadOnlyList<QuoteLegDisplay> Quote,
    string? NoQuoteNote,
    string? SourceLabel,
    string? SourceCode,
    string? Reason,
    DisplayValue RecordedAt);

/// <summary>
/// One revision with its provenance and neighbours. A withdrawal has no quote,
/// source or capture method, and says so instead of showing a zero.
/// </summary>
public sealed record ObservationDetailDisplay(
    ObservationRowDisplay Revision,
    SeriesDisplay Series,
    DisplayValue? QuoteUnit,
    string? SourceReference,
    DisplayValue? SourceObservedAt,
    DisplayValue? CaptureMethod,
    Guid? PredecessorId,
    Guid? SuccessorId,
    bool CanReplace,
    bool CanWithdraw);

/// <summary>
/// The two commands that correct a wrong series or date, and how far the
/// correction has come.
/// </summary>
public sealed record CorrectionDisplay(
    Guid WithdrawalId,
    SeriesDisplay WithdrawnSeries,
    DisplayValue WithdrawnDate,
    Guid? RecordedId = null,
    SeriesDisplay? RecordedSeries = null,
    DisplayValue? RecordedDate = null);

/// <summary>
/// Formats market observation revisions. It never derives, converts or
/// rounds a value.
/// </summary>
public sealed class MarketObservationPresenter
{
    private readonly ValuePresenter _values;
    private readonly UiText _text;

    public MarketObservationPresenter(ValuePresenter values, UiText text)
    {
        _values = values ?? throw new ArgumentNullException(nameof(values));
        _text = text ?? throw new ArgumentNullException(nameof(text));
    }

    /// <summary>
    /// Names a series from the current masters. A name that is not loaded is
    /// shown as unavailable, never replaced by an identity.
    /// </summary>
    public SeriesDisplay PresentSeries(
        MarketSeries series,
        AssetNavigationItem? asset,
        IReadOnlyList<CurrencyNavigationItem> currencies,
        string? quoteCurrencyCode)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(currencies);

        var kind = _values.StableCode(series.Kind);
        var unavailable = _values.Unavailable(
            PresentationDiagnostics.IncompleteRecordedValue).Text;
        var (name, code) = series switch
        {
            { ForeignCurrency: { } currency } => (
                currencies.FirstOrDefault(item => item.Code == currency.Value)?.Name
                ?? currency.Value,
                currency.Value),
            { AssetId: not null } => (asset?.Name ?? unavailable, asset?.Code),
            _ => (_text["MarketObservations_GoldOption"], (string?)null)
        };

        return new SeriesDisplay(
            MarketSeriesSelection.From(series).Token,
            kind.Text,
            name,
            code,
            asset is { IsActive: false },
            MarketSeriesOptions.QuoteBasis(
                _text,
                UnitText(series),
                quoteCurrencyCode ?? unavailable),
            kind.TechnicalDetail ?? string.Empty);
    }

    public ObservationRowDisplay PresentRow(MarketObservationRevision revision)
    {
        ArgumentNullException.ThrowIfNull(revision);

        var observation = revision.Observation;

        return new ObservationRowDisplay(
            observation.Id,
            _values.BusinessDate(observation.EffectiveDate),
            _values.StableCode(observation.RevisionKind),
            PresentState(revision),
            observation.Quote is { } quote
                ? PresentQuote(observation.Series, quote)
                : [],
            NoQuoteNote(revision),
            observation.Source?.Label,
            observation.Source?.Code,
            observation.Reason,
            _values.UtcTimestamp(observation.RecordedAtUtc));
    }

    public ObservationDetailDisplay PresentDetail(
        MarketObservationRevision revision,
        SeriesDisplay series)
    {
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(series);

        var observation = revision.Observation;

        return new ObservationDetailDisplay(
            PresentRow(revision),
            series,
            observation.Quote is { } quote ? _values.StableCode(quote.Unit) : null,
            observation.Source?.Reference,
            observation.Source?.ObservedAtUtc is { } observedAt
                ? _values.UtcTimestamp(observedAt)
                : null,
            observation.CaptureMethod is { } method
                ? _values.StableCode(method)
                : null,
            observation.PredecessorId,
            revision.SuccessorId,
            revision.IsCurrent,
            revision.IsCurrent
            && observation.RevisionKind != MarketRevisionKind.Withdrawal);
    }

    /// <summary>
    /// Shows how far a two-step correction has come. The second step is shown
    /// as done only when its record is given.
    /// </summary>
    public CorrectionDisplay PresentCorrection(
        MarketObservation withdrawal,
        SeriesDisplay withdrawnSeries,
        MarketObservation? recorded = null,
        SeriesDisplay? recordedSeries = null)
    {
        ArgumentNullException.ThrowIfNull(withdrawal);

        return new CorrectionDisplay(
            withdrawal.Id,
            withdrawnSeries,
            _values.BusinessDate(withdrawal.EffectiveDate),
            recorded?.Id,
            recordedSeries,
            recorded is null
                ? null
                : _values.BusinessDate(recorded.EffectiveDate));
    }

    /// <summary>
    /// Shows each quoted amount with its currency and the unit it buys.
    /// </summary>
    public IReadOnlyList<QuoteLegDisplay> PresentQuote(
        MarketSeries series,
        MarketQuote quote,
        string bidLabelKey = "MarketObservation_BidFactLabel",
        string askLabelKey = "MarketObservation_AskFactLabel")
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(quote);

        var priceLabelKey = series.Kind == MarketSeriesKind.FxRate
            ? "MarketObservation_RateFactLabel"
            : "MarketObservation_PriceFactLabel";

        return new[]
            {
                (Key: priceLabelKey, Amount: quote.Price),
                (Key: bidLabelKey, Amount: quote.Bid),
                (Key: askLabelKey, Amount: quote.Ask)
            }
            .Where(leg => leg.Amount is not null)
            .Select(leg => new QuoteLegDisplay(
                _text[leg.Key],
                PresentPrice(leg.Amount!, series),
                leg.Amount!.RawE8))
            .ToArray();
    }

    private DisplayValue PresentPrice(UnitPrice price, MarketSeries series)
    {
        var value = _values.UnitPrice(price.RawE8, price.Currency.Value);

        if (!value.HasRecordedValue)
        {
            return value;
        }

        var text = string.Format(
            CultureInfo.InvariantCulture,
            _text["MarketObservations_PricePerUnit"],
            value.Text,
            UnitText(series));

        return value with { Text = text, AssistiveText = text };
    }

    /// <summary>
    /// What one quoted amount buys. An exchange rate names its currency,
    /// because "foreign currency unit" alone would not give the direction.
    /// </summary>
    private string UnitText(MarketSeries series)
        => series.ForeignCurrency?.Value
           ?? _values.StableCode(series.QuoteUnit).Text;

    /// <summary>
    /// Only a current withdrawal leaves its date without a value. A followed
    /// one may have been restored, so its note speaks for itself alone.
    /// </summary>
    private string? NoQuoteNote(MarketObservationRevision revision)
        => revision switch
        {
            { Observation.Quote: not null } => null,
            { IsCurrent: true } => _text["MarketObservation_NoQuoteAfterWithdrawal"],
            _ => _text["MarketObservation_SupersededWithdrawal"]
        };

    private StatusBadge PresentState(MarketObservationRevision revision)
        => revision switch
        {
            { IsCurrent: false } => new StatusBadge(
                _text["MarketObservation_StateReplaced"],
                "REPLACED",
                "stale"),
            { Observation.RevisionKind: MarketRevisionKind.Withdrawal } => new StatusBadge(
                _text["MarketObservation_StateWithdrawn"],
                "WITHDRAWN",
                "open"),
            _ => new StatusBadge(
                _text["MarketObservation_StateCurrent"],
                "CURRENT",
                "matched")
        };
}
