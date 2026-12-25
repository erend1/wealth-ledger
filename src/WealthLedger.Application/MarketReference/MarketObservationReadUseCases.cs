namespace WealthLedger.Application.MarketReference;

/// <summary>
/// Reads one revision with its predecessor and successor identities.
/// </summary>
public sealed class GetMarketObservationUseCase
{
    private readonly IMarketObservationReadStore _readStore;

    public GetMarketObservationUseCase(IMarketObservationReadStore readStore)
    {
        _readStore = readStore
            ?? throw new ArgumentNullException(nameof(readStore));
    }

    public async Task<MarketObservationRevision> ExecuteAsync(
        GetMarketObservationQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        MarketObservationCommandExecutor.EnsureIdentities(
            query.HouseholdId,
            query.ObservationId);

        var revision = await _readStore.FindAsync(
            query.HouseholdId,
            query.ObservationId,
            cancellationToken);

        if (revision is null
            || revision.Observation.Id != query.ObservationId
            || revision.Observation.HouseholdId != query.HouseholdId)
        {
            throw MarketObservationException.Missing(
                MarketObservationErrorCodes.NotFound,
                "The market observation does not exist in this household.");
        }

        return revision;
    }
}

/// <summary>
/// Lists every revision of one exact series, newest effective date first, in
/// pages of 50.
/// </summary>
public sealed class ListMarketObservationHistoryUseCase
{
    public const int PageSize = 50;

    private readonly IMarketObservationReadStore _readStore;

    public ListMarketObservationHistoryUseCase(
        IMarketObservationReadStore readStore)
    {
        _readStore = readStore
            ?? throw new ArgumentNullException(nameof(readStore));
    }

    public async Task<MarketObservationHistoryPage> ExecuteAsync(
        ListMarketObservationHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        MarketObservationCommandExecutor.EnsureIdentities(query.HouseholdId);

        var series = MarketObservationCanonicalizer.NormalizeSeries(query.Series);
        var after = MarketObservationCursorCodec.Decode(
            query.Cursor,
            query.HouseholdId,
            series);

        _ = MarketSeriesConvention.ResolveQuoteCurrency(
            series,
            await _readStore.FindSeriesReferencesAsync(
                query.HouseholdId,
                series,
                cancellationToken));

        var rows = await _readStore.ListHistoryAsync(
            query.HouseholdId,
            series,
            PageSize + 1,
            after,
            cancellationToken);

        if (rows.Count <= PageSize)
        {
            return new MarketObservationHistoryPage(rows, NextCursor: null);
        }

        var page = rows.Take(PageSize).ToArray();
        var last = page[^1].Observation;

        return new MarketObservationHistoryPage(
            page,
            MarketObservationCursorCodec.Encode(
                query.HouseholdId,
                series,
                new MarketObservationCursorKey(
                    last.EffectiveDate,
                    last.RecordedAtUtc,
                    last.Id)));
    }
}
