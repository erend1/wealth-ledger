namespace WealthLedger.Api.Contracts;

/// <summary>
/// One derived valuation in the household base currency. Nothing in it is
/// stored.
/// </summary>
/// <remarks>
/// A COMPLETE result has only the total and a PARTIAL one only the known
/// subtotal, which never stands for the total. An UNAVAILABLE result has
/// neither.
/// </remarks>
public sealed record DatedValuationResponse(
    Guid HouseholdId,
    Guid? PortfolioId,
    DateOnly AsOf,
    string BaseCurrencyCode,
    int BaseCurrencyMinorUnitDigits,
    DateTimeOffset DerivedAtUtc,
    string MethodCode,
    string FreshnessPolicyCode,
    int MaximumFreshAgeDays,
    string CompletenessCode,
    long? TotalMinorUnits,
    long? KnownSubtotalMinorUnits,
    IReadOnlyList<ValuationLineResponse> Lines)
{
    // Derived values stay out of logs and diagnostics.
    public override string ToString() => nameof(DatedValuationResponse);
}

/// <summary>
/// The signed holding of one asset. A missing amount always comes with at
/// least one issue code; zero is a genuine amount.
/// </summary>
public sealed record ValuationLineResponse(
    Guid AssetId,
    string AssetCode,
    string AssetName,
    string AssetTypeCode,
    string AssetBaseUnitCode,
    string? AssetBaseCurrencyCode,
    bool AssetIsActive,
    long QuantityRawE8,
    string? FineWeightGramsExact,
    long? AmountMinorUnits,
    ValuationObservationResponse? Price,
    ValuationObservationResponse? Fx,
    IReadOnlyList<string> IssueCodes,
    IReadOnlyList<string> WarningCodes)
{
    public override string ToString() => nameof(ValuationLineResponse);
}

/// <summary>
/// The observation selected for one leg of a line, also when it is stale.
/// </summary>
public sealed record ValuationObservationResponse(
    Guid ObservationId,
    MarketSeriesContract Series,
    DateOnly EffectiveDate,
    int AgeDays,
    string FreshnessCode,
    MarketQuoteContract Quote,
    MarketQuoteSourceResponse Source)
{
    public override string ToString() => nameof(ValuationObservationResponse);
}
