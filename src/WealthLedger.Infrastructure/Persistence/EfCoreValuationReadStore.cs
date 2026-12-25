using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.Valuation;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Infrastructure.Persistence;

/// <summary>
/// Reads the currency and the selected observations of one dated valuation.
/// </summary>
public sealed class EfCoreValuationReadStore : IValuationReadStore
{
    private readonly WealthLedgerDbContext _dbContext;

    public EfCoreValuationReadStore(WealthLedgerDbContext dbContext)
    {
        _dbContext = dbContext
            ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<ValuationScope?> FindScopeAsync(
        Guid householdId,
        Guid? portfolioId,
        CancellationToken cancellationToken = default)
    {
        var row = await (
                from household in _dbContext.Households.AsNoTracking()
                join currency in _dbContext.Currencies.AsNoTracking()
                    on household.BaseCurrencyCode equals currency.Code
                where household.Id == householdId
                      && (portfolioId == null
                          || _dbContext.Portfolios.Any(
                              portfolio => portfolio.Id == portfolioId
                                           && portfolio.HouseholdId == householdId))
                select new { currency.Code, currency.MinorUnitDigits })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new ValuationScope(
                new CurrencyCode(row.Code),
                row.MinorUnitDigits);
    }

    public async Task<IReadOnlyList<MarketObservation>> ListLatestEligibleAsync(
        Guid householdId,
        IReadOnlyCollection<MarketSeries> series,
        DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);

        var result = new List<MarketObservation>(series.Count);

        // One index search per series. A valuation has at most 500 lines, and
        // a grouped query would read every earlier date of every series.
        foreach (var item in series)
        {
            var seriesKey = MarketSeriesKey.From(item);
            var row = await _dbContext.MarketObservations
                .AsNoTracking()
                .Where(
                    observation => observation.HouseholdId == householdId
                                   && observation.SeriesKey == seriesKey
                                   && observation.EffectiveDate <= asOf
                                   && observation.RevisionKind
                                   != MarketRevisionKind.Withdrawal
                                   && !_dbContext.MarketObservations.Any(
                                       successor => successor.PredecessorId
                                                    == observation.Id))
                .OrderByDescending(observation => observation.EffectiveDate)
                .FirstOrDefaultAsync(cancellationToken);

            if (row is not null)
            {
                result.Add(EfCoreMarketObservationReadStore.ToObservation(row));
            }
        }

        return result;
    }
}
