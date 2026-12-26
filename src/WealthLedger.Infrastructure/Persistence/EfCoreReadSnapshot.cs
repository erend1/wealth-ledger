using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.Common;

namespace WealthLedger.Infrastructure.Persistence;

/// <summary>
/// Holds one deferred SQLite transaction around the reads of a scope.
/// </summary>
/// <remarks>
/// The provider's default transaction starts with BEGIN IMMEDIATE, which takes
/// the write lock. A deferred one takes only a read lock, at its first query,
/// and SQLite then shows that same state until the transaction ends. It covers
/// every store that shares this scope's <see cref="WealthLedgerDbContext"/>.
/// In WAL mode another connection can commit meanwhile. A restored database is
/// in DELETE mode, where a commit waits for the snapshot to end and fails as
/// busy after its timeout, so keep the work inside a snapshot short.
/// </remarks>
public sealed class EfCoreReadSnapshot : IReadSnapshot
{
    private readonly WealthLedgerDbContext _dbContext;

    public EfCoreReadSnapshot(WealthLedgerDbContext dbContext)
    {
        _dbContext = dbContext
            ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<T> ReadAsync<T>(
        Func<CancellationToken, Task<T>> read,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);

        if (_dbContext.Database.CurrentTransaction is not null)
        {
            return await read(cancellationToken);
        }

        await _dbContext.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            var connection = (SqliteConnection)_dbContext.Database.GetDbConnection();

            // Nothing is written, so disposal ends the transaction by rolling
            // it back.
            await using var transaction = connection.BeginTransaction(deferred: true);
            await using var _ = await _dbContext.Database.UseTransactionAsync(
                transaction,
                cancellationToken);

            return await read(cancellationToken);
        }
        finally
        {
            await _dbContext.Database.CloseConnectionAsync();
        }
    }
}
