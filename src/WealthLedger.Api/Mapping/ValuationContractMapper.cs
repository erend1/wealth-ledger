using WealthLedger.Api.Contracts;
using WealthLedger.Application.Valuation;

namespace WealthLedger.Api.Mapping;

internal static class ValuationContractMapper
{
    internal static DatedValuationResponse ToResponse(this DatedValuation valuation)
        => new(
            valuation.HouseholdId,
            valuation.PortfolioId,
            valuation.AsOf,
            valuation.BaseCurrencyCode,
            valuation.BaseCurrencyMinorUnitDigits,
            valuation.DerivedAtUtc,
            valuation.MethodCode,
            valuation.FreshnessPolicyCode,
            valuation.MaximumFreshAgeDays,
            ToCode(valuation.Completeness),
            valuation.TotalMinorUnits,
            valuation.KnownSubtotalMinorUnits,
            valuation.Lines
                .Select(
                    line => new ValuationLineResponse(
                        line.AssetId,
                        line.AssetCode,
                        line.AssetName,
                        NavigationContractMapper.ToCode(line.AssetType),
                        NavigationContractMapper.ToCode(line.AssetBaseUnit),
                        line.AssetBaseCurrencyCode,
                        line.AssetIsActive,
                        line.QuantityRawE8,
                        OpeningBalanceContractMapper.FormatExact(line.FineWeightGrams),
                        line.AmountMinorUnits,
                        line.Price?.ToResponse(),
                        line.Fx?.ToResponse(),
                        line.IssueCodes,
                        line.WarningCodes))
                .ToArray());

    private static ValuationObservationResponse ToResponse(
        this ValuationObservation observation)
        => new(
            observation.ObservationId,
            observation.Series.ToContract(),
            observation.EffectiveDate,
            observation.AgeDays,
            ToCode(observation.Freshness),
            observation.Quote.ToContract(),
            observation.Source.ToResponse());

    private static string ToCode(ValuationCompleteness value)
        => value switch
        {
            ValuationCompleteness.Complete => "COMPLETE",
            ValuationCompleteness.Partial => "PARTIAL",
            ValuationCompleteness.Unavailable => "UNAVAILABLE",
            _ => throw Unsupported(value)
        };

    private static string ToCode(ObservationFreshness value)
        => value switch
        {
            ObservationFreshness.Fresh => "FRESH",
            ObservationFreshness.Stale => "STALE",
            _ => throw Unsupported(value)
        };

    private static ArgumentOutOfRangeException Unsupported<T>(T value)
        => new(
            nameof(value),
            value,
            "The value has no stable API code.");
}
