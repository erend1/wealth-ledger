using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Infrastructure.Persistence.Rows;

namespace WealthLedger.Infrastructure.Persistence;

/// <summary>
/// Write-side market observation persistence. It inserts observation and
/// receipt rows only.
/// </summary>
public sealed class EfCoreMarketObservationStore : IMarketObservationStore
{
    private const int SqliteConstraint = 19;

    private readonly WealthLedgerDbContext _dbContext;

    public EfCoreMarketObservationStore(WealthLedgerDbContext dbContext)
    {
        _dbContext = dbContext
            ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<MarketObservationReceipt?> FindReceiptAsync(
        MarketObservationCommandScope scope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var row = await _dbContext.MarketObservationCommandReceipts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.HouseholdId == scope.HouseholdId
                    && x.OperationCode == scope.OperationCode
                    && x.IdempotencyKey == scope.IdempotencyKey,
                cancellationToken);

        return row is null
            ? null
            : new MarketObservationReceipt(
                new MarketObservationCommandScope(
                    row.HouseholdId,
                    row.OperationCode,
                    row.IdempotencyKey),
                new CommandFingerprint(
                    row.FingerprintAlgorithmCode,
                    row.FingerprintVersion,
                    row.FingerprintValue),
                row.ResultObservationId,
                new DateTimeOffset(
                    DateTime.SpecifyKind(row.CreatedAtUtc, DateTimeKind.Utc)));
    }

    public async Task<MarketObservationCommitResult> TryCommitAsync(
        MarketObservationReceipt receipt,
        MarketObservation observation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(observation);

        if (receipt.ObservationId != observation.Id
            || receipt.Scope.HouseholdId != observation.HouseholdId
            || receipt.CreatedAtUtc != observation.RecordedAtUtc)
        {
            throw new InvalidOperationException(
                "The market observation receipt does not describe the revision.");
        }

        try
        {
            await using var transaction =
                await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            _dbContext.MarketObservations.Add(ToRow(observation));
            _dbContext.MarketObservationCommandReceipts.Add(ToRow(receipt));

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new MarketObservationCommitResult(
                WasCommitted: true,
                Receipt: receipt);
        }
        catch (Exception exception)
            when (FindConstraintFailure(exception) is not null)
        {
            _dbContext.ChangeTracker.Clear();

            // An equivalent retry that lost the race collides on the slot or
            // the predecessor before it reaches the receipt. A committed
            // receipt for the same scope always wins.
            var winner = await FindReceiptAsync(receipt.Scope, cancellationToken);

            if (winner is not null)
            {
                return new MarketObservationCommitResult(
                    WasCommitted: false,
                    Receipt: winner);
            }

            throw TranslateConstraintFailure(exception);
        }
        catch (Exception exception)
            when (exception is DbUpdateException or SqliteException)
        {
            throw PersistenceFailure(exception);
        }
        finally
        {
            _dbContext.ChangeTracker.Clear();
        }
    }

    private static MarketObservationRow ToRow(MarketObservation observation)
        => new()
        {
            Id = observation.Id,
            HouseholdId = observation.HouseholdId,
            SeriesKey = MarketSeriesKey.From(observation.Series),
            SeriesKind = observation.Series.Kind,
            AssetId = observation.Series.AssetId,
            ForeignCurrencyCode = observation.Series.ForeignCurrency?.Value,
            EffectiveDate = observation.EffectiveDate,
            RevisionKind = observation.RevisionKind,
            PredecessorId = observation.PredecessorId,
            Reason = observation.Reason,
            QuoteUnit = observation.Quote?.Unit,
            QuoteCurrencyCode = observation.Quote?.Currency.Value,
            PriceE8 = observation.Quote?.Price?.RawE8,
            BidE8 = observation.Quote?.Bid?.RawE8,
            AskE8 = observation.Quote?.Ask?.RawE8,
            CaptureMethod = observation.CaptureMethod,
            SourceCode = observation.Source?.Code,
            SourceLabel = observation.Source?.Label,
            SourceReference = observation.Source?.Reference,
            SourceObservedAtUtc = observation.Source?.ObservedAtUtc?.UtcDateTime,
            RecordedAtUtc = observation.RecordedAtUtc.UtcDateTime
        };

    private static MarketObservationCommandReceiptRow ToRow(
        MarketObservationReceipt receipt)
        => new()
        {
            HouseholdId = receipt.Scope.HouseholdId,
            OperationCode = receipt.Scope.OperationCode,
            IdempotencyKey = receipt.Scope.IdempotencyKey,
            FingerprintAlgorithmCode = receipt.Fingerprint.AlgorithmCode,
            FingerprintVersion = receipt.Fingerprint.Version,
            FingerprintValue = receipt.Fingerprint.Value,
            ResultObservationId = receipt.ObservationId,
            CreatedAtUtc = receipt.CreatedAtUtc.UtcDateTime
        };

    private static SqliteException? FindConstraintFailure(Exception exception)
        => (exception as SqliteException ?? exception.InnerException as SqliteException)
            is { SqliteErrorCode: SqliteConstraint } failure
                ? failure
                : null;

    /// <summary>
    /// Only a concurrent writer can occupy the slot or follow the expected
    /// revision after Application validation. Any other refusal is a defect
    /// and stays a sanitized persistence error.
    /// </summary>
    private static Exception TranslateConstraintFailure(Exception exception)
    {
        var message = FindConstraintFailure(exception)!.Message;

        if (message.Contains("WL_M011_OBSERVATION_SLOT_OCCUPIED", StringComparison.Ordinal))
        {
            return MarketObservationException.SlotOccupied(exception);
        }

        return message.Contains("WL_M011_OBSERVATION_NOT_CURRENT", StringComparison.Ordinal)
            ? MarketObservationException.RevisionNotCurrent(exception)
            : PersistenceFailure(exception);
    }

    private static MarketObservationPersistenceException PersistenceFailure(
        Exception exception)
        => new(
            "The market observation could not be persisted atomically.",
            exception);
}
