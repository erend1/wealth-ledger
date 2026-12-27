using WealthLedger.Application.Valuation;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.UI.Pages.Reconcile;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// One dated valuation. A total and a known subtotal are separate on purpose
/// and never both present.
/// </summary>
public sealed record ValuationDisplay(
    string ScopeName,
    DisplayValue AsOf,
    StatusBadge Completeness,
    DisplayValue? Total,
    DisplayValue? KnownSubtotal,
    string? SubtotalNotice,
    bool IsEmpty,
    bool HasNegativeQuantity,
    DisplayValue DerivedAt,
    string MethodCode,
    string FreshnessCode,
    IReadOnlyList<ValuationLineDisplay> Lines);

/// <param name="Amount">
/// The mark, or null when <paramref name="Issues"/> says why there is none.
/// </param>
/// <param name="AmountNote">
/// Explains an amount that a reader could mistake for a gap.
/// </param>
public sealed record ValuationLineDisplay(
    Guid AssetId,
    string AssetName,
    string AssetCode,
    DisplayValue AssetType,
    bool IsInactive,
    DisplayValue Quantity,
    string? FineWeight,
    DisplayValue? Amount,
    string? AmountNote,
    IReadOnlyList<ValuationIssueDisplay> Issues,
    string? Warning,
    ObservationUseDisplay? Price,
    ObservationUseDisplay? Fx,
    long QuantityRawE8,
    long? AmountMinorUnits);

/// <param name="RecordSeriesToken">
/// The series whose observation would resolve the issue, or null when no
/// observation can.
/// </param>
public sealed record ValuationIssueDisplay(
    string Text,
    string Code,
    string? RecordSeriesToken);

/// <summary>
/// The observation found for one leg of a line. It counts as used only when the
/// line has an amount.
/// </summary>
public sealed record ObservationUseDisplay(
    Guid ObservationId,
    string Heading,
    IReadOnlyList<QuoteLegDisplay> Quote,
    DisplayValue EffectiveDate,
    string Age,
    StatusBadge Freshness,
    string SourceLabel,
    string SourceCode);

/// <summary>
/// Formats a derived valuation. It never adds, converts or rounds a value,
/// and every state it shows comes from an Application code.
/// </summary>
public sealed class ValuationPresenter
{
    private readonly ValuePresenter _values;
    private readonly InventoryPresenter _inventory;
    private readonly MarketObservationPresenter _observations;
    private readonly UiText _text;
    private readonly PresentationCulture _presentationCulture;

    public ValuationPresenter(
        ValuePresenter values,
        InventoryPresenter inventory,
        MarketObservationPresenter observations,
        UiText text,
        PresentationCulture presentationCulture)
    {
        _values = values ?? throw new ArgumentNullException(nameof(values));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _observations = observations
            ?? throw new ArgumentNullException(nameof(observations));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _presentationCulture = presentationCulture
            ?? throw new ArgumentNullException(nameof(presentationCulture));
    }

    /// <param name="portfolioName">
    /// The chosen portfolio's current name, or null when it is not loaded.
    /// </param>
    public ValuationDisplay Present(DatedValuation valuation, string? portfolioName)
    {
        ArgumentNullException.ThrowIfNull(valuation);

        var lines = valuation.Lines
            .Select(line => PresentLine(line, valuation))
            .ToArray();
        var completeness = _values.StableCode(valuation.Completeness);

        return new ValuationDisplay(
            valuation.PortfolioId is null
                ? _text["Valuation_WholeHousehold"]
                : portfolioName ?? _text["Scope_UnlistedSelection"],
            _values.BusinessDate(valuation.AsOf),
            new StatusBadge(
                completeness.Text,
                completeness.TechnicalDetail ?? string.Empty,
                valuation.Completeness switch
                {
                    ValuationCompleteness.Complete => "matched",
                    ValuationCompleteness.Partial => "open",
                    _ => "out-of-tolerance"
                }),
            Money(valuation.TotalMinorUnits, valuation),
            Money(valuation.KnownSubtotalMinorUnits, valuation),
            valuation.KnownSubtotalMinorUnits is null
                ? null
                : Format(
                    "Valuation_SubtotalNotice",
                    lines.Count(line => line.Amount is not null),
                    lines.Length),
            lines.Length == 0,
            lines.Any(line => line.Warning is not null),
            _values.UtcTimestamp(valuation.DerivedAtUtc),
            valuation.MethodCode,
            valuation.FreshnessPolicyCode,
            lines);
    }

    private ValuationLineDisplay PresentLine(
        ValuationLine line,
        DatedValuation valuation)
    {
        var isValued = line.AmountMinorUnits is not null;

        return new(
            line.AssetId,
            line.AssetName,
            line.AssetCode,
            _values.StableCode(line.AssetType),
            !line.AssetIsActive,
            _values.Quantity(
                line.QuantityRawE8,
                line.AssetBaseUnit,
                QuantitySign.Absolute),
            line.FineWeightGrams is { } grams
                ? _inventory.FineWeight(grams)
                : null,
            Money(line.AmountMinorUnits, valuation),
            AmountNote(line),
            line.IssueCodes
                .Select(code => new ValuationIssueDisplay(
                    _values.ValuationIssue(code).Text,
                    code,
                    RecordSeries(line, code)?.Token))
                .ToArray(),
            line.WarningCodes.Count == 0
                ? null
                : string.Join(
                    " ",
                    line.WarningCodes.Select(code => _values.ValuationWarning(code).Text)),
            PresentUse(
                line.Price,
                isValued ? "Valuation_PriceHeading" : "Valuation_PriceFoundHeading",
                isValued),
            PresentUse(
                line.Fx,
                isValued ? "Valuation_FxHeading" : "Valuation_FxFoundHeading",
                isValued),
            line.QuantityRawE8,
            line.AmountMinorUnits);
    }

    private DisplayValue? Money(long? minorUnits, DatedValuation valuation)
        => minorUnits is long amount
            ? _values.Money(
                amount,
                valuation.BaseCurrencyCode,
                valuation.BaseCurrencyMinorUnitDigits)
            : null;

    /// <summary>
    /// A zero and an amount without a quote are both complete results, so
    /// each says so. A missing amount never gets one of these notes.
    /// </summary>
    private string? AmountNote(ValuationLine line)
        => line switch
        {
            { AmountMinorUnits: null } => null,
            { AmountMinorUnits: 0 } => _text["Valuation_GenuineZeroNote"],
            { AssetType: AssetType.Cash or AssetType.Currency, Fx: null } =>
                _text["Valuation_BaseCashNote"],
            _ => null
        };

    private ObservationUseDisplay? PresentUse(
        ValuationObservation? use,
        string headingKey,
        bool isValued)
    {
        if (use is null)
        {
            return null;
        }

        var freshness = _values.StableCode(use.Freshness);

        return new ObservationUseDisplay(
            use.ObservationId,
            _text[headingKey],
            _observations.PresentQuote(
                use.Series,
                use.Quote,
                isValued ? "Valuation_BidUsedLabel" : "MarketObservation_BidFactLabel",
                "Valuation_AskInfoLabel"),
            _values.BusinessDate(use.EffectiveDate),
            use.AgeDays == 0
                ? _text["Valuation_AgeToday"]
                : Format("Valuation_AgeDays", use.AgeDays),
            new StatusBadge(
                freshness.Text,
                freshness.TechnicalDetail ?? string.Empty,
                use.Freshness == ObservationFreshness.Fresh ? "matched" : "stale"),
            use.Source.Label,
            use.Source.Code);
    }

    private static MarketSeriesSelection? RecordSeries(ValuationLine line, string issueCode)
    {
        MarketSeries? series = issueCode switch
        {
            ValuationIssueCodes.PriceMissing or ValuationIssueCodes.PriceStale =>
                line.AssetType switch
                {
                    AssetType.Fund => MarketSeries.Create(MarketSeriesKind.FundNav, line.AssetId),
                    AssetType.Equity => MarketSeries.Create(MarketSeriesKind.EquityClose, line.AssetId),
                    AssetType.PhysicalGold => MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk),
                    _ => null
                },
            ValuationIssueCodes.FxMissing or ValuationIssueCodes.FxStale
                when line.AssetBaseCurrencyCode is { } currency =>
                MarketSeries.Create(
                    MarketSeriesKind.FxRate,
                    foreignCurrency: new CurrencyCode(currency)),
            _ => null
        };

        return series is null ? null : MarketSeriesSelection.From(series);
    }

    private string Format(string key, params object[] arguments)
        => string.Format(_presentationCulture.Culture, _text[key], arguments);
}
