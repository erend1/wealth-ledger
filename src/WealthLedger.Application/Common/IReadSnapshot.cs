namespace WealthLedger.Application.Common;

/// <summary>
/// Runs several store reads against one consistent state of the database.
/// </summary>
/// <remarks>
/// A concurrent write is seen by every read inside the snapshot or by none of
/// them. A nested call joins the snapshot that is already open, so a caller
/// can put several derivations into one. It is for reads only, and the stores
/// it covers are the ones of the same dependency-injection scope.
/// </remarks>
public interface IReadSnapshot
{
    Task<T> ReadAsync<T>(
        Func<CancellationToken, Task<T>> read,
        CancellationToken cancellationToken = default);
}
