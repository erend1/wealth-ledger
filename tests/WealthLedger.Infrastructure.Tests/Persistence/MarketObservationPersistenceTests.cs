using System.Globalization;
using Microsoft.Data.Sqlite;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Infrastructure.Persistence;
using static WealthLedger.Infrastructure.Tests.Persistence.MarketObservationTestData;

namespace WealthLedger.Infrastructure.Tests.Persistence;

public sealed class MarketObservationPersistenceTests
{
    public static TheoryData<MarketSeriesKind> EveryKind
        => new(Enum.GetValues<MarketSeriesKind>());

    [Theory]
    [MemberData(nameof(EveryKind))]
    public async Task EveryShape_IsRecordedCorrectedWithdrawnRestoredAndReadBackExactly(
        MarketSeriesKind kind)
    {
        var series = SeriesOf(kind);
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        var sourceInstant = new DateTimeOffset(2026, 10, 30, 18, 15, 30, TimeSpan.FromHours(3))
            .AddTicks(1_234_567);
        var command = RecordCommand(series, price: long.MaxValue - 1) with
        {
            Source = new MarketQuoteSourceInput(
                "SYN-SOURCE_1",
                "Sentetik bülten ğüşıöç",
                "ref/2026-10-30#1",
                sourceInstant)
        };

        var root = await RecordAsync(database.CreateContext, "record", command);
        var replaced = await ReplaceAsync(
            database.CreateContext, "replace", ReplaceCommand(root, series, price: 1), Now.AddMinutes(1));
        var withdrawn = await WithdrawAsync(
            database.CreateContext, "withdraw", WithdrawCommand(replaced), Now.AddMinutes(2));
        var restored = await ReplaceAsync(
            database.CreateContext, "restore", ReplaceCommand(withdrawn, series, price: 7), Now.AddMinutes(3));

        // Every helper call opens its own context, so each read below is a restart.
        var first = await GetAsync(database.CreateContext, root);
        var observation = first.Observation;
        Assert.Equal(kind, observation.Series.Kind);
        Assert.Equal(series.AssetId, observation.Series.AssetId);
        Assert.Equal(series.ForeignCurrencyCode, observation.Series.ForeignCurrency?.Value);
        Assert.Equal(EffectiveDate, observation.EffectiveDate);
        Assert.Equal(MarketRevisionKind.Initial, observation.RevisionKind);
        Assert.Equal(command.Quote.Unit, observation.Quote!.Unit);
        Assert.Equal(command.Quote.CurrencyCode, observation.Quote.Currency.Value);
        Assert.Equal(command.Quote.PriceRawE8, observation.Quote.Price?.RawE8);
        Assert.Equal(command.Quote.BidRawE8, observation.Quote.Bid?.RawE8);
        Assert.Equal(command.Quote.AskRawE8, observation.Quote.Ask?.RawE8);
        Assert.Equal(MarketCaptureMethod.Manual, observation.CaptureMethod);
        Assert.Equal("SYN-SOURCE_1", observation.Source!.Code);
        Assert.Equal("Sentetik bülten ğüşıöç", observation.Source.Label);
        Assert.Equal("ref/2026-10-30#1", observation.Source.Reference);
        Assert.Equal(sourceInstant, observation.Source.ObservedAtUtc);
        Assert.Equal(TimeSpan.Zero, observation.Source.ObservedAtUtc!.Value.Offset);
        Assert.Equal(Now, observation.RecordedAtUtc);
        Assert.Null(observation.PredecessorId);
        Assert.Equal(replaced, first.SuccessorId);

        var middle = await GetAsync(database.CreateContext, withdrawn);
        Assert.Equal(MarketRevisionKind.Withdrawal, middle.Observation.RevisionKind);
        Assert.Equal("Synthetic withdrawal.", middle.Observation.Reason);
        Assert.Null(middle.Observation.Quote);
        Assert.Null(middle.Observation.Source);
        Assert.Equal(replaced, middle.Observation.PredecessorId);
        Assert.Equal(restored, middle.SuccessorId);

        var history = await ListAsync(database.CreateContext, series);
        Assert.Equal(
            [restored, withdrawn, replaced, root],
            history.Items.Select(item => item.Observation.Id));
        Assert.Equal([true, false, false, false], history.Items.Select(item => item.IsCurrent));
        Assert.Null(history.NextCursor);

        // One receipt per successful command, and the stored text is stable.
        Assert.Equal(4L, await CountAsync(database, "MarketObservationCommandReceipt"));
        Assert.Equal(
            "integer|2026-10-30|2026-10-30T15:15:30.1234567Z|2026-11-02T09:00:00.0000000Z",
            await database.ExecuteScalarAsync(
                """
                SELECT typeof(COALESCE(PriceE8, BidE8)) || '|' || EffectiveDate || '|'
                    || SourceObservedAtUtc || '|' || RecordedAtUtc
                FROM MarketObservation WHERE Id = $id;
                """,
                new SqliteParameter("$id", root.ToString("D"))));
    }

    [Fact]
    public async Task Retry_ReturnsItsOriginalRevisionAfterLaterRevisionsAndRestart()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        var root = await RecordAsync(database.CreateContext, "record", RecordCommand(Fund));
        var replaced = await ReplaceAsync(database.CreateContext, "replace", ReplaceCommand(root, Fund));
        await WithdrawAsync(database.CreateContext, "withdraw", WithdrawCommand(replaced));

        Assert.Equal(
            root,
            await RecordAsync(database.CreateContext, "record", RecordCommand(Fund), Now.AddDays(1)));
        Assert.Equal(
            replaced,
            await ReplaceAsync(database.CreateContext, "replace", ReplaceCommand(root, Fund), Now.AddDays(1)));
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => RecordAsync(database.CreateContext, "record", RecordCommand(Fund, price: 5)));
        // Replacement and withdrawal share one key scope.
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => WithdrawAsync(database.CreateContext, "replace", WithdrawCommand(root)));

        Assert.Equal(3L, await CountAsync(database, "MarketObservation"));
        Assert.Equal(3L, await CountAsync(database, "MarketObservationCommandReceipt"));
    }

    [Fact]
    public async Task Slots_AreIndependentPerHouseholdSeriesAndDate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        MarketSeriesInput[] all =
        [
            Fund,
            Fund with { AssetId = CoreLedgerTestData.OtherFundAssetId },
            Equity,
            Fx,
            Gold
        ];

        foreach (var series in all)
        {
            foreach (var household in new[] { CoreLedgerTestData.HouseholdId, CoreLedgerTestData.OtherHouseholdId })
            {
                foreach (var date in new[] { EffectiveDate, EffectiveDate.AddDays(-1) })
                {
                    await RecordAsync(
                        database.CreateContext,
                        $"{series.Kind}-{series.AssetId}-{date:O}",
                        RecordCommand(series, date, householdId: household));
                }
            }

            var refused = await Assert.ThrowsAsync<MarketObservationException>(
                () => RecordAsync(database.CreateContext, $"again-{series}", RecordCommand(series)));
            Assert.Equal(MarketObservationErrorCodes.SlotOccupied, refused.ErrorCode);

            var page = await ListAsync(database.CreateContext, series);
            Assert.Equal(2, page.Items.Count);
            Assert.All(
                page.Items,
                item => Assert.Equal(CoreLedgerTestData.HouseholdId, item.Observation.HouseholdId));
        }

        Assert.Equal(20L, await CountAsync(database, "MarketObservation"));

        var own = (await ListAsync(database.CreateContext, Gold)).Items[0].Observation.Id;
        var hidden = await Assert.ThrowsAsync<MarketObservationException>(
            () => GetAsync(database.CreateContext, own, CoreLedgerTestData.OtherHouseholdId));
        Assert.Equal(MarketObservationErrorCodes.NotFound, hidden.ErrorCode);
    }

    [Fact]
    public async Task History_PagesThroughTiesWithoutGapsOrDuplicates()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        var expected = new List<(DateOnly Date, string Id)>();

        // One clock instant makes the identity decide inside each date.
        for (var day = 0; day < 2; day++)
        {
            var date = EffectiveDate.AddDays(-day);
            var current = await RecordAsync(
                database.CreateContext, $"root-{day}", RecordCommand(Fx, date));
            expected.Add((date, current.ToString("D")));

            for (var index = 0; index < 29; index++)
            {
                current = await ReplaceAsync(
                    database.CreateContext, $"next-{day}-{index}", ReplaceCommand(current, Fx, index + 1));
                expected.Add((date, current.ToString("D")));
            }
        }

        var first = await ListAsync(database.CreateContext, Fx);
        var second = await ListAsync(database.CreateContext, Fx, first.NextCursor);

        Assert.Equal(50, first.Items.Count);
        Assert.Equal(10, second.Items.Count);
        Assert.Null(second.NextCursor);
        Assert.Equal(
            expected.OrderByDescending(item => item.Date)
                .ThenByDescending(item => item.Id, StringComparer.Ordinal)
                .Select(item => item.Id),
            first.Items.Concat(second.Items).Select(item => item.Observation.Id.ToString("D")));

        var mismatch = await Assert.ThrowsAsync<MarketObservationException>(
            () => ListAsync(database.CreateContext, Gold, first.NextCursor));
        Assert.Equal(MarketObservationErrorCodes.CursorScopeMismatch, mismatch.ErrorCode);
    }

    [Fact]
    public async Task FailedReceipt_RollsBackTheRevision()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        var observation = MarketObservation.Record(
            Guid.NewGuid(),
            CoreLedgerTestData.HouseholdId,
            MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk),
            EffectiveDate,
            MarketQuote.Create(MarketQuoteUnit.FineGram, new("TRY"), null, 1, 2),
            MarketQuoteSource.Create("SYN", "Synthetic", null, null),
            Now);

        await using (var context = database.CreateContext())
        {
            // An initial revision cannot carry a revise receipt.
            await Assert.ThrowsAsync<MarketObservationPersistenceException>(
                () => new EfCoreMarketObservationStore(context).TryCommitAsync(
                    new MarketObservationReceipt(
                        new MarketObservationCommandScope(
                            CoreLedgerTestData.HouseholdId,
                            MarketObservationOperationCodes.Revise,
                            "rollback"),
                        new CommandFingerprint("SHA256", 1, new string('a', 64)),
                        observation.Id,
                        Now),
                    observation));
        }

        Assert.Equal(0L, await CountAsync(database, "MarketObservation"));
        Assert.Equal(0L, await CountAsync(database, "MarketObservationCommandReceipt"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecordRace_CommitsOneRoot(bool sameKey)
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);

        var outcomes = await RaceAsync(
            database,
            (store, reads, writer) => new RecordMarketObservationUseCase(store, reads, Clock())
                .ExecuteAsync(sameKey ? "race" : $"race-{writer}", RecordCommand(Fx)));

        await AssertOneWinnerAsync(
            database, outcomes, sameKey, MarketObservationErrorCodes.SlotOccupied, expectedRevisions: 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevisionRace_KeepsTheChainUnbranched(bool sameKey)
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        var root = await RecordAsync(database.CreateContext, "root", RecordCommand(Gold));

        var outcomes = await RaceAsync(
            database,
            (store, reads, writer) => !sameKey && writer == 1
                ? new WithdrawMarketObservationUseCase(store, reads, Clock())
                    .ExecuteAsync("race-withdraw", WithdrawCommand(root))
                : new ReplaceMarketObservationUseCase(store, reads, Clock())
                    .ExecuteAsync("race", ReplaceCommand(root, Gold)));

        await AssertOneWinnerAsync(
            database, outcomes, sameKey, MarketObservationErrorCodes.RevisionNotCurrent, expectedRevisions: 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevisionCommittedBySameKeyBetweenLookupAndRead_IsReplayed(bool replace)
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        var root = await RecordAsync(database.CreateContext, "root", RecordCommand(Fx));
        var winner = Guid.Empty;

        Task<MarketObservationCommandResult> ExecuteAsync(
            IMarketObservationStore store,
            IMarketObservationReadStore reads)
            => replace
                ? new ReplaceMarketObservationUseCase(store, reads, Clock())
                    .ExecuteAsync("race", ReplaceCommand(root, Fx))
                : new WithdrawMarketObservationUseCase(store, reads, Clock())
                    .ExecuteAsync("race", WithdrawCommand(root));

        await using var context = database.CreateContext();
        var late = await ExecuteAsync(
            new EfCoreMarketObservationStore(context),
            new InterleavingReadStore(
                new EfCoreMarketObservationReadStore(context),
                async () =>
                {
                    await using var other = database.CreateContext();
                    winner = (await ExecuteAsync(
                        new EfCoreMarketObservationStore(other),
                        new EfCoreMarketObservationReadStore(other))).ObservationId;
                }));

        Assert.Equal(winner, late.ObservationId);
        Assert.Equal(2L, await CountAsync(database, "MarketObservation"));
        Assert.Equal(2L, await CountAsync(database, "MarketObservationCommandReceipt"));
    }

    [Fact]
    public async Task EveryCommand_LeavesLedgerEvidenceAndReconciliationRowsUnchanged()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var history = await ReconciliationTestData.SeedAsync(database.CreateContext);

        await using (var context = database.CreateContext())
        {
            await ReconciliationTestData.RunUseCase(context).ExecuteAsync(
                "market-unchanged",
                new Application.Reconciliation.RunReconciliationCommand(
                    CoreLedgerTestData.HouseholdId,
                    history.EvidenceId));
            await AddEquityAsync(context);
        }

        var before = await SnapshotOtherTablesAsync(database);
        Assert.Contains("ReconciliationItem:3", before, StringComparison.Ordinal);

        foreach (var kind in Enum.GetValues<MarketSeriesKind>())
        {
            var series = SeriesOf(kind);
            var root = await RecordAsync(database.CreateContext, $"record-{kind}", RecordCommand(series));
            Assert.Equal(before, await SnapshotOtherTablesAsync(database));
            var next = await ReplaceAsync(
                database.CreateContext, $"replace-{kind}", ReplaceCommand(root, series));
            Assert.Equal(before, await SnapshotOtherTablesAsync(database));
            await WithdrawAsync(database.CreateContext, $"withdraw-{kind}", WithdrawCommand(next));
            Assert.Equal(before, await SnapshotOtherTablesAsync(database));
        }
    }

    [Fact]
    public async Task StoredRevisionOutsideTheDomainShape_FailsClosed()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        var id = Guid.NewGuid();
        await MarketObservationDirectSqlGuardTests.InsertBlankLabelAsync(database, id);

        await Assert.ThrowsAsync<MarketObservationPersistenceException>(
            () => GetAsync(database.CreateContext, id));
    }

    internal static MarketSeriesInput SeriesOf(MarketSeriesKind kind)
        => kind switch
        {
            MarketSeriesKind.FundNav => Fund,
            MarketSeriesKind.EquityClose => Equity,
            MarketSeriesKind.FxRate => Fx,
            _ => Gold
        };

    private static async Task<IReadOnlyList<object>> RaceAsync(
        SqliteTestDatabase database,
        Func<IMarketObservationStore, IMarketObservationReadStore, int, Task<MarketObservationCommandResult>> execute)
    {
        var gate = new CommitGate(2);

        async Task<object> RunAsync(int writer)
        {
            await using var context = database.CreateContext();

            try
            {
                return (await execute(
                    new GatedStore(new EfCoreMarketObservationStore(context), gate),
                    new EfCoreMarketObservationReadStore(context),
                    writer)).ObservationId;
            }
            catch (MarketObservationException exception)
            {
                return exception;
            }
        }

        return await Task.WhenAll(
            Task.Run(() => RunAsync(0)),
            Task.Run(() => RunAsync(1)));
    }

    private static async Task AssertOneWinnerAsync(
        SqliteTestDatabase database,
        IReadOnlyList<object> outcomes,
        bool sameKey,
        string loserCode,
        long expectedRevisions)
    {
        var winners = outcomes.OfType<Guid>().ToArray();

        if (sameKey)
        {
            Assert.Equal(2, winners.Length);
            Assert.Equal(winners[0], winners[1]);
        }
        else
        {
            Assert.Single(winners);
            var refused = Assert.Single(outcomes.OfType<MarketObservationException>());
            Assert.Equal(loserCode, refused.ErrorCode);
            Assert.Equal(MarketObservationErrorCategory.Conflict, refused.Category);
        }

        Assert.Equal(expectedRevisions, await CountAsync(database, "MarketObservation"));
        Assert.Equal(expectedRevisions, await CountAsync(database, "MarketObservationCommandReceipt"));
    }

    /// <summary>
    /// Lets another writer commit after this request's receipt lookup and
    /// before it reads the expected revision.
    /// </summary>
    private sealed class InterleavingReadStore(
        IMarketObservationReadStore inner,
        Func<Task> beforeFind)
        : IMarketObservationReadStore
    {
        public Task<MarketSeriesReferences> FindSeriesReferencesAsync(
            Guid householdId,
            MarketSeries series,
            CancellationToken cancellationToken = default)
            => inner.FindSeriesReferencesAsync(householdId, series, cancellationToken);

        public async Task<MarketObservationRevision?> FindAsync(
            Guid householdId,
            Guid observationId,
            CancellationToken cancellationToken = default)
        {
            await beforeFind();
            return await inner.FindAsync(householdId, observationId, cancellationToken);
        }

        public Task<IReadOnlyList<MarketObservationRevision>> ListHistoryAsync(
            Guid householdId,
            MarketSeries series,
            int take,
            MarketObservationCursorKey? after,
            CancellationToken cancellationToken = default)
            => inner.ListHistoryAsync(householdId, series, take, after, cancellationToken);
    }

    private sealed class CommitGate(int writers)
    {
        private readonly TaskCompletionSource _open =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining = writers;

        internal Task ArriveAsync()
        {
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _open.SetResult();
            }

            return _open.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    /// <summary>
    /// Holds each writer after validation until both have passed it, so the
    /// loser is always decided by the database.
    /// </summary>
    private sealed class GatedStore(IMarketObservationStore inner, CommitGate gate)
        : IMarketObservationStore
    {
        public Task<MarketObservationReceipt?> FindReceiptAsync(
            MarketObservationCommandScope scope,
            CancellationToken cancellationToken = default)
            => inner.FindReceiptAsync(scope, cancellationToken);

        public async Task<MarketObservationCommitResult> TryCommitAsync(
            MarketObservationReceipt receipt,
            MarketObservation observation,
            CancellationToken cancellationToken = default)
        {
            await gate.ArriveAsync();
            return await inner.TryCommitAsync(receipt, observation, cancellationToken);
        }
    }
}
