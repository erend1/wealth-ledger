using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.Evidence;
using WealthLedger.Domain.Evidence;
using WealthLedger.Domain.Ledger;
using WealthLedger.Infrastructure.Persistence;

namespace WealthLedger.Infrastructure.Tests.Persistence;

public sealed class EvidencePersistenceTests
{
    [Fact]
    public async Task MetadataOnlyEvidence_RoundTripsAfterRestartWithStableCodes()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid evidenceId;

        await using (var context = database.CreateContext())
        {
            evidenceId = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-metadata",
                EvidenceTestData.Command(
                    label: "Synthetic count",
                    institutionId: CoreLedgerTestData.InstitutionId,
                    accountId: CoreLedgerTestData.AccountId,
                    reference: "SYN-COUNT-1",
                    note: "Synthetic\nnote",
                    transactionIds: [fixture.SecondPostedId, fixture.FirstPostedId]) with
                {
                    SourceKind = EvidenceSourceKind.PhysicalCount
                })).EvidenceId;
        }

        await using var restarted = database.CreateContext();
        var detail = await new GetEvidenceUseCase(new EfCoreEvidenceReadStore(restarted))
            .ExecuteAsync(new GetEvidenceQuery(CoreLedgerTestData.HouseholdId, evidenceId));

        Assert.Equal(EvidenceSourceKind.PhysicalCount, detail.SourceKind);
        Assert.Equal(EvidenceTestData.EffectiveDate, detail.EffectiveDate);
        Assert.Equal("Synthetic count", detail.Label);
        Assert.Equal("SYN-COUNT-1", detail.Reference);
        Assert.Equal("Synthetic\nnote", detail.Note);
        Assert.Equal(EvidenceTestData.Now, detail.CreatedAtUtc);
        Assert.Equal(CoreLedgerTestData.InstitutionId, detail.Context.InstitutionId);
        Assert.Equal("TEST_INSTITUTION", detail.Context.InstitutionCode);
        Assert.Equal(CoreLedgerTestData.AccountId, detail.Context.AccountId);
        Assert.Equal("PRIMARY", detail.Context.AccountCode);
        Assert.Null(detail.Attachment);
        Assert.Null(detail.SupersededByEvidenceId);
        Assert.Equal(
            new[] { fixture.FirstPostedId, fixture.SecondPostedId }.Order(),
            detail.TransactionLinks.Select(x => x.TransactionId).Order());
        Assert.All(detail.TransactionLinks, link =>
        {
            Assert.Equal(TransactionType.Contribution, link.TransactionType);
            Assert.Equal(CoreLedgerTestData.ExecutionDate, link.ExecutionDate);
            Assert.Equal(EvidenceTestData.Now, link.LinkedAtUtc);
        });

        Assert.Equal(
            "PHYSICAL_COUNT|2026-09-30",
            Convert.ToString(await database.ExecuteScalarAsync(
                "SELECT SourceKindCode || '|' || EffectiveDate FROM EvidenceRecord WHERE Id = $id;",
                new SqliteParameter("$id", evidenceId.ToString("D")))));
    }

    [Fact]
    public async Task Attachment_RoundTripsByteForByteWithStableSha256()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid evidenceId;

        await using (var context = database.CreateContext())
        {
            evidenceId = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-attachment",
                EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
        }

        var expectedSha256 = EvidenceAttachment.ComputeSha256(EvidenceTestData.SyntheticPdf);

        Assert.Equal(
            $"PDF|blob|{EvidenceTestData.SyntheticPdf.Length}|{EvidenceTestData.SyntheticPdf.Length}|{expectedSha256}|synthetic-statement.pdf",
            Convert.ToString(await database.ExecuteScalarAsync(
                """
                SELECT MediaTypeCode || '|' || typeof(Content) || '|' || ByteLength
                    || '|' || length(Content) || '|' || Sha256 || '|' || FileName
                FROM EvidenceAttachment
                WHERE EvidenceId = $id;
                """,
                new SqliteParameter("$id", evidenceId.ToString("D")))));

        await using var restarted = database.CreateContext();
        var readStore = new EfCoreEvidenceReadStore(restarted);
        var content = await new GetEvidenceAttachmentContentUseCase(readStore)
            .ExecuteAsync(new GetEvidenceAttachmentContentQuery(
                CoreLedgerTestData.HouseholdId,
                evidenceId));
        var metadata = (await new GetEvidenceUseCase(readStore)
                .ExecuteAsync(new GetEvidenceQuery(CoreLedgerTestData.HouseholdId, evidenceId)))
            .Attachment!;

        Assert.Equal(EvidenceTestData.SyntheticPdf, content.Content.ToArray());
        Assert.Equal(expectedSha256, content.Sha256);
        Assert.Equal(expectedSha256, EvidenceAttachment.ComputeSha256(content.Content.Span));
        Assert.Equal(expectedSha256, metadata.Sha256);
        Assert.Equal(EvidenceTestData.SyntheticPdf.Length, metadata.ByteLength);
        Assert.Equal(EvidenceMediaType.Pdf, metadata.MediaType);
        Assert.Equal(EvidenceTestData.Now, metadata.CreatedAtUtc);
    }

    [Fact]
    public async Task Attachment_AcceptsExactlyTenMebibytes()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        var content = new byte[EvidenceAttachmentPolicy.MaximumByteLength];
        Array.Fill(content, (byte)'a');

        await using (var context = database.CreateContext())
        {
            await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-maximum",
                EvidenceTestData.Command(attachment: new EvidenceAttachmentUpload(
                    "maximum.txt",
                    EvidenceMediaType.PlainText,
                    content)));
        }

        Assert.Equal(
            10_485_760L,
            Convert.ToInt64(await database.ExecuteScalarAsync(
                "SELECT length(Content) FROM EvidenceAttachment;")));
    }

    [Fact]
    public async Task Replay_ReturnsOriginalAndRetainsOneCopy()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid first;
        Guid replay;

        await using (var context = database.CreateContext())
        {
            first = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-replay",
                EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
        }

        await using (var context = database.CreateContext())
        {
            replay = (await EvidenceTestData.RecordUseCase(context, EvidenceTestData.Now.AddHours(1))
                .ExecuteAsync(
                    "evidence-replay",
                    EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
        }

        await using (var context = database.CreateContext())
        {
            await Assert.ThrowsAsync<IdempotencyConflictException>(
                () => EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                    "evidence-replay",
                    EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload(
                        Encoding.ASCII.GetBytes("%PDF-1.7\n%different\n")))));
        }

        Assert.Equal(first, replay);
        Assert.Equal(1L, await CountAsync(database, "EvidenceRecord"));
        Assert.Equal(1L, await CountAsync(database, "EvidenceAttachment"));
        Assert.Equal(1L, await CountAsync(database, "EvidenceCommandReceipt"));
    }

    [Fact]
    public async Task ConcurrentEquivalentRecords_RetainOneCopy()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        await using var firstContext = database.CreateContext();
        await using var secondContext = database.CreateContext();
        using var start = new SemaphoreSlim(0, 2);

        async Task<Guid> RecordAsync(WealthLedgerDbContext context)
        {
            await start.WaitAsync();
            return (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-race",
                EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
        }

        var first = Task.Run(() => RecordAsync(firstContext));
        var second = Task.Run(() => RecordAsync(secondContext));
        start.Release(2);
        var results = await Task.WhenAll(first, second);

        Assert.Equal(results[0], results[1]);
        Assert.Equal(1L, await CountAsync(database, "EvidenceRecord"));
        Assert.Equal(1L, await CountAsync(database, "EvidenceAttachment"));
    }

    [Fact]
    public async Task LostRace_ReturnsTheWinnerEvenWhenSupersessionCollidesFirst()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid original;
        Guid winner;

        await using (var context = database.CreateContext())
        {
            original = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-race-original",
                EvidenceTestData.Command())).EvidenceId;
            winner = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-race-supersede",
                EvidenceTestData.Command(supersedesEvidenceId: original))).EvidenceId;
        }

        // The loser validated before the winner committed, so it reaches the
        // store with the same scope and its own superseding record.
        await using var loserContext = database.CreateContext();
        var loser = EvidenceRecord.Create(
            Guid.NewGuid(),
            CoreLedgerTestData.HouseholdId,
            EvidenceSourceKind.Statement,
            EvidenceTestData.EffectiveDate,
            "Synthetic statement",
            EvidenceTestData.Now.AddMinutes(1),
            supersedesEvidenceId: original);
        var result = await new EfCoreEvidenceStore(loserContext).TryCommitAsync(
            LoserReceipt("evidence-race-supersede", loser),
            loser);

        Assert.False(result.WasCommitted);
        Assert.Equal(winner, result.Receipt.EvidenceId);
        Assert.Equal(2L, await CountAsync(database, "EvidenceRecord"));
    }

    [Fact]
    public async Task LostRace_ReceiptCollisionReturnsTheWinnerAndRollsBackTheLoser()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid winner;

        await using (var context = database.CreateContext())
        {
            winner = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-race-receipt",
                EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
        }

        await using var loserContext = database.CreateContext();
        var loser = EvidenceRecord.Create(
            Guid.NewGuid(),
            CoreLedgerTestData.HouseholdId,
            EvidenceSourceKind.Statement,
            EvidenceTestData.EffectiveDate,
            "Synthetic statement",
            EvidenceTestData.Now.AddMinutes(1),
            attachment: EvidenceAttachment.Create(
                "synthetic-statement.pdf",
                EvidenceMediaType.Pdf,
                EvidenceTestData.SyntheticPdf));
        var result = await new EfCoreEvidenceStore(loserContext).TryCommitAsync(
            LoserReceipt("evidence-race-receipt", loser),
            loser);

        Assert.False(result.WasCommitted);
        Assert.Equal(winner, result.Receipt.EvidenceId);
        Assert.Equal(1L, await CountAsync(database, "EvidenceRecord"));
        Assert.Equal(1L, await CountAsync(database, "EvidenceAttachment"));
    }

    [Fact]
    public async Task SupersessionCollisionUnderAnotherKeyIsAConflict()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid original;

        await using (var context = database.CreateContext())
        {
            original = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-conflict-original",
                EvidenceTestData.Command())).EvidenceId;
            await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-conflict-first",
                EvidenceTestData.Command(supersedesEvidenceId: original));
        }

        await using var loserContext = database.CreateContext();
        var loser = EvidenceRecord.Create(
            Guid.NewGuid(),
            CoreLedgerTestData.HouseholdId,
            EvidenceSourceKind.Statement,
            EvidenceTestData.EffectiveDate,
            "Synthetic other replacement",
            EvidenceTestData.Now.AddMinutes(1),
            supersedesEvidenceId: original);

        var exception = await Assert.ThrowsAsync<EvidenceException>(
            () => new EfCoreEvidenceStore(loserContext).TryCommitAsync(
                LoserReceipt("evidence-conflict-second", loser),
                loser));

        Assert.Equal(EvidenceErrorCodes.SupersessionInvalid, exception.ErrorCode);
        Assert.Equal(EvidenceErrorCategory.Conflict, exception.Category);
    }

    [Theory]
    [InlineData("evidence-late", "Synthetic statement", null)]
    [InlineData("evidence-late", "Synthetic other statement", typeof(IdempotencyConflictException))]
    [InlineData("evidence-other", "Synthetic statement", typeof(EvidenceException))]
    public async Task SupersessionCommittedBetweenLookupAndRead_ReplaysOnlyTheSameCommand(
        string lateKey,
        string lateLabel,
        Type? expectedFailure)
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid original;
        var winner = Guid.Empty;

        await using (var context = database.CreateContext())
        {
            original = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-late-original",
                EvidenceTestData.Command())).EvidenceId;
        }

        RecordEvidenceCommand Replacement(string label)
            => EvidenceTestData.Command(
                label: label,
                supersedesEvidenceId: original,
                transactionIds: [fixture.FirstPostedId],
                attachment: EvidenceTestData.PdfUpload());

        await using var lateContext = database.CreateContext();
        var late = new RecordEvidenceUseCase(
            new InterleavingEvidenceStore(
                new EfCoreEvidenceStore(lateContext),
                async () =>
                {
                    await using var context = database.CreateContext();
                    winner = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                        "evidence-late",
                        Replacement("Synthetic statement"))).EvidenceId;
                }),
            new EvidenceTestData.FixedTimeProvider(EvidenceTestData.Now.AddMinutes(1)));

        if (expectedFailure is null)
        {
            var result = await late.ExecuteAsync(lateKey, Replacement(lateLabel));
            Assert.Equal(winner, result.EvidenceId);
        }
        else
        {
            var failure = await Assert.ThrowsAsync(
                expectedFailure,
                () => late.ExecuteAsync(lateKey, Replacement(lateLabel)));

            if (failure is EvidenceException refused)
            {
                Assert.Equal(EvidenceErrorCodes.SupersessionInvalid, refused.ErrorCode);
                Assert.Equal(EvidenceErrorCategory.Conflict, refused.Category);
            }
        }

        // Only the original record and the winner's replacement are retained.
        Assert.NotEqual(Guid.Empty, winner);
        Assert.Equal(2L, await CountAsync(database, "EvidenceRecord"));
        Assert.Equal(1L, await CountAsync(database, "EvidenceAttachment"));
        Assert.Equal(1L, await CountAsync(database, "EvidenceTransactionLink"));
        Assert.Equal(2L, await CountAsync(database, "EvidenceCommandReceipt"));
    }

    [Fact]
    public async Task AttachmentContent_FailsClosedForMarkupStoredAsPdf()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        var evidenceId = Guid.NewGuid();
        var markup = Encoding.UTF8.GetBytes("<html><script></script></html>");

        // A row written outside the Application with a self-consistent digest.
        await database.ExecuteNonQueryAsync(
            """
            INSERT INTO EvidenceRecord (
                Id, HouseholdId, SourceKindCode, EffectiveDate, Label, CreatedAtUtc)
            VALUES ($id, $household, 'RECEIPT', '2026-09-30', 'Synthetic', '2026-10-01T09:00:00.0000000Z');
            INSERT INTO EvidenceAttachment (
                EvidenceId, FileName, MediaTypeCode, ByteLength, Sha256, Content, CreatedAtUtc)
            VALUES ($id, 'disguised.pdf', 'PDF', $length, $sha, $content, '2026-10-01T09:00:00.0000000Z');
            """,
            new SqliteParameter("$id", evidenceId.ToString("D")),
            new SqliteParameter("$household", CoreLedgerTestData.HouseholdId.ToString("D")),
            new SqliteParameter("$length", markup.Length),
            new SqliteParameter("$sha", EvidenceAttachment.ComputeSha256(markup)),
            new SqliteParameter("$content", markup));

        await using var context = database.CreateContext();
        var exception = await Assert.ThrowsAsync<EvidenceException>(
            () => new GetEvidenceAttachmentContentUseCase(new EfCoreEvidenceReadStore(context))
                .ExecuteAsync(new GetEvidenceAttachmentContentQuery(
                    CoreLedgerTestData.HouseholdId,
                    evidenceId)));

        Assert.Equal(EvidenceErrorCodes.AttachmentIntegrityFailed, exception.ErrorCode);
    }

    [Fact]
    public async Task Linking_AddsOnlyNewLinksAndLeavesLedgerRowsUntouched()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        var ledgerBefore = await SnapshotLedgerAsync(database);
        Guid evidenceId;

        await using (var context = database.CreateContext())
        {
            evidenceId = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-link",
                EvidenceTestData.Command(transactionIds: [fixture.FirstPostedId]))).EvidenceId;
        }

        LinkEvidenceTransactionsResult result;

        await using (var context = database.CreateContext())
        {
            result = await EvidenceTestData.LinkUseCase(context, EvidenceTestData.Now.AddHours(2))
                .ExecuteAsync(new LinkEvidenceTransactionsCommand(
                    CoreLedgerTestData.HouseholdId,
                    evidenceId,
                    [fixture.FirstPostedId, fixture.SecondPostedId]));
        }

        await using (var context = database.CreateContext())
        {
            var invalid = await Assert.ThrowsAsync<EvidenceException>(
                () => EvidenceTestData.LinkUseCase(context).ExecuteAsync(
                    new LinkEvidenceTransactionsCommand(
                        CoreLedgerTestData.HouseholdId,
                        evidenceId,
                        [fixture.DraftId, fixture.OtherHouseholdPostedId])));
            Assert.Equal(EvidenceErrorCodes.TransactionLinkInvalid, invalid.ErrorCode);
        }

        Assert.Equal(1, result.AddedCount);
        Assert.Equal(1, result.AlreadyLinkedCount);
        Assert.Equal(2L, await CountAsync(database, "EvidenceTransactionLink"));
        Assert.Equal(
            "2026-10-01T11:00:00.0000000Z",
            Convert.ToString(await database.ExecuteScalarAsync(
                "SELECT LinkedAtUtc FROM EvidenceTransactionLink WHERE LedgerTransactionId = $id;",
                new SqliteParameter("$id", fixture.SecondPostedId.ToString("D")))));
        Assert.Equal(ledgerBefore, await SnapshotLedgerAsync(database));
    }

    [Fact]
    public async Task Linking_StopsAtTheRecordCapEvenUnderConcurrentWriters()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        var postedIds = new List<Guid> { fixture.FirstPostedId, fixture.SecondPostedId };

        for (var index = 0; index < 500; index++)
        {
            postedIds.Add(await EvidenceTestData.PostContributionAsync(
                database.CreateContext,
                $"evidence-cap-{index}",
                CoreLedgerTestData.HouseholdId,
                CoreLedgerTestData.PortfolioId,
                CoreLedgerTestData.AccountId,
                100 + index));
        }

        Guid evidenceId;

        await using (var context = database.CreateContext())
        {
            evidenceId = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-cap",
                EvidenceTestData.Command(transactionIds: postedIds.Take(100).ToArray()))).EvidenceId;
        }

        // 100 recorded, then 399 more: one short of the cap.
        foreach (var batch in postedIds.Skip(100).Take(399).Chunk(100))
        {
            await using var context = database.CreateContext();
            await EvidenceTestData.LinkUseCase(context).ExecuteAsync(
                new LinkEvidenceTransactionsCommand(
                    CoreLedgerTestData.HouseholdId,
                    evidenceId,
                    batch));
        }

        Assert.Equal(499L, await CountAsync(database, "EvidenceTransactionLink"));

        // Two writers race for the last slot with different transactions.
        await using var firstContext = database.CreateContext();
        await using var secondContext = database.CreateContext();
        using var start = new SemaphoreSlim(0, 2);

        async Task<Exception?> LinkAsync(WealthLedgerDbContext context, Guid transactionId)
        {
            await start.WaitAsync();

            try
            {
                await EvidenceTestData.LinkUseCase(context).ExecuteAsync(
                    new LinkEvidenceTransactionsCommand(
                        CoreLedgerTestData.HouseholdId,
                        evidenceId,
                        [transactionId]));
                return null;
            }
            catch (EvidenceException exception)
            {
                return exception;
            }
        }

        var first = Task.Run(() => LinkAsync(firstContext, postedIds[499]));
        var second = Task.Run(() => LinkAsync(secondContext, postedIds[500]));
        start.Release(2);
        var outcomes = await Task.WhenAll(first, second);

        var refused = Assert.IsType<EvidenceException>(Assert.Single(outcomes, outcome => outcome is not null));
        Assert.Equal(EvidenceErrorCodes.TransactionLinkLimitExceeded, refused.ErrorCode);
        Assert.Equal(EvidenceErrorCategory.Validation, refused.Category);
        Assert.Equal(500L, await CountAsync(database, "EvidenceTransactionLink"));

        await using (var context = database.CreateContext())
        {
            // A new transaction is refused and rolled back...
            var overCap = await Assert.ThrowsAsync<EvidenceException>(
                () => EvidenceTestData.LinkUseCase(context).ExecuteAsync(
                    new LinkEvidenceTransactionsCommand(
                        CoreLedgerTestData.HouseholdId,
                        evidenceId,
                        [postedIds[0], postedIds[501]])));
            Assert.Equal(EvidenceErrorCodes.TransactionLinkLimitExceeded, overCap.ErrorCode);

            // ...while relinking existing transactions stays a no-op.
            var relinked = await EvidenceTestData.LinkUseCase(context).ExecuteAsync(
                new LinkEvidenceTransactionsCommand(
                    CoreLedgerTestData.HouseholdId,
                    evidenceId,
                    postedIds.Take(100).ToArray()));
            Assert.Equal((0, 100), (relinked.AddedCount, relinked.AlreadyLinkedCount));
        }

        Assert.Equal(500L, await CountAsync(database, "EvidenceTransactionLink"));
    }

    [Fact]
    public async Task Supersession_PreservesTheOriginalAndFormsOneChain()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var fixture = await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid original;
        Guid replacement;

        await using (var context = database.CreateContext())
        {
            original = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-original",
                EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
            replacement = (await EvidenceTestData.RecordUseCase(context, EvidenceTestData.Now.AddHours(1))
                .ExecuteAsync(
                    "evidence-replacement",
                    EvidenceTestData.Command(
                        label: "Synthetic corrected statement",
                        supersedesEvidenceId: original,
                        attachment: new EvidenceAttachmentUpload(
                            "corrected.csv",
                            EvidenceMediaType.Csv,
                            EvidenceTestData.SyntheticCsv)))).EvidenceId;
        }

        await using (var context = database.CreateContext())
        {
            var second = await Assert.ThrowsAsync<EvidenceException>(
                () => EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                    "evidence-second-replacement",
                    EvidenceTestData.Command(supersedesEvidenceId: original)));
            var link = await Assert.ThrowsAsync<EvidenceException>(
                () => EvidenceTestData.LinkUseCase(context).ExecuteAsync(
                    new LinkEvidenceTransactionsCommand(
                        CoreLedgerTestData.HouseholdId,
                        original,
                        [fixture.FirstPostedId])));

            Assert.Equal(EvidenceErrorCodes.SupersessionInvalid, second.ErrorCode);
            Assert.Equal(EvidenceErrorCategory.Conflict, second.Category);
            Assert.Equal(EvidenceErrorCodes.Superseded, link.ErrorCode);
        }

        await using var restarted = database.CreateContext();
        var readStore = new EfCoreEvidenceReadStore(restarted);
        var originalDetail = await new GetEvidenceUseCase(readStore)
            .ExecuteAsync(new GetEvidenceQuery(CoreLedgerTestData.HouseholdId, original));
        var originalContent = await new GetEvidenceAttachmentContentUseCase(readStore)
            .ExecuteAsync(new GetEvidenceAttachmentContentQuery(CoreLedgerTestData.HouseholdId, original));
        var replacementDetail = await new GetEvidenceUseCase(readStore)
            .ExecuteAsync(new GetEvidenceQuery(CoreLedgerTestData.HouseholdId, replacement));

        Assert.Equal(replacement, originalDetail.SupersededByEvidenceId);
        Assert.Equal("Synthetic statement", originalDetail.Label);
        Assert.Equal(EvidenceTestData.SyntheticPdf, originalContent.Content.ToArray());
        Assert.Equal(original, replacementDetail.SupersedesEvidenceId);
        Assert.Equal(EvidenceMediaType.Csv, replacementDetail.Attachment!.MediaType);
    }

    [Fact]
    public async Task List_PagesDeterministicallyAcrossTiesWithoutDuplicatesOrGaps()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        var expected = new List<(DateOnly Date, DateTimeOffset CreatedAt, Guid Id)>();

        await using (var context = database.CreateContext())
        {
            // Two dates, two creation times per date, and same-time ties.
            for (var index = 0; index < 7; index++)
            {
                var date = new DateOnly(2026, 9, 20 + (index % 2));
                var createdAt = EvidenceTestData.Now.AddMinutes(index % 3 == 0 ? 0 : 5);
                var id = (await EvidenceTestData.RecordUseCase(context, createdAt).ExecuteAsync(
                    $"evidence-page-{index}",
                    EvidenceTestData.Command(
                        label: $"Synthetic {index}",
                        effectiveDate: date))).EvidenceId;
                expected.Add((date, createdAt, id));
            }

            await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-other-household",
                EvidenceTestData.Command(householdId: CoreLedgerTestData.OtherHouseholdId));
        }

        var ordered = expected
            .OrderByDescending(x => x.Date)
            .ThenByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id.ToString("D"), StringComparer.Ordinal)
            .Select(x => x.Id)
            .ToArray();
        var seen = new List<Guid>();
        string? cursor = null;
        var pages = 0;

        await using var restarted = database.CreateContext();
        var useCase = new ListEvidenceUseCase(new EfCoreEvidenceReadStore(restarted));

        do
        {
            var page = await useCase.ExecuteAsync(
                new ListEvidenceQuery(CoreLedgerTestData.HouseholdId, PageSize: 3, Cursor: cursor));
            seen.AddRange(page.Items.Select(x => x.EvidenceId));
            Assert.All(page.Items, item => Assert.Equal(CoreLedgerTestData.HouseholdId, item.HouseholdId));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null && pages < 10);

        Assert.Equal(ordered, seen);
        Assert.Equal(3, pages);
    }

    [Fact]
    public async Task Reads_AreHouseholdScoped()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid evidenceId;

        await using (var context = database.CreateContext())
        {
            evidenceId = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-scope",
                EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
        }

        await using var restarted = database.CreateContext();
        var readStore = new EfCoreEvidenceReadStore(restarted);
        var detail = await Assert.ThrowsAsync<EvidenceException>(
            () => new GetEvidenceUseCase(readStore).ExecuteAsync(
                new GetEvidenceQuery(CoreLedgerTestData.OtherHouseholdId, evidenceId)));
        var content = await Assert.ThrowsAsync<EvidenceException>(
            () => new GetEvidenceAttachmentContentUseCase(readStore).ExecuteAsync(
                new GetEvidenceAttachmentContentQuery(CoreLedgerTestData.OtherHouseholdId, evidenceId)));
        var list = await new ListEvidenceUseCase(readStore).ExecuteAsync(
            new ListEvidenceQuery(CoreLedgerTestData.OtherHouseholdId));

        Assert.Equal(EvidenceErrorCodes.NotFound, detail.ErrorCode);
        Assert.Equal(EvidenceErrorCodes.AttachmentNotFound, content.ErrorCode);
        Assert.Empty(list.Items);
    }

    [Fact]
    public async Task Record_RejectsCrossHouseholdOrMismatchedContextAgainstRealMasters()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        await using var context = database.CreateContext();
        var useCase = EvidenceTestData.RecordUseCase(context);

        var crossHousehold = await Assert.ThrowsAsync<EvidenceException>(
            () => useCase.ExecuteAsync(
                "evidence-cross",
                EvidenceTestData.Command(accountId: CoreLedgerTestData.OtherAccountId)));
        var mismatch = await Assert.ThrowsAsync<EvidenceException>(
            () => useCase.ExecuteAsync(
                "evidence-mismatch",
                EvidenceTestData.Command(
                    institutionId: EvidenceTestData.SecondInstitutionId,
                    accountId: CoreLedgerTestData.AccountId)));

        Assert.Equal(EvidenceErrorCodes.ContextNotFound, crossHousehold.ErrorCode);
        Assert.Equal(EvidenceErrorCodes.ContextMismatch, mismatch.ErrorCode);
        Assert.Equal(0L, await CountAsync(database, "EvidenceRecord"));
    }

    [Fact]
    public async Task AttachmentContent_FailsClosedWhenStoredBytesAreAltered()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await EvidenceTestData.SeedAsync(database.CreateContext);
        Guid evidenceId;

        await using (var context = database.CreateContext())
        {
            evidenceId = (await EvidenceTestData.RecordUseCase(context).ExecuteAsync(
                "evidence-tamper",
                EvidenceTestData.Command(attachment: EvidenceTestData.PdfUpload()))).EvidenceId;
        }

        // Simulates storage corruption: the guard must be removed first,
        // because ordinary SQL cannot rewrite retained bytes.
        var altered = EvidenceTestData.SyntheticPdf.ToArray();
        altered[^2] ^= 0x01;
        await database.ExecuteNonQueryAsync(
            """
            DROP TRIGGER TR_EvidenceAttachment_PreventUpdate;
            UPDATE EvidenceAttachment SET Content = $content WHERE EvidenceId = $id;
            """,
            new SqliteParameter("$content", altered),
            new SqliteParameter("$id", evidenceId.ToString("D")));

        await using var restarted = database.CreateContext();
        var exception = await Assert.ThrowsAsync<EvidenceException>(
            () => new GetEvidenceAttachmentContentUseCase(new EfCoreEvidenceReadStore(restarted))
                .ExecuteAsync(new GetEvidenceAttachmentContentQuery(
                    CoreLedgerTestData.HouseholdId,
                    evidenceId)));

        Assert.Equal(EvidenceErrorCodes.AttachmentIntegrityFailed, exception.ErrorCode);
        Assert.Equal(EvidenceErrorCategory.Integrity, exception.Category);
    }

    private static EvidenceCommandReceipt LoserReceipt(
        string idempotencyKey,
        EvidenceRecord record)
        => new(
            new EvidenceCommandScope(
                record.HouseholdId,
                EvidenceOperationCodes.RecordEvidence,
                idempotencyKey),
            new CommandFingerprint("SHA256", 1, new string('0', 64)),
            record.Id,
            record.CreatedAtUtc);

    private static async Task<long> CountAsync(SqliteTestDatabase database, string table)
        => Convert.ToInt64(await database.ExecuteScalarAsync(
            $"SELECT COUNT(*) FROM \"{table}\";"));

    private static async Task<string> SnapshotLedgerAsync(SqliteTestDatabase database)
    {
        await using var context = database.CreateContext();
        var rows = await context.LedgerTransactions
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Status, x.PostedAtUtc, x.ExternalReference, x.Note })
            .ToListAsync();
        var entries = await context.TransactionEntries
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.QuantityDeltaE8 })
            .ToListAsync();

        return string.Join(';', rows) + "#" + string.Join(';', entries);
    }

    /// <summary>
    /// Lets another writer commit after this request's receipt lookup and
    /// before it reads the evidence record it supersedes.
    /// </summary>
    private sealed class InterleavingEvidenceStore(
        IEvidenceStore inner,
        Func<Task> beforeFindEvidence)
        : IEvidenceStore
    {
        public async Task<EvidenceRecordReference?> FindEvidenceAsync(
            Guid evidenceId,
            CancellationToken cancellationToken = default)
        {
            await beforeFindEvidence();
            return await inner.FindEvidenceAsync(evidenceId, cancellationToken);
        }

        public Task<bool> HouseholdExistsAsync(
            Guid householdId,
            CancellationToken cancellationToken = default)
            => inner.HouseholdExistsAsync(householdId, cancellationToken);

        public Task<bool> InstitutionExistsAsync(
            Guid institutionId,
            CancellationToken cancellationToken = default)
            => inner.InstitutionExistsAsync(institutionId, cancellationToken);

        public Task<EvidenceAccountReference?> FindAccountAsync(
            Guid accountId,
            CancellationToken cancellationToken = default)
            => inner.FindAccountAsync(accountId, cancellationToken);

        public Task<IReadOnlyList<EvidenceTransactionReference>> FindTransactionsAsync(
            IReadOnlyCollection<Guid> transactionIds,
            CancellationToken cancellationToken = default)
            => inner.FindTransactionsAsync(transactionIds, cancellationToken);

        public Task<EvidenceCommandReceipt?> FindReceiptAsync(
            EvidenceCommandScope scope,
            CancellationToken cancellationToken = default)
            => inner.FindReceiptAsync(scope, cancellationToken);

        public Task<EvidenceCommitResult> TryCommitAsync(
            EvidenceCommandReceipt receipt,
            EvidenceRecord record,
            CancellationToken cancellationToken = default)
            => inner.TryCommitAsync(receipt, record, cancellationToken);

        public Task<int> AddTransactionLinksAsync(
            IReadOnlyCollection<EvidenceTransactionLink> links,
            CancellationToken cancellationToken = default)
            => inner.AddTransactionLinksAsync(links, cancellationToken);

        public Task<EvidenceObservationReferences> FindObservationReferencesAsync(
            IReadOnlyCollection<Guid> portfolioIds,
            IReadOnlyCollection<Guid> accountIds,
            IReadOnlyCollection<Guid> assetIds,
            CancellationToken cancellationToken = default)
            => inner.FindObservationReferencesAsync(
                portfolioIds,
                accountIds,
                assetIds,
                cancellationToken);

        public Task<IReadOnlyList<EvidenceObservation>> ListObservationsAsync(
            Guid evidenceId,
            CancellationToken cancellationToken = default)
            => inner.ListObservationsAsync(evidenceId, cancellationToken);

        public Task<int> AddObservationsAsync(
            Guid evidenceId,
            IReadOnlyCollection<EvidenceObservation> observations,
            CancellationToken cancellationToken = default)
            => inner.AddObservationsAsync(evidenceId, observations, cancellationToken);
    }
}
