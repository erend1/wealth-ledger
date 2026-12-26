using Microsoft.Data.Sqlite;
using WealthLedger.Application.LocalData;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Infrastructure.LocalData;
using WealthLedger.Infrastructure.Persistence;
using WealthLedger.Infrastructure.Tests.Persistence;
using static WealthLedger.Infrastructure.Tests.Persistence.MarketObservationTestData;

namespace WealthLedger.Infrastructure.Tests.LocalData;

/// <summary>
/// Observations live inside the SQLite file, so verification must read them
/// back and the normal backup package must carry them.
/// </summary>
public sealed class MarketObservationRecoveryTests
{
    [Fact]
    public async Task Verify_ReadsObservationsOnlyWhereTheMigrationIsApplied()
    {
        await using var previous = await SqliteTestDatabase.CreateAsync(PreviousMigration);
        await using var current = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(previous.CreateContext);
        await SeedAsync(current.CreateContext);

        var old = await VerifyAsync(previous);
        var empty = await VerifyAsync(current);

        Assert.Equal(LocalDatabaseCompatibility.MigrationRequired, old.Compatibility);
        Assert.Equal([CurrentMigration], old.PendingMigrations);
        Assert.Equal(LocalDatabaseCompatibility.Compatible, empty.Compatibility);
        Assert.Equal(old.RepresentativeFingerprint, empty.RepresentativeFingerprint);

        // No transaction is posted, yet the observation changes the readback.
        var root = await RecordAsync(current.CreateContext, "verify", RecordCommand(Gold));
        var recorded = await VerifyAsync(current);
        Assert.NotEqual(empty.RepresentativeFingerprint, recorded.RepresentativeFingerprint);
        Assert.Equal(
            recorded.RepresentativeFingerprint,
            (await VerifyAsync(current)).RepresentativeFingerprint);

        await WithdrawAsync(current.CreateContext, "verify-withdraw", WithdrawCommand(root));
        Assert.NotEqual(
            recorded.RepresentativeFingerprint,
            (await VerifyAsync(current)).RepresentativeFingerprint);
    }

    [Fact]
    public async Task Verify_UnreadableObservation_FailsIntegrityWithoutDetails()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        await MarketObservationDirectSqlGuardTests.InsertBlankLabelAsync(database, Guid.NewGuid());

        var result = await new SqliteDatabaseVerifier().VerifyAsync(database.DatabasePath);

        Assert.False(result.Succeeded);
        Assert.Equal(LocalDataFailureCategory.IntegrityFailure, result.Failure!.Category);
        Assert.Equal("A stored market observation could not be read back.", result.Failure.Message);
    }

    [Fact]
    public async Task BackupVerifyAndStage_CarryObservationsAndReceipts()
    {
        await using var harness = await LocalBackupTestHarness.CreateAsync();
        WealthLedgerDbContext Live()
            => SqliteLocalDataConnectionFactory.CreateContext(
                harness.DatabasePath,
                SqliteOpenMode.ReadWrite);
        await SeedAsync(Live);
        var roots = new Dictionary<MarketSeriesKind, Guid>();

        foreach (var kind in Enum.GetValues<MarketSeriesKind>())
        {
            var series = MarketObservationPersistenceTests.SeriesOf(kind);
            roots[kind] = await RecordAsync(Live, $"backup-{kind}", RecordCommand(series));
        }

        var replaced = await ReplaceAsync(
            Live, "backup-replace", ReplaceCommand(roots[MarketSeriesKind.FxRate], Fx));
        await WithdrawAsync(Live, "backup-withdraw", WithdrawCommand(replaced));

        var backup = await harness.CreateBackupAsync();
        Assert.True(backup.Succeeded, backup.Failure?.Message);
        var verified = await harness.Verifier.VerifyAsync(backup.Value!.FilePath);
        Assert.True(verified.Succeeded, verified.Failure?.Message);
        Assert.Equal(CurrentMigration, verified.Value!.LatestMigration);

        var target = Path.Combine(harness.RootPath, "restore-drill", "restored.db");
        var staged = await harness.RestoreStager.StageAsync(backup.Value.FilePath, target);
        Assert.True(staged.Succeeded, staged.Failure?.Message);

        WealthLedgerDbContext Restored()
            => SqliteLocalDataConnectionFactory.CreateContext(target, SqliteOpenMode.ReadWrite);

        foreach (var kind in roots.Keys)
        {
            var series = MarketObservationPersistenceTests.SeriesOf(kind);
            var live = await ListAsync(Live, series);
            var restored = await ListAsync(Restored, series);
            Assert.NotEmpty(live.Items);
            Assert.Equal(live.Items.Select(Describe), restored.Items.Select(Describe));

            // The receipt came along, so a retry finds its own revision.
            Assert.Equal(
                roots[kind],
                await RecordAsync(Restored, $"backup-{kind}", RecordCommand(series)));
        }
    }

    private static string Describe(Application.MarketReference.MarketObservationRevision revision)
    {
        var observation = revision.Observation;
        return string.Join(
            '|',
            observation.Id,
            observation.EffectiveDate.DayNumber,
            observation.RevisionKind,
            observation.PredecessorId,
            revision.SuccessorId,
            observation.Reason,
            observation.Quote?.Unit,
            observation.Quote?.Currency.Value,
            observation.Quote?.Price?.RawE8,
            observation.Quote?.Bid?.RawE8,
            observation.Quote?.Ask?.RawE8,
            observation.Source?.Code,
            observation.Source?.Label,
            observation.RecordedAtUtc.UtcTicks);
    }

    private static async Task<SqliteDatabaseVerification> VerifyAsync(SqliteTestDatabase database)
    {
        var result = await new SqliteDatabaseVerifier().VerifyAsync(database.DatabasePath);
        Assert.True(result.Succeeded, result.Failure?.Message);
        return result.Value!;
    }
}
