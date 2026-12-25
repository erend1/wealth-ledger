using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WealthLedger.Application.Evidence;
using WealthLedger.Domain.Evidence;
using WealthLedger.Infrastructure.Persistence;
using Xunit.Abstractions;

namespace WealthLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Reads evidence from its linked transaction over real SQLite.
/// </summary>
public sealed class TransactionEvidenceReadTests
{
    private readonly ITestOutputHelper _output;

    public TransactionEvidenceReadTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task List_ReturnsOnlyTheHouseholdsEvidenceForThatTransaction()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid first;
        Guid second;
        Guid other;

        await using (var context = database.CreateContext())
        {
            var record = EvidenceTestData.RecordUseCase(context);
            first = (await record.ExecuteAsync(
                "transaction-evidence-first",
                EvidenceTestData.Command(
                    label: "Synthetic first",
                    transactionIds: [fixture.FirstPostedId]))).EvidenceId;
            second = (await record.ExecuteAsync(
                "transaction-evidence-second",
                EvidenceTestData.Command(
                    label: "Synthetic second",
                    transactionIds: [fixture.SecondPostedId]))).EvidenceId;
            other = (await record.ExecuteAsync(
                "transaction-evidence-other",
                EvidenceTestData.Command(
                    label: "Synthetic other household",
                    householdId: CoreLedgerTestData.OtherHouseholdId,
                    transactionIds: [fixture.OtherHouseholdPostedId]))).EvidenceId;
            await record.ExecuteAsync(
                "transaction-evidence-unlinked",
                EvidenceTestData.Command(label: "Synthetic unlinked"));
        }

        var item = Assert.Single(
            (await ListAsync(database, CoreLedgerTestData.HouseholdId, fixture.FirstPostedId)).Items);

        Assert.Equal(
            new TransactionEvidenceItem(
                first,
                EvidenceSourceKind.Statement,
                EvidenceTestData.EffectiveDate,
                "Synthetic first",
                SupersededByEvidenceId: null),
            item);
        Assert.Equal(
            second,
            Assert.Single((await ListAsync(
                database,
                CoreLedgerTestData.HouseholdId,
                fixture.SecondPostedId)).Items).EvidenceId);
        Assert.Equal(
            other,
            Assert.Single((await ListAsync(
                database,
                CoreLedgerTestData.OtherHouseholdId,
                fixture.OtherHouseholdPostedId)).Items).EvidenceId);

        foreach (var (householdId, transactionId) in new[]
                 {
                     (CoreLedgerTestData.HouseholdId, fixture.OtherHouseholdPostedId),
                     (CoreLedgerTestData.OtherHouseholdId, fixture.FirstPostedId),
                     (CoreLedgerTestData.HouseholdId, Guid.NewGuid())
                 })
        {
            var foreign = await ListAsync(database, householdId, transactionId);

            Assert.Empty(foreign.Items);
            Assert.False(foreign.HasMore);
        }
    }

    [Fact]
    public async Task List_OrdersNewestFirstWithStableTiesAndStopsAtTheLimit()
    {
        const int limit = ListTransactionEvidenceUseCase.MaximumItems;
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        var recorded = new List<(DateOnly Date, DateTimeOffset CreatedAt, Guid Id)>();

        // Three dates, two creation times per date, and same-time ties.
        for (var index = 0; index < limit; index++)
        {
            recorded.Add(await RecordAsync(index));
        }

        var full = await ListAsync(
            database,
            CoreLedgerTestData.HouseholdId,
            fixture.FirstPostedId);

        Assert.Equal(Ordered(), full.Items.Select(item => item.EvidenceId));
        Assert.False(full.HasMore);

        recorded.Add(await RecordAsync(limit));

        var truncated = await ListAsync(
            database,
            CoreLedgerTestData.HouseholdId,
            fixture.FirstPostedId);

        Assert.Equal(limit, truncated.Items.Count);
        Assert.Equal(
            Ordered().Take(limit),
            truncated.Items.Select(item => item.EvidenceId));
        Assert.True(truncated.HasMore);

        async Task<(DateOnly, DateTimeOffset, Guid)> RecordAsync(int index)
        {
            var date = new DateOnly(2026, 9, 20 + (index % 3));
            var createdAt = EvidenceTestData.Now.AddMinutes(index % 2 == 0 ? 0 : 5);
            await using var context = database.CreateContext();
            var result = await EvidenceTestData.RecordUseCase(context, createdAt).ExecuteAsync(
                $"transaction-evidence-order-{index}",
                EvidenceTestData.Command(
                    label: $"Synthetic {index}",
                    effectiveDate: date,
                    transactionIds: [fixture.FirstPostedId]));
            return (date, createdAt, result.EvidenceId);
        }

        IEnumerable<Guid> Ordered()
            => recorded
                .OrderByDescending(item => item.Date)
                .ThenByDescending(item => item.CreatedAt)
                .ThenByDescending(item => item.Id.ToString("D"), StringComparer.Ordinal)
                .Select(item => item.Id);
    }

    [Fact]
    public async Task List_KeepsASupersededRecordAndNamesItsSuccessor()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid original;
        Guid replacement;

        await using (var context = database.CreateContext())
        {
            var record = EvidenceTestData.RecordUseCase(context);
            original = (await record.ExecuteAsync(
                "transaction-evidence-original",
                EvidenceTestData.Command(transactionIds: [fixture.FirstPostedId]))).EvidenceId;

            // The replacement is linked to another transaction only, so the
            // original stays the sole path from this one.
            replacement = (await record.ExecuteAsync(
                "transaction-evidence-replacement",
                EvidenceTestData.Command(
                    supersedesEvidenceId: original,
                    transactionIds: [fixture.SecondPostedId]))).EvidenceId;
        }

        var superseded = Assert.Single((await ListAsync(
            database,
            CoreLedgerTestData.HouseholdId,
            fixture.FirstPostedId)).Items);
        var current = Assert.Single((await ListAsync(
            database,
            CoreLedgerTestData.HouseholdId,
            fixture.SecondPostedId)).Items);

        Assert.Equal(original, superseded.EvidenceId);
        Assert.Equal(replacement, superseded.SupersededByEvidenceId);
        Assert.Equal(replacement, current.EvidenceId);
        Assert.Null(current.SupersededByEvidenceId);
    }

    [Fact]
    public async Task List_StartsFromTheTransactionIndexAndNeverReadsAttachments()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);

        await using (var seed = database.CreateContext())
        {
            await EvidenceTestData.RecordUseCase(seed).ExecuteAsync(
                "transaction-evidence-plan",
                EvidenceTestData.Command(
                    transactionIds: [fixture.FirstPostedId],
                    attachment: EvidenceTestData.PdfUpload()));
        }

        var interceptor = new ReaderCommandInterceptor();
        var options = new DbContextOptionsBuilder<WealthLedgerDbContext>()
            .UseSqlite(database.ConnectionString)
            .AddInterceptors(interceptor)
            .Options;

        await using (var context = new WealthLedgerDbContext(options))
        {
            var list = await new ListTransactionEvidenceUseCase(new EfCoreEvidenceReadStore(context))
                .ExecuteAsync(new ListTransactionEvidenceQuery(
                    CoreLedgerTestData.HouseholdId,
                    fixture.FirstPostedId));

            Assert.Single(list.Items);
        }

        var captured = Assert.Single(interceptor.Commands);
        var details = await ExplainAsync(database, captured);
        _output.WriteLine(captured.CommandText);
        _output.WriteLine(string.Join(Environment.NewLine, details));

        Assert.DoesNotContain("EvidenceAttachment", captured.CommandText, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Content\"", captured.CommandText, StringComparison.Ordinal);
        Assert.Contains(
            details,
            detail => detail.Contains(
                "IX_EvidenceTransactionLink_Transaction",
                StringComparison.Ordinal));

        // Neither a scan nor a walk over the household's whole evidence list.
        Assert.DoesNotContain(
            details,
            detail => detail.StartsWith("SCAN ", StringComparison.Ordinal)
                      || detail.Contains("AUTOMATIC", StringComparison.OrdinalIgnoreCase)
                      || detail.Contains(
                          "IX_EvidenceRecord_Household_Effective_Created_Id",
                          StringComparison.Ordinal));
    }

    [Fact]
    public async Task List_ReportsStorageAndMappingFailuresAsSanitizedPersistenceErrors()
    {
        const string privateLabel = "PRIVATE-EVIDENCE-LABEL";
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);

        await using (var context = database.CreateContext())
        {
            await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "transaction-evidence-damaged",
                EvidenceTestData.Command(
                    label: privateLabel,
                    transactionIds: [fixture.FirstPostedId]));
        }

        // Simulates storage damage: ordinary SQL cannot write this code.
        await database.ExecuteNonQueryAsync(
            """
            DROP TRIGGER TR_EvidenceRecord_PreventUpdate;
            PRAGMA ignore_check_constraints = ON;
            UPDATE EvidenceRecord SET SourceKindCode = 'UNSUPPORTED';
            """);
        var mapping = await Assert.ThrowsAsync<EvidencePersistenceException>(
            () => ListAsync(database, CoreLedgerTestData.HouseholdId, fixture.FirstPostedId));

        await database.ExecuteNonQueryAsync("DROP TABLE EvidenceTransactionLink;");
        var storage = await Assert.ThrowsAsync<EvidencePersistenceException>(
            () => ListAsync(database, CoreLedgerTestData.HouseholdId, fixture.FirstPostedId));

        Assert.IsType<SqliteException>(storage.InnerException);
        Assert.Equal(storage.Message, mapping.Message);
        Assert.DoesNotContain(privateLabel, mapping.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_FailsClosedWhenALinkCrossesHouseholds()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);

        await using (var context = database.CreateContext())
        {
            await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "transaction-evidence-crossed",
                EvidenceTestData.Command(householdId: CoreLedgerTestData.OtherHouseholdId));
        }

        // Simulates storage damage: the guard refuses this link otherwise.
        await database.ExecuteNonQueryAsync(
            """
            DROP TRIGGER TR_EvidenceTransactionLink_ValidateInsert;
            INSERT INTO EvidenceTransactionLink (EvidenceId, LedgerTransactionId, LinkedAtUtc)
            SELECT Id, $transactionId, CreatedAtUtc FROM EvidenceRecord;
            """,
            new SqliteParameter("$transactionId", fixture.FirstPostedId.ToString("D")));

        await Assert.ThrowsAsync<EvidencePersistenceException>(
            () => ListAsync(database, CoreLedgerTestData.HouseholdId, fixture.FirstPostedId));
    }

    [Fact]
    public async Task List_LetsCancellationThrough()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();
        var useCase = new ListTransactionEvidenceUseCase(new EfCoreEvidenceReadStore(context));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => useCase.ExecuteAsync(
                new ListTransactionEvidenceQuery(CoreLedgerTestData.HouseholdId, Guid.NewGuid()),
                new CancellationToken(canceled: true)));
    }

    private static async Task<TransactionEvidenceList> ListAsync(
        SqliteTestDatabase database,
        Guid householdId,
        Guid transactionId)
    {
        await using var context = database.CreateContext();
        return await new ListTransactionEvidenceUseCase(new EfCoreEvidenceReadStore(context))
            .ExecuteAsync(new ListTransactionEvidenceQuery(householdId, transactionId));
    }

    private static async Task<IReadOnlyList<string>> ExplainAsync(
        SqliteTestDatabase database,
        CapturedCommand captured)
    {
        await using var connection = new SqliteConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + captured.CommandText;

        foreach (var (name, value) in captured.Parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        var details = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            details.Add(reader.GetString(3));
        }

        return details;
    }

    private sealed record CapturedCommand(
        string CommandText,
        IReadOnlyList<(string Name, object? Value)> Parameters);

    private sealed class ReaderCommandInterceptor : DbCommandInterceptor
    {
        internal List<CapturedCommand> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(new CapturedCommand(
                command.CommandText,
                command.Parameters
                    .Cast<DbParameter>()
                    .Select(parameter => (parameter.ParameterName, parameter.Value))
                    .ToArray()));
            return ValueTask.FromResult(result);
        }
    }
}
