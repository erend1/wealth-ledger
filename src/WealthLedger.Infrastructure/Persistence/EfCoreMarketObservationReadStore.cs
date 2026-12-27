using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.Infrastructure.Persistence.Mapping;
using WealthLedger.Infrastructure.Persistence.Rows;

namespace WealthLedger.Infrastructure.Persistence;

/// <summary>
/// Household-scoped market observation reads. A stored revision that breaks
/// the Domain shape fails closed.
/// </summary>
public sealed class EfCoreMarketObservationReadStore : IMarketObservationReadStore
{
    private readonly WealthLedgerDbContext _dbContext;

    public EfCoreMarketObservationReadStore(WealthLedgerDbContext dbContext)
    {
        _dbContext = dbContext
            ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<MarketSeriesReferences> FindSeriesReferencesAsync(
        Guid householdId,
        MarketSeries series,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);

        var baseCurrency = await _dbContext.Households
            .AsNoTracking()
            .Where(row => row.Id == householdId)
            .Select(row => row.BaseCurrencyCode)
            .SingleOrDefaultAsync(cancellationToken);

        var asset = series.AssetId is Guid assetId
            ? await _dbContext.Assets
                .AsNoTracking()
                .Where(row => row.Id == assetId)
                .Select(row => new
                {
                    row.Id,
                    row.Type,
                    row.BaseUnit,
                    row.BaseCurrencyCode
                })
                .SingleOrDefaultAsync(cancellationToken)
            : null;

        var foreignCurrency = series.ForeignCurrency?.Value;

        return new MarketSeriesReferences(
            ToCurrency(baseCurrency),
            asset is null
                ? null
                : new MarketAssetReference(
                    asset.Id,
                    asset.Type,
                    asset.BaseUnit,
                    ToCurrency(asset.BaseCurrencyCode)),
            foreignCurrency is not null
            && await _dbContext.Currencies
                .AsNoTracking()
                .AnyAsync(row => row.Code == foreignCurrency, cancellationToken));
    }

    public async Task<MarketObservationRevision?> FindAsync(
        Guid householdId,
        Guid observationId,
        CancellationToken cancellationToken = default)
    {
        var stored = await _dbContext.MarketObservations
            .AsNoTracking()
            .Where(row => row.HouseholdId == householdId && row.Id == observationId)
            .Select(WithSuccessor())
            .SingleOrDefaultAsync(cancellationToken);

        return stored is null ? null : ToRevision(stored);
    }

    public async Task<IReadOnlyList<MarketObservationRevision>> ListHistoryAsync(
        Guid householdId,
        MarketSeries series,
        int take,
        MarketObservationCursorKey? after,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);

        var seriesKey = MarketSeriesKey.From(series);
        var rows = _dbContext.MarketObservations
            .AsNoTracking()
            .Where(row => row.HouseholdId == householdId && row.SeriesKey == seriesKey);

        if (after is not null)
        {
            var afterRecordedAtUtc = after.RecordedAtUtc.UtcDateTime;

            // The leading range keeps a deep page an index search; the rest
            // breaks ties inside the cursor's own date.
            rows = rows.Where(
                row => row.EffectiveDate <= after.EffectiveDate
                    && (row.EffectiveDate < after.EffectiveDate
                        || row.RecordedAtUtc < afterRecordedAtUtc
                        || (row.RecordedAtUtc == afterRecordedAtUtc
                            && row.Id.CompareTo(after.ObservationId) < 0)));
        }

        var stored = await rows
            .OrderByDescending(row => row.EffectiveDate)
            .ThenByDescending(row => row.RecordedAtUtc)
            .ThenByDescending(row => row.Id)
            .Take(take)
            .Select(WithSuccessor())
            .ToListAsync(cancellationToken);

        return stored.Select(ToRevision).ToArray();
    }

    private Expression<Func<MarketObservationRow, StoredRevision>> WithSuccessor()
        => row => new StoredRevision(
            row,
            _dbContext.MarketObservations
                .Where(successor => successor.PredecessorId == row.Id)
                .Select(successor => (Guid?)successor.Id)
                .FirstOrDefault());

    private static MarketObservationRevision ToRevision(StoredRevision stored)
        => new(ToObservation(stored.Row), stored.SuccessorId);

    /// <summary>
    /// Rebuilds a stored revision, or fails closed when it breaks the Domain
    /// shape.
    /// </summary>
    internal static MarketObservation ToObservation(MarketObservationRow row)
    {
        try
        {
            return MarketObservation.Restore(
                row.Id,
                row.HouseholdId,
                MarketSeries.Create(
                    row.SeriesKind,
                    row.AssetId,
                    ToCurrency(row.ForeignCurrencyCode)),
                row.EffectiveDate,
                row.RevisionKind,
                row.PredecessorId,
                row.Reason,
                row.QuoteUnit is { } unit
                    ? MarketQuote.Create(
                        unit,
                        new CurrencyCode(row.QuoteCurrencyCode!),
                        row.PriceE8,
                        row.BidE8,
                        row.AskE8)
                    : null,
                row.SourceCode is null
                    ? null
                    : MarketQuoteSource.Create(
                        row.SourceCode,
                        row.SourceLabel,
                        row.SourceReference,
                        row.SourceObservedAtUtc is { } observedAtUtc
                            ? ToUtc(observedAtUtc)
                            : null),
                row.CaptureMethod,
                ToUtc(row.RecordedAtUtc));
        }
        catch (ArgumentException exception)
        {
            throw new MarketObservationPersistenceException(
                "A stored market observation has an unsupported shape.",
                exception);
        }
    }

    private static CurrencyCode? ToCurrency(string? code)
        => code is null ? null : ToStoredCurrency(code);

    /// <summary>
    /// Fails closed on a malformed stored code. A plain argument error would
    /// blame the caller's request for it.
    /// </summary>
    internal static CurrencyCode ToStoredCurrency(string code)
    {
        try
        {
            return new CurrencyCode(code);
        }
        catch (ArgumentException exception)
        {
            throw new MarketObservationPersistenceException(
                "A stored currency code has an unsupported shape.",
                exception);
        }
    }

    private static DateTimeOffset ToUtc(DateTime value)
        => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed record StoredRevision(
        MarketObservationRow Row,
        Guid? SuccessorId);
}

/// <summary>
/// The normalized series identity stored in <c>SeriesKey</c>.
/// </summary>
internal static class MarketSeriesKey
{
    internal static string From(MarketSeries series)
    {
        var kind = StableCodeMappings.MarketSeriesKindToCode(series.Kind);

        return series switch
        {
            { AssetId: Guid assetId } => $"{kind}:{assetId:D}",
            { ForeignCurrency: { } currency } => $"{kind}:{currency.Value}",
            _ => kind
        };
    }
}
