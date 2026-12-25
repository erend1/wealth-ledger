using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace WealthLedger.Infrastructure.Persistence;

/// <summary>
/// Recognizes a primary-key or unique violation reported directly by a save.
/// Every other constraint failure, a trigger refusal above all, is not a key
/// collision and must reach the caller's own error translation.
/// </summary>
internal static class SqliteKeyCollision
{
    private const int SqliteConstraint = 19;
    private const int SqliteConstraintPrimaryKey = 1555;
    private const int SqliteConstraintUnique = 2067;

    internal static bool IsKeyCollision(DbUpdateException exception)
        => exception.InnerException is SqliteException
        {
            SqliteErrorCode: SqliteConstraint,
            SqliteExtendedErrorCode:
                SqliteConstraintPrimaryKey or SqliteConstraintUnique
        };
}
