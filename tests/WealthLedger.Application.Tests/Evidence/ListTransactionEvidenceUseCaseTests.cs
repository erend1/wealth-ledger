using WealthLedger.Application.Evidence;
using WealthLedger.Domain.Evidence;

namespace WealthLedger.Application.Tests.Evidence;

public sealed class ListTransactionEvidenceUseCaseTests
{
    private const int Limit = ListTransactionEvidenceUseCase.MaximumItems;

    private static readonly Guid HouseholdId =
        Guid.Parse("a0000000-0000-0000-0000-000000000001");

    private static readonly Guid TransactionId =
        Guid.Parse("d0000000-0000-0000-0000-000000000001");

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(Limit, Limit, false)]
    [InlineData(Limit + 1, Limit, true)]
    public async Task List_BoundsTheResultAndReportsWhetherMoreExist(
        int linked,
        int expectedItems,
        bool expectedMore)
    {
        var store = new FakeReadStore(linked);

        var list = await new ListTransactionEvidenceUseCase(store).ExecuteAsync(
            new ListTransactionEvidenceQuery(HouseholdId, TransactionId));

        Assert.Equal(TransactionId, list.TransactionId);
        Assert.Equal(expectedItems, list.Items.Count);
        Assert.Equal(store.Items.Take(Limit), list.Items);
        Assert.Equal(expectedMore, list.HasMore);
        Assert.Equal((HouseholdId, TransactionId, Limit + 1), Assert.Single(store.Reads));
    }

    [Fact]
    public async Task List_RejectsEmptyIdentitiesBeforeReading()
    {
        var store = new FakeReadStore(1);
        var useCase = new ListTransactionEvidenceUseCase(store);

        await Assert.ThrowsAsync<ArgumentException>(
            () => useCase.ExecuteAsync(new ListTransactionEvidenceQuery(Guid.Empty, TransactionId)));
        await Assert.ThrowsAsync<ArgumentException>(
            () => useCase.ExecuteAsync(new ListTransactionEvidenceQuery(HouseholdId, Guid.Empty)));

        Assert.Empty(store.Reads);
    }

    [Fact]
    public async Task ReadModels_NeverPrintPrivateText()
    {
        var list = await new ListTransactionEvidenceUseCase(new FakeReadStore(1)).ExecuteAsync(
            new ListTransactionEvidenceQuery(HouseholdId, TransactionId));

        Assert.Equal(nameof(TransactionEvidenceList), list.ToString());
        Assert.Equal(nameof(TransactionEvidenceItem), Assert.Single(list.Items).ToString());
    }

    private sealed class FakeReadStore(int linked) : IEvidenceReadStore
    {
        public IReadOnlyList<TransactionEvidenceItem> Items { get; } = Enumerable
            .Range(0, linked)
            .Select(index => new TransactionEvidenceItem(
                Guid.NewGuid(),
                EvidenceSourceKind.Statement,
                new DateOnly(2026, 9, 30).AddDays(-index),
                $"Synthetic statement {index}",
                SupersededByEvidenceId: null))
            .ToArray();

        public List<(Guid HouseholdId, Guid TransactionId, int Take)> Reads { get; } = [];

        public Task<IReadOnlyList<TransactionEvidenceItem>> ListByTransactionAsync(
            Guid householdId,
            Guid transactionId,
            int take,
            CancellationToken cancellationToken = default)
        {
            Reads.Add((householdId, transactionId, take));
            return Task.FromResult<IReadOnlyList<TransactionEvidenceItem>>(
                Items.Take(take).ToArray());
        }

        public Task<bool> HouseholdExistsAsync(
            Guid householdId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<EvidenceSummary>> ListAsync(
            Guid householdId,
            int take,
            EvidenceCursorKey? after,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EvidenceDetail?> GetAsync(
            Guid householdId,
            Guid evidenceId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StoredEvidenceAttachment?> ReadAttachmentAsync(
            Guid householdId,
            Guid evidenceId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EvidenceObservationList?> ListObservationsAsync(
            Guid householdId,
            Guid evidenceId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
