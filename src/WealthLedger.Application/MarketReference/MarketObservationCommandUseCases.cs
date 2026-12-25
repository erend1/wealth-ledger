using WealthLedger.Application.Common;
using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Application.MarketReference;

/// <summary>
/// Opens one household, series and date slot with a manual quote.
/// </summary>
public sealed class RecordMarketObservationUseCase
{
    private readonly IMarketObservationReadStore _readStore;
    private readonly TimeProvider _timeProvider;
    private readonly MarketObservationCommandExecutor _executor;

    public RecordMarketObservationUseCase(
        IMarketObservationStore store,
        IMarketObservationReadStore readStore,
        TimeProvider timeProvider)
    {
        _readStore = readStore
            ?? throw new ArgumentNullException(nameof(readStore));
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
        _executor = new MarketObservationCommandExecutor(store, timeProvider);
    }

    public Task<MarketObservationCommandResult> ExecuteAsync(
        string idempotencyKey,
        RecordMarketObservationCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        MarketObservationCommandExecutor.EnsureIdentities(command.HouseholdId);

        var normalized = MarketObservationCanonicalizer.Normalize(command);

        return _executor.ExecuteAsync(
            idempotencyKey,
            normalized,
            async recordedAtUtc =>
            {
                EnsureEffectiveDateNotInFuture(
                    normalized.EffectiveDate,
                    recordedAtUtc);
                MarketObservationCommandExecutor.EnsureSourceInstantNotInFuture(
                    normalized.Source,
                    recordedAtUtc);
                MarketSeriesConvention.EnsureQuoteMatches(
                    normalized.Series,
                    await _readStore.FindSeriesReferencesAsync(
                        normalized.HouseholdId,
                        normalized.Series,
                        cancellationToken),
                    normalized.Quote);

                return MarketObservation.Record(
                    Guid.NewGuid(),
                    normalized.HouseholdId,
                    normalized.Series,
                    normalized.EffectiveDate,
                    normalized.Quote,
                    normalized.Source,
                    recordedAtUtc);
            },
            cancellationToken);
    }

    private void EnsureEffectiveDateNotInFuture(
        DateOnly effectiveDate,
        DateTimeOffset recordedAtUtc)
    {
        if (effectiveDate
            > OperatingDate.At(recordedAtUtc, _timeProvider.LocalTimeZone))
        {
            throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.EffectiveDateInFuture,
                "A market observation effective date cannot be in the future.");
        }
    }
}

/// <summary>
/// Follows the expected current revision with a corrected or competing quote,
/// or restores a withdrawn slot.
/// </summary>
public sealed class ReplaceMarketObservationUseCase
{
    private readonly IMarketObservationReadStore _readStore;
    private readonly MarketObservationCommandExecutor _executor;

    public ReplaceMarketObservationUseCase(
        IMarketObservationStore store,
        IMarketObservationReadStore readStore,
        TimeProvider timeProvider)
    {
        _readStore = readStore
            ?? throw new ArgumentNullException(nameof(readStore));
        _executor = new MarketObservationCommandExecutor(store, timeProvider);
    }

    public Task<MarketObservationCommandResult> ExecuteAsync(
        string idempotencyKey,
        ReplaceMarketObservationCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        MarketObservationCommandExecutor.EnsureIdentities(
            command.HouseholdId,
            command.ExpectedCurrentRevisionId);

        var normalized = MarketObservationCanonicalizer.Normalize(command);

        return _executor.ExecuteAsync(
            idempotencyKey,
            normalized,
            async recordedAtUtc =>
            {
                MarketObservationCommandExecutor.EnsureSourceInstantNotInFuture(
                    normalized.Source!,
                    recordedAtUtc);

                var current = await MarketObservationCommandExecutor.FindCurrentAsync(
                    _readStore,
                    normalized,
                    cancellationToken);

                MarketSeriesConvention.EnsureQuoteMatches(
                    current.Series,
                    await _readStore.FindSeriesReferencesAsync(
                        normalized.HouseholdId,
                        current.Series,
                        cancellationToken),
                    normalized.Quote!);

                return current.Replace(
                    Guid.NewGuid(),
                    normalized.Quote!,
                    normalized.Source!,
                    normalized.Reason,
                    recordedAtUtc);
            },
            cancellationToken);
    }
}

/// <summary>
/// Makes a slot ineligible without a substitute quote. Earlier revisions stay
/// readable.
/// </summary>
public sealed class WithdrawMarketObservationUseCase
{
    private readonly IMarketObservationReadStore _readStore;
    private readonly MarketObservationCommandExecutor _executor;

    public WithdrawMarketObservationUseCase(
        IMarketObservationStore store,
        IMarketObservationReadStore readStore,
        TimeProvider timeProvider)
    {
        _readStore = readStore
            ?? throw new ArgumentNullException(nameof(readStore));
        _executor = new MarketObservationCommandExecutor(store, timeProvider);
    }

    public Task<MarketObservationCommandResult> ExecuteAsync(
        string idempotencyKey,
        WithdrawMarketObservationCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        MarketObservationCommandExecutor.EnsureIdentities(
            command.HouseholdId,
            command.ExpectedCurrentRevisionId);

        var normalized = MarketObservationCanonicalizer.Normalize(command);

        return _executor.ExecuteAsync(
            idempotencyKey,
            normalized,
            async recordedAtUtc =>
            {
                var current = await MarketObservationCommandExecutor.FindCurrentAsync(
                    _readStore,
                    normalized,
                    cancellationToken);

                if (current.RevisionKind == MarketRevisionKind.Withdrawal)
                {
                    throw new MarketObservationException(
                        MarketObservationErrorCategory.Conflict,
                        MarketObservationErrorCodes.AlreadyWithdrawn,
                        "The market observation is already withdrawn.");
                }

                return current.Withdraw(
                    Guid.NewGuid(),
                    normalized.Reason,
                    recordedAtUtc);
            },
            cancellationToken);
    }
}

/// <summary>
/// The ADR-006 retry flow shared by every market observation command.
/// </summary>
/// <remarks>
/// The receipt is looked up before any clock or current-state check, so an
/// equivalent retry returns its original revision after later revisions. It is
/// looked up again before a stale expected revision is refused.
/// </remarks>
internal sealed class MarketObservationCommandExecutor
{
    private const int MaximumIdempotencyKeyLength = 256;

    private readonly IMarketObservationStore _store;
    private readonly TimeProvider _timeProvider;

    internal MarketObservationCommandExecutor(
        IMarketObservationStore store,
        TimeProvider timeProvider)
    {
        _store = store
            ?? throw new ArgumentNullException(nameof(store));
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    internal async Task<MarketObservationCommandResult> ExecuteAsync(
        string idempotencyKey,
        NormalizedMarketObservationCommand command,
        Func<DateTimeOffset, Task<MarketObservation>> validateAndCreate,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        if (idempotencyKey.Length > MaximumIdempotencyKeyLength)
        {
            throw new ArgumentException(
                "The idempotency key cannot exceed 256 characters.",
                nameof(idempotencyKey));
        }

        var scope = new MarketObservationCommandScope(
            command.HouseholdId,
            command.OperationCode,
            idempotencyKey);
        var existing = await _store.FindReceiptAsync(scope, cancellationToken);

        if (existing is not null)
        {
            return ResolveReceipt(scope, command, existing);
        }

        MarketObservation observation;

        try
        {
            observation = await validateAndCreate(_timeProvider.GetUtcNow());
        }
        catch (MarketObservationException exception)
            when (exception.ErrorCode == MarketObservationErrorCodes.RevisionNotCurrent)
        {
            // An equivalent writer may have committed after the first lookup.
            // The expected revision is then followed by this command's own
            // result, which must be replayed and not refused.
            var concurrent = await _store.FindReceiptAsync(scope, cancellationToken);

            if (concurrent is null)
            {
                throw;
            }

            return ResolveReceipt(scope, command, concurrent);
        }

        var receipt = new MarketObservationReceipt(
            scope,
            MarketObservationCommandFingerprint.ComputeCurrent(command),
            observation.Id,
            observation.RecordedAtUtc);
        var commit = await _store.TryCommitAsync(
            receipt,
            observation,
            cancellationToken);

        if (commit.WasCommitted && commit.Receipt != receipt)
        {
            throw new InvalidOperationException(
                "The market observation store returned an inconsistent committed receipt.");
        }

        return ResolveReceipt(scope, command, commit.Receipt);
    }

    internal static void EnsureIdentities(
        Guid householdId,
        Guid? observationId = null)
    {
        if (householdId == Guid.Empty || observationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Household and observation identities cannot be empty.");
        }
    }

    internal static void EnsureSourceInstantNotInFuture(
        MarketQuoteSource source,
        DateTimeOffset recordedAtUtc)
    {
        if (source.ObservedAtUtc > recordedAtUtc)
        {
            throw MarketObservationException.Invalid(
                MarketObservationErrorCodes.SourceInstantInFuture,
                "A source observation instant cannot be in the future.");
        }
    }

    internal static async Task<MarketObservation> FindCurrentAsync(
        IMarketObservationReadStore readStore,
        NormalizedMarketObservationRevision command,
        CancellationToken cancellationToken)
    {
        var expected = await readStore.FindAsync(
            command.HouseholdId,
            command.ExpectedCurrentRevisionId,
            cancellationToken);

        if (expected is null
            || expected.Observation.Id != command.ExpectedCurrentRevisionId
            || expected.Observation.HouseholdId != command.HouseholdId)
        {
            throw MarketObservationException.Missing(
                MarketObservationErrorCodes.NotFound,
                "The market observation does not exist in this household.");
        }

        return expected.IsCurrent
            ? expected.Observation
            : throw MarketObservationException.RevisionNotCurrent();
    }

    private static MarketObservationCommandResult ResolveReceipt(
        MarketObservationCommandScope expectedScope,
        NormalizedMarketObservationCommand command,
        MarketObservationReceipt receipt)
    {
        if (receipt.Scope != expectedScope)
        {
            throw new InvalidOperationException(
                "The market observation store returned a receipt for a different scope.");
        }

        var replayFingerprint = MarketObservationCommandFingerprint.Compute(
            command,
            receipt.Fingerprint.AlgorithmCode,
            receipt.Fingerprint.Version);

        return replayFingerprint == receipt.Fingerprint
            ? new MarketObservationCommandResult(receipt.ObservationId)
            : throw new CoreLedger.IdempotencyConflictException();
    }
}
