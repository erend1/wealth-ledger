using WealthLedger.Application.CoreLedger;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.MarketReference;

/// <summary>
/// Write-side persistence for market observation revisions and their retry
/// receipts. It writes no other table.
/// </summary>
public interface IMarketObservationStore
{
    Task<MarketObservationReceipt?> FindReceiptAsync(
        MarketObservationCommandScope scope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically inserts the revision and its receipt.
    /// </summary>
    /// <remarks>
    /// When another writer already committed the same scope, nothing is
    /// inserted and that writer's receipt is returned. Otherwise an occupied
    /// slot or an expected revision that is no longer current is a Conflict
    /// <see cref="MarketObservationException"/>. Only the store can see
    /// concurrent writers, so it is the final authority on both.
    /// </remarks>
    Task<MarketObservationCommitResult> TryCommitAsync(
        MarketObservationReceipt receipt,
        MarketObservation observation,
        CancellationToken cancellationToken = default);
}

public interface IMarketObservationReadStore
{
    /// <summary>
    /// Reads the masters that decide whether a household can use a series.
    /// </summary>
    Task<MarketSeriesReferences> FindSeriesReferencesAsync(
        Guid householdId,
        MarketSeries series,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns one revision, or null when it is not in the household.
    /// </summary>
    Task<MarketObservationRevision?> FindAsync(
        Guid householdId,
        Guid observationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns revisions by descending effective date, recorded time and
    /// identity.
    /// </summary>
    Task<IReadOnlyList<MarketObservationRevision>> ListHistoryAsync(
        Guid householdId,
        MarketSeries series,
        int take,
        MarketObservationCursorKey? after,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A null base currency means that the household does not exist.
/// </summary>
public sealed record MarketSeriesReferences(
    CurrencyCode? HouseholdBaseCurrency,
    MarketAssetReference? Asset,
    bool ForeignCurrencyExists);

public sealed record MarketAssetReference(
    Guid AssetId,
    AssetType Type,
    AssetUnit BaseUnit,
    CurrencyCode? BaseCurrency);

/// <summary>
/// Retry operation codes for market observation commands.
/// </summary>
/// <remarks>
/// Replacement and withdrawal share one code because both revise the same
/// expected revision. One key therefore cannot stand for both.
/// </remarks>
public static class MarketObservationOperationCodes
{
    public const string Record = "RECORD_MARKET_OBSERVATION";

    public const string Revise = "REVISE_MARKET_OBSERVATION";
}

public sealed record MarketObservationCommandScope(
    Guid HouseholdId,
    string OperationCode,
    string IdempotencyKey);

public sealed record MarketObservationReceipt(
    MarketObservationCommandScope Scope,
    CommandFingerprint Fingerprint,
    Guid ObservationId,
    DateTimeOffset CreatedAtUtc);

public sealed record MarketObservationCommitResult(
    bool WasCommitted,
    MarketObservationReceipt Receipt);

public sealed record MarketObservationCursorKey(
    DateOnly EffectiveDate,
    DateTimeOffset RecordedAtUtc,
    Guid ObservationId);
