using System.Numerics;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.Valuation;

/// <summary>
/// Everything one valuation depends on, already read from one snapshot.
/// </summary>
internal sealed record ValuationInputs(
    Guid HouseholdId,
    Guid? PortfolioId,
    DateOnly AsOf,
    ValuationScope Scope,
    IReadOnlyList<ValuationHolding> Holdings,
    IReadOnlyList<MarketObservation> Observations);

/// <summary>
/// Marks holdings to their selected observations. It reads no store and no
/// clock, so equal inputs always give equal results.
/// </summary>
internal static class ValuationCalculator
{
    private const int MaximumMinorUnitDigits = 8;

    private static readonly BigInteger E8 = Quantity.Scale;
    private static readonly BigInteger FineWeightScale =
        E8 * Fineness.MaximumPpm;

    /// <exception cref="OverflowException">
    /// An amount, the total or a fine weight does not fit its range.
    /// </exception>
    internal static DatedValuation Calculate(
        ValuationInputs inputs,
        DateTimeOffset derivedAtUtc)
    {
        if (inputs.Scope.MinorUnitDigits is < 0 or > MaximumMinorUnitDigits)
        {
            throw ValuationException.InputInconsistent();
        }

        var requirements = inputs.Holdings
            .Select(holding => ValuationRequirement.For(
                holding,
                inputs.Scope.BaseCurrency))
            .ToArray();
        var observations = IndexObservations(inputs, requirements);
        var lines = inputs.Holdings
            .Zip(requirements, (holding, requirement) => CalculateLine(
                inputs,
                holding,
                requirement,
                observations))
            .ToArray();
        var known = lines.Where(line => line.AmountMinorUnits is not null).ToArray();
        var sum = (long)known.Aggregate(
            BigInteger.Zero,
            (current, line) => current + line.AmountMinorUnits!.Value);

        // A gold line can be worth exactly zero without a quote. That alone
        // does not make an otherwise unvalued scope partially valued.
        var completeness = known.Length == lines.Length
            ? ValuationCompleteness.Complete
            : known.Any(HasExposure)
                ? ValuationCompleteness.Partial
                : ValuationCompleteness.Unavailable;

        return new DatedValuation(
            inputs.HouseholdId,
            inputs.PortfolioId,
            inputs.AsOf,
            inputs.Scope.BaseCurrency.Value,
            inputs.Scope.MinorUnitDigits,
            derivedAtUtc,
            ValuationPolicy.MethodCode,
            ValuationPolicy.FreshnessCode,
            ValuationPolicy.MaximumFreshAgeDays,
            completeness,
            completeness == ValuationCompleteness.Complete ? sum : null,
            completeness == ValuationCompleteness.Partial ? sum : null,
            lines);
    }

    private static ValuationLine CalculateLine(
        ValuationInputs inputs,
        ValuationHolding holding,
        ValuationRequirement requirement,
        IReadOnlyDictionary<MarketSeries, MarketObservation> observations)
    {
        var issues = new List<string>();

        if (!requirement.IsSupported)
        {
            issues.Add(ValuationIssueCodes.AssetShapeUnsupported);
        }

        var price = Select(
            requirement.Price,
            ValuationIssueCodes.PriceMissing,
            ValuationIssueCodes.PriceStale);
        var fx = Select(
            requirement.Fx,
            ValuationIssueCodes.FxMissing,
            ValuationIssueCodes.FxStale);

        return new ValuationLine(
            holding.AssetId,
            holding.AssetCode,
            holding.AssetName,
            holding.AssetType,
            holding.AssetBaseUnit,
            holding.AssetBaseCurrency?.Value,
            holding.AssetIsActive,
            holding.QuantityRawE8,
            holding.FineWeightRaw is { } fineWeight
                ? (decimal)fineWeight / (decimal)FineWeightScale
                : null,
            issues.Count == 0
                ? CalculateAmount(
                    holding,
                    price?.Quote,
                    fx?.Quote,
                    inputs.Scope.MinorUnitDigits)
                : null,
            price,
            fx,
            issues,
            holding.QuantityRawE8 < 0 || holding.Exposure.Sign < 0
                ? [ValuationWarningCodes.NegativeQuantity]
                : []);

        ValuationObservation? Select(
            RequiredObservation? required,
            string missingCode,
            string staleCode)
        {
            if (required is null)
            {
                return null;
            }

            if (!observations.TryGetValue(required.Series, out var observation))
            {
                issues.Add(missingCode);
                return null;
            }

            if (observation is not { Quote: { } quote, Source: { } source }
                || quote.Currency != required.QuoteCurrency)
            {
                throw ValuationException.InputInconsistent();
            }

            var ageDays =
                inputs.AsOf.DayNumber - observation.EffectiveDate.DayNumber;
            var isStale = ageDays > ValuationPolicy.MaximumFreshAgeDays;

            if (isStale)
            {
                issues.Add(staleCode);
            }

            return new ValuationObservation(
                observation.Id,
                observation.Series,
                observation.EffectiveDate,
                ageDays,
                isStale ? ObservationFreshness.Stale : ObservationFreshness.Fresh,
                quote,
                source);
        }
    }

    // The exact product can need about 220 bits, more than Int128 holds, so
    // the whole mark stays one fraction until its only rounding.
    private static long CalculateAmount(
        ValuationHolding holding,
        MarketQuote? price,
        MarketQuote? fx,
        int minorUnitDigits)
    {
        var numerator =
            holding.Exposure * BigInteger.Pow(10, minorUnitDigits);
        var denominator =
            holding.FineWeightRaw is null ? E8 : FineWeightScale;

        // A gold holding is marked at what a buyer pays for it: the bid.
        foreach (var factor in new[] { price?.Bid ?? price?.Price, fx?.Price })
        {
            if (factor is not null)
            {
                numerator *= factor.RawE8;
                denominator *= E8;
            }
        }

        return (long)DivideRoundHalfToEven(numerator, denominator);
    }

    /// <summary>
    /// The signed, unbounded form of the shared midpoint-to-even division.
    /// </summary>
    internal static BigInteger DivideRoundHalfToEven(
        BigInteger numerator,
        BigInteger denominator)
    {
        // DivRem truncates toward zero, so rounding moves away from zero.
        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
        var comparison = (BigInteger.Abs(remainder) * 2).CompareTo(denominator);

        return comparison > 0 || (comparison == 0 && !quotient.IsEven)
            ? quotient + numerator.Sign
            : quotient;
    }

    // The store owns the selection. A result it should not have returned is
    // refused here instead of being marked against.
    private static Dictionary<MarketSeries, MarketObservation> IndexObservations(
        ValuationInputs inputs,
        IEnumerable<ValuationRequirement> requirements)
    {
        var required = requirements
            .SelectMany(requirement => requirement.Series)
            .ToHashSet();
        var result = new Dictionary<MarketSeries, MarketObservation>();

        foreach (var observation in inputs.Observations)
        {
            if (observation.HouseholdId != inputs.HouseholdId
                || observation.EffectiveDate > inputs.AsOf
                || !required.Contains(observation.Series)
                || !result.TryAdd(observation.Series, observation))
            {
                throw ValuationException.InputInconsistent();
            }
        }

        return result;
    }

    private static bool HasExposure(ValuationLine line)
        => (line.FineWeightGrams ?? line.QuantityRawE8) != 0;
}
