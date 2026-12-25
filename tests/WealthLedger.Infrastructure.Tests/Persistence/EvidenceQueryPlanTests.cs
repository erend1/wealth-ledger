using WealthLedger.Application.Evidence;
using WealthLedger.Infrastructure.Persistence;
using Xunit.Abstractions;
using static WealthLedger.Infrastructure.Tests.Persistence.QueryPlanCapture;

namespace WealthLedger.Infrastructure.Tests.Persistence;

public sealed class EvidenceQueryPlanTests
{
    private readonly ITestOutputHelper _output;

    public EvidenceQueryPlanTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task EvidenceReads_UseIndexesAndNeverSelectBytesOutsideDownload()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid evidenceId;

        await using (var seed = database.CreateContext())
        {
            evidenceId = (await EvidenceTestData.RecordUseCase(seed).ExecuteAsync(
                "evidence-plan",
                EvidenceTestData.Command(
                    institutionId: CoreLedgerTestData.InstitutionId,
                    accountId: CoreLedgerTestData.AccountId,
                    transactionIds: [fixture.FirstPostedId],
                    attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
        }

        var commands = await CaptureAsync(database, async context =>
        {
            var store = new EfCoreEvidenceReadStore(context);
            _ = await store.ListAsync(CoreLedgerTestData.HouseholdId, 51, after: null);
            _ = await store.ListAsync(
                CoreLedgerTestData.HouseholdId,
                51,
                new EvidenceCursorKey(
                    EvidenceTestData.EffectiveDate,
                    EvidenceTestData.Now,
                    evidenceId));
            _ = await store.GetAsync(CoreLedgerTestData.HouseholdId, evidenceId);
            _ = await store.ReadAttachmentAsync(CoreLedgerTestData.HouseholdId, evidenceId);
        });

        // First page, cursor page, detail, detail links, attachment download.
        Assert.Equal(5, commands.Count);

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
        }

        foreach (var listCommand in commands.Take(2))
        {
            var details = await ExplainAsync(database, listCommand);

            Assert.Contains(
                details,
                detail => detail.Contains(
                    "IX_EvidenceRecord_Household_Effective_Created_Id",
                    StringComparison.Ordinal));
            Assert.DoesNotContain(
                details,
                detail => detail.Contains("TEMP B-TREE", StringComparison.Ordinal));
        }

        Assert.All(
            commands.Take(4),
            captured => Assert.DoesNotContain(
                "\"Content\"",
                captured.CommandText,
                StringComparison.Ordinal));
        Assert.Contains(
            "\"Content\"",
            commands[^1].CommandText,
            StringComparison.Ordinal);
    }
}
