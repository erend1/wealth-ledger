using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Application.Valuation;

/// <summary>
/// Values a household, or one of its portfolios, on one explicit date.
/// </summary>
public sealed record DatedValuationQuery(
    Guid HouseholdId,
    DateOnly AsOf,
    Guid? PortfolioId = null);

public enum ValuationCompleteness
{
    /// <summary>Every line has an amount; an empty scope is complete.</summary>
    Complete,

    /// <summary>Some nonzero exposure has an amount and some line has none.</summary>
    Partial,

    /// <summary>No nonzero exposure has an amount and some line has none.</summary>
    Unavailable
}

public enum ObservationFreshness
{
    Fresh,
    Stale
}

/// <summary>
/// Versioned codes for the rules that produced a result. A changed rule gets a
/// new code, so two results can be compared.
/// </summary>
public static class ValuationPolicy
{
    /// <summary>
    /// Signed quantity times price times direct FX, rounded once per line to
    /// household minor units with midpoint-to-even; the total sums the lines.
    /// </summary>
    public const string MethodCode = "SIGNED_REFERENCE_MARK_V1";

    /// <summary>
    /// The latest eligible effective date, fresh through
    /// <see cref="MaximumFreshAgeDays"/> calendar days.
    /// </summary>
    public const string FreshnessCode = "CALENDAR_DAYS_7_V1";

    public const int MaximumFreshAgeDays = 7;

    public const int MaximumLineCount = 500;
}

/// <summary>
/// Stable reasons why a line has no amount.
/// </summary>
public static class ValuationIssueCodes
{
    public const string PriceMissing = "PRICE_MISSING";
    public const string PriceStale = "PRICE_STALE";
    public const string FxMissing = "FX_MISSING";
    public const string FxStale = "FX_STALE";
    public const string AssetShapeUnsupported = "ASSET_SHAPE_UNSUPPORTED";
}

/// <summary>
/// Stable notices that do not withhold an amount.
/// </summary>
public static class ValuationWarningCodes
{
    /// <summary>
    /// The dated history nets to a negative holding, for example because a
    /// disposal is dated before the acquisition it consumed.
    /// </summary>
    public const string NegativeQuantity = "NEGATIVE_QUANTITY";
}

/// <summary>
/// One derived valuation. Nothing in it is stored, and repeating it can give
/// another result after a backfill, a revision or a backdated posting.
/// </summary>
/// <param name="TotalMinorUnits">
/// The sum of all line amounts; present only when the result is complete.
/// </param>
/// <param name="KnownSubtotalMinorUnits">
/// The sum of the available line amounts; present only when the result is
/// partial, and never a substitute for the total.
/// </param>
public sealed record DatedValuation(
    Guid HouseholdId,
    Guid? PortfolioId,
    DateOnly AsOf,
    string BaseCurrencyCode,
    int BaseCurrencyMinorUnitDigits,
    DateTimeOffset DerivedAtUtc,
    string MethodCode,
    string FreshnessPolicyCode,
    int MaximumFreshAgeDays,
    ValuationCompleteness Completeness,
    long? TotalMinorUnits,
    long? KnownSubtotalMinorUnits,
    IReadOnlyList<ValuationLine> Lines)
{
    // Derived values stay out of logs and diagnostics.
    public override string ToString() => nameof(DatedValuation);
}

/// <summary>
/// The signed holding of one asset in the selected scope and its mark.
/// </summary>
/// <param name="FineWeightGrams">
/// The exact signed fine weight; present only for physical gold.
/// </param>
/// <param name="AmountMinorUnits">
/// Household base-currency minor units, or null when
/// <paramref name="IssueCodes"/> gives the reason. Zero is a genuine amount.
/// </param>
/// <param name="Price">
/// The selected price, also when it is stale. Physical gold is marked at the
/// bid; the ask is kept for inspection.
/// </param>
/// <param name="Fx">The selected direct FX rate, also when it is stale.</param>
public sealed record ValuationLine(
    Guid AssetId,
    string AssetCode,
    string AssetName,
    AssetType AssetType,
    AssetUnit AssetBaseUnit,
    string? AssetBaseCurrencyCode,
    bool AssetIsActive,
    long QuantityRawE8,
    decimal? FineWeightGrams,
    long? AmountMinorUnits,
    ValuationObservation? Price,
    ValuationObservation? Fx,
    IReadOnlyList<string> IssueCodes,
    IReadOnlyList<string> WarningCodes)
{
    public override string ToString() => nameof(ValuationLine);
}

/// <summary>
/// The market observation revision selected for one leg of a line.
/// </summary>
public sealed record ValuationObservation(
    Guid ObservationId,
    MarketSeries Series,
    DateOnly EffectiveDate,
    int AgeDays,
    ObservationFreshness Freshness,
    MarketQuote Quote,
    MarketQuoteSource Source)
{
    public override string ToString() => nameof(ValuationObservation);
}
