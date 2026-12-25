using Microsoft.EntityFrameworkCore;
using static WealthLedger.Infrastructure.Tests.Persistence.MarketObservationTestData;

namespace WealthLedger.Infrastructure.Tests.Persistence;

public sealed class MarketObservationPersistenceMigrationTests
{
    [Fact]
    public async Task Migration_010To011To010To011_RestoresExactSchemaAndKeepsHistory()
    {
        await using var database = await SqliteTestDatabase.CreateAsync(PreviousMigration);
        await ReconciliationTestData.SeedAsync(database.CreateContext);

        await using (var context = database.CreateContext())
        {
            await AddEquityAsync(context);
        }

        var m010Schema = await ReadSchemaAsync(database);
        var history = await ReadHistoryAsync(database);
        Assert.DoesNotContain("MarketObservation", m010Schema, StringComparison.Ordinal);

        await MigrateAsync(database, CurrentMigration);
        var m011Schema = await ReadSchemaAsync(database);

        // The region starts empty: nothing is backfilled from the ledger.
        Assert.Equal(0L, await CountAsync(database, "MarketObservation"));
        Assert.Equal(0L, await CountAsync(database, "MarketObservationCommandReceipt"));
        Assert.Equal(history, await ReadHistoryAsync(database));
        await RecordAsync(database.CreateContext, "first", RecordCommand(Fund));

        await MigrateAsync(database, PreviousMigration);
        Assert.Equal(m010Schema, await ReadSchemaAsync(database));
        Assert.Equal(history, await ReadHistoryAsync(database));

        await MigrateAsync(database, CurrentMigration);
        Assert.Equal(m011Schema, await ReadSchemaAsync(database));
        Assert.Equal(0L, await CountAsync(database, "MarketObservation"));
        await RecordAsync(database.CreateContext, "first", RecordCommand(Fund));

        await using var model = database.CreateContext();
        Assert.False(model.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Migration_FreshAndUpgradedDatabasesHaveTheSameSchema()
    {
        await using var fresh = await SqliteTestDatabase.CreateAsync();
        await using var upgraded = await SqliteTestDatabase.CreateAsync(PreviousMigration);
        await MigrateAsync(upgraded, CurrentMigration);

        Assert.Equal(await ReadSchemaAsync(fresh), await ReadSchemaAsync(upgraded));
    }

    private static async Task MigrateAsync(SqliteTestDatabase database, string target)
    {
        await using var context = database.CreateContext();
        await context.Database.MigrateAsync(target);
    }

    // The migration history table changes with every step by design.
    private static async Task<string> ReadHistoryAsync(SqliteTestDatabase database)
        => string.Join(
            '\n',
            (await SnapshotOtherTablesAsync(database))
                .Split('\n')
                .Where(line => !line.Contains("__EF", StringComparison.Ordinal)
                    && !line.Contains("Persistence|", StringComparison.Ordinal)));

    private static async Task<string> ReadSchemaAsync(SqliteTestDatabase database)
        => Convert.ToString(await database.ExecuteScalarAsync(
            """
            SELECT group_concat(type || ':' || name || ':' || COALESCE(sql, ''), char(10))
            FROM (
                SELECT type, name, sql
                FROM sqlite_master
                WHERE name <> '__EFMigrationsHistory'
                  AND name <> '__EFMigrationsLock'
                ORDER BY type, name
            );
            """))!;
}
