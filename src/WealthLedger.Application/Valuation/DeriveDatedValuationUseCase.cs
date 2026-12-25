using WealthLedger.Application.Common;
using WealthLedger.Application.Inventory;
using WealthLedger.Application.MarketReference;

namespace WealthLedger.Application.Valuation;

/// <summary>
/// Derives what the recorded holdings were worth on one date, from Posted
/// facts and manual market observations. It writes nothing.
/// </summary>
public sealed class DeriveDatedValuationUseCase
{
    private readonly IReadSnapshot _snapshot;
    private readonly IValuationReadStore _readStore;
    private readonly ValuationHoldingDerivation _holdings;
    private readonly TimeProvider _timeProvider;

    public DeriveDatedValuationUseCase(
        IReadSnapshot snapshot,
        IValuationReadStore readStore,
        IInventoryReadStore inventoryReadStore,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(inventoryReadStore);

        _snapshot = snapshot
            ?? throw new ArgumentNullException(nameof(snapshot));
        _readStore = readStore
            ?? throw new ArgumentNullException(nameof(readStore));
        _holdings = new ValuationHoldingDerivation(inventoryReadStore);
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <exception cref="ValuationException">
    /// The request is refused, or the stored inputs cannot be trusted. No
    /// partial result is given in either case.
    /// </exception>
    public async Task<DatedValuation> ExecuteAsync(
        DatedValuationQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var derivedAtUtc = _timeProvider.GetUtcNow();

        if (query.AsOf > OperatingDate.At(
                derivedAtUtc,
                _timeProvider.LocalTimeZone))
        {
            throw ValuationException.DateInFuture();
        }

        try
        {
            // The arithmetic runs after the snapshot is released.
            var inputs = await _snapshot.ReadAsync(
                token => LoadAsync(query, token),
                cancellationToken);

            return ValuationCalculator.Calculate(inputs, derivedAtUtc);
        }
        catch (OverflowException exception)
        {
            throw ValuationException.ArithmeticOverflow(exception);
        }
        catch (Exception exception) when (
            exception is InventoryPersistenceException
                or MarketObservationPersistenceException)
        {
            throw ValuationException.InputInconsistent(exception);
        }
    }

    private async Task<ValuationInputs> LoadAsync(
        DatedValuationQuery query,
        CancellationToken cancellationToken)
    {
        var scope = query.HouseholdId == Guid.Empty
            ? null
            : await _readStore.FindScopeAsync(
                query.HouseholdId,
                query.PortfolioId,
                cancellationToken);

        if (scope is null)
        {
            throw ValuationException.ScopeNotFound();
        }

        var holdings = await _holdings.DeriveAsync(
            query.HouseholdId,
            query.PortfolioId,
            query.AsOf,
            cancellationToken);

        if (holdings.Count > ValuationPolicy.MaximumLineCount)
        {
            throw ValuationException.ScopeTooLarge();
        }

        var series = holdings
            .SelectMany(
                holding => ValuationRequirement
                    .For(holding, scope.BaseCurrency)
                    .Series)
            .Distinct()
            .ToArray();

        return new ValuationInputs(
            query.HouseholdId,
            query.PortfolioId,
            query.AsOf,
            scope,
            holdings,
            series.Length == 0
                ? []
                : await _readStore.ListLatestEligibleAsync(
                    query.HouseholdId,
                    series,
                    query.AsOf,
                    cancellationToken));
    }
}
