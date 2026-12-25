using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Infrastructure.Persistence;

namespace WealthLedger.Infrastructure.Tests.Persistence;

public sealed class SqliteKeyCollisionTests
{
    [Theory]
    [InlineData(19, 1555, true)] // Primary key.
    [InlineData(19, 2067, true)] // Unique index.
    [InlineData(19, 1811, false)] // Trigger refusal.
    [InlineData(19, 787, false)] // Foreign key.
    [InlineData(19, 275, false)] // Check constraint.
    [InlineData(19, 1299, false)] // Not null.
    [InlineData(19, 19, false)] // No extended code.
    [InlineData(5, 5, false)] // Busy.
    public void IsKeyCollision_MatchesOnlyKeyCodes(
        int errorCode,
        int extendedErrorCode,
        bool expected)
        => Assert.Equal(
            expected,
            SqliteKeyCollision.IsKeyCollision(
                new DbUpdateException(
                    "Synthetic save failure.",
                    new SqliteException(
                        "Synthetic SQLite failure.",
                        errorCode,
                        extendedErrorCode))));

    [Fact]
    public void IsKeyCollision_ReadsOnlyTheDirectInnerException()
    {
        var collision = new SqliteException("Synthetic SQLite failure.", 19, 2067);

        Assert.False(
            SqliteKeyCollision.IsKeyCollision(
                new DbUpdateException("Synthetic save failure.")));
        Assert.False(
            SqliteKeyCollision.IsKeyCollision(
                new DbUpdateException(
                    "Synthetic save failure.",
                    new InvalidOperationException("Synthetic wrapper.", collision))));
    }

    [Fact]
    public async Task IsKeyCollision_SeparatesRealKeyViolationsFromATriggerRefusal()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await ExecuteAsync(
            """
            CREATE TABLE Item (Id TEXT NOT NULL PRIMARY KEY, Code TEXT NOT NULL);
            CREATE UNIQUE INDEX UX_Item_Code ON Item (Code);
            CREATE TRIGGER TR_Item_Refuse BEFORE INSERT ON Item
            WHEN NEW.Code = 'REFUSED'
            BEGIN SELECT RAISE(ABORT, 'UNIQUE constraint failed: synthetic'); END;
            INSERT INTO Item VALUES ('1', 'A');
            """);

        Assert.Equal((1555, true), await ClassifyAsync("INSERT INTO Item VALUES ('1', 'B');"));
        Assert.Equal((2067, true), await ClassifyAsync("INSERT INTO Item VALUES ('2', 'A');"));
        Assert.Equal((1811, false), await ClassifyAsync("INSERT INTO Item VALUES ('3', 'REFUSED');"));

        async Task<(int ExtendedErrorCode, bool IsKeyCollision)> ClassifyAsync(string sql)
        {
            var exception = await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(sql));
            return (
                exception.SqliteExtendedErrorCode,
                SqliteKeyCollision.IsKeyCollision(
                    new DbUpdateException("Synthetic save failure.", exception)));
        }

        async Task ExecuteAsync(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
    }
}
