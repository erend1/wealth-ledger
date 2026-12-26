using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.Valuation;

public interface IValuationReadStore
{
    /// <summary>
    /// Returns the household's valuation currency, or null when the household
    /// does not exist or does not own the portfolio.
    /// </summary>
    Task<ValuationScope?> FindScopeAsync(
        Guid householdId,
        Guid? portfolioId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns at most one observation per series: the one with the latest
    /// effective date on or before <paramref name="asOf"/> whose current
    /// revision still has a quote.
    /// </summary>
    /// <remarks>
    /// A withdrawn date is skipped in favor of an earlier one. Age does not
    /// matter here; the freshness rule is applied to the result.
    /// </remarks>
    Task<IReadOnlyList<MarketObservation>> ListLatestEligibleAsync(
        Guid householdId,
        IReadOnlyCollection<MarketSeries> series,
        DateOnly asOf,
        CancellationToken cancellationToken = default);
}

public sealed record ValuationScope(
    CurrencyCode BaseCurrency,
    int MinorUnitDigits);
