using WealthLedger.Application.Reconciliation;
using WealthLedger.Infrastructure.Persistence;
using Xunit.Abstractions;
using static WealthLedger.Infrastructure.Tests.Persistence.QueryPlanCapture;
using static WealthLedger.Infrastructure.Tests.Persistence.ReconciliationTestData;

namespace WealthLedger.Infrastructure.Tests.Persistence;

public sealed class ReconciliationQueryPlanTests
{
    private readonly ITestOutputHelper _output;

    public ReconciliationQueryPlanTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task ReconciliationReads_UseIndexesWithoutScansOrSorts()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var history = await SeedAsync(database.CreateContext);
        Guid runId;

        await using (var seed = database.CreateContext())
        {
            runId = (await RunUseCase(seed).ExecuteAsync(
                    "plan-run",
                    new RunReconciliationCommand(CoreLedgerTestData.HouseholdId, history.EvidenceId)))
                .ReconciliationRunId;
        }

        var cursor = new ReconciliationRunCursorKey(Now, runId);

        var commands = await CaptureAsync(database, async context =>
        {
            var readStore = new EfCoreReconciliationReadStore(context);
            var store = new EfCoreReconciliationStore(context);
            _ = await readStore.ListRunsAsync(CoreLedgerTestData.HouseholdId, null, 51, after: null);
            _ = await readStore.ListRunsAsync(CoreLedgerTestData.HouseholdId, null, 51, cursor);
            _ = await readStore.ListRunsAsync(CoreLedgerTestData.HouseholdId, history.EvidenceId, 51, cursor);
            _ = await readStore.GetRunAsync(CoreLedgerTestData.HouseholdId, runId);
            _ = await store.FindRunByKeyAsync(CoreLedgerTestData.HouseholdId, "plan-run");
            _ = await store.FindItemAsync(Guid.NewGuid());
        });

        // Three list shapes, run header, run items, retry key, item lookup.
        Assert.Equal(7, commands.Count);

        foreach (var captured in commands)
        {
            var details = await ExplainAsync(database, captured);
            _output.WriteLine(captured.CommandText);
            _output.WriteLine(string.Join(Environment.NewLine, details));

            Assert.DoesNotContain(
                details,
                detail => detail.StartsWith("SCAN ", StringComparison.Ordinal));
            Assert.DoesNotContain(
                details,
                detail => detail.Contains("AUTOMATIC", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(
                details,
                detail => detail.Contains("TEMP B-TREE", StringComparison.Ordinal));
        }

        foreach (var (command, index) in new[]
                 {
                     (commands[0], "IX_ReconciliationRun_Household_RunAt_Id"),
                     (commands[1], "IX_ReconciliationRun_Household_RunAt_Id"),
                     (commands[2], "IX_ReconciliationRun_Evidence_RunAt_Id"),
                     (commands[5], "UX_ReconciliationRun_Household_IdempotencyKey")
                 })
        {
            Assert.Contains(
                await ExplainAsync(database, command),
                detail => detail.Contains(index, StringComparison.Ordinal));
        }
    }
}
