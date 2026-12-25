using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.Evidence;
using WealthLedger.Domain.Evidence;
using WealthLedger.Infrastructure.Persistence;

namespace WealthLedger.Api.Tests;

/// <summary>
/// Follows a transaction to its linked evidence through the Ready UI.
/// </summary>
public sealed partial class TransactionEvidenceUiTests
{
    private const string MarkupLabel = "PRIVATE <b>Synthetic</b> & \"statement\"";
    private const string PrivateReference = "PRIVATE-EVIDENCE-REFERENCE";
    private const string PrivateNote = "PRIVATE evidence note.";
    private const string PrivateFileName = "private-statement.pdf";
    private const string EmptyText = "Bu işleme bağlı kanıt yok.";
    private const string MoreText = "bu işleme bağlı başka kanıtlar da var";
    private const string UnavailableText = "Bağlı kanıtlar şu anda okunamıyor.";
    private const string NoticeText = "işlemin doğru olduğunu kanıtlamaz";
    private const string SupersededText = "Yenisiyle değiştirildi";

    [Fact]
    public async Task Transaction_ListsLinkedEvidenceMetadataWithEscapedLabels()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var fixture = await factory.SeedReadyUiLedgerAsync();
        var original = await RecordAsync(
            factory,
            fixture.PurchaseTransactionId,
            MarkupLabel,
            new DateOnly(2026, 9, 6));
        var replacement = await RecordAsync(
            factory,
            fixture.PurchaseTransactionId,
            "Synthetic corrected statement",
            new DateOnly(2026, 9, 7),
            supersedes: original);
        var path = $"/ledger/{fixture.PurchaseTransactionId:D}";

        using var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();
        var section = EvidenceSection(html);
        var text = WebUtility.HtmlDecode(section);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(NoticeText, text);
        Assert.DoesNotContain("<b>", section);
        Assert.Contains(MarkupLabel, text);
        Assert.Contains("Hesap ekstresi · 06.09.2026", text);
        Assert.Contains("Hesap ekstresi · 07.09.2026", text);
        Assert.Equal([replacement, original], EvidenceIds(section));

        // Only the replaced record, listed second, carries the badge.
        Assert.Single(Regex.Matches(text, SupersededText));
        Assert.True(
            text.IndexOf(SupersededText, StringComparison.Ordinal)
            > text.IndexOf(original.ToString("D"), StringComparison.Ordinal));

        // Metadata only: no download, file name, reference or note.
        Assert.DoesNotContain("handler=Attachment", html);
        Assert.DoesNotContain(PrivateFileName, html);
        Assert.DoesNotContain(PrivateReference, html);
        Assert.DoesNotContain(PrivateNote, html);
        Assert.DoesNotContain("<form", section, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(MoreText, text);
        Assert.DoesNotContain(UnavailableText, text);

        // The link opens the evidence page, which links back.
        var (evidenceStatus, evidence) = await M010UiTestData.GetPageAsync(
            client,
            $"/reconcile/evidence/{original:D}");
        Assert.Equal(HttpStatusCode.OK, evidenceStatus);
        Assert.Contains($"href=\"{path}\"", evidence);

        AssertPrivateLogs(factory);
    }

    [Fact]
    public async Task Transaction_WithoutLinksExplainsHowEvidenceIsLinked()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var fixture = await factory.SeedReadyUiLedgerAsync();
        await RecordAsync(
            factory,
            fixture.PurchaseTransactionId,
            MarkupLabel,
            new DateOnly(2026, 9, 6));

        var (status, html) = await M010UiTestData.GetPageAsync(
            client,
            $"/ledger/{fixture.ContributionTransactionId:D}");
        var section = EvidenceSection(html);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(EmptyText, section);
        Assert.Contains(NoticeText, section);
        Assert.Empty(EvidenceIds(section));
        Assert.DoesNotContain(MoreText, section);
        Assert.DoesNotContain(UnavailableText, section);
    }

    [Fact]
    public async Task Transaction_SaysWhenMoreEvidenceExistsThanItShows()
    {
        const int limit = ListTransactionEvidenceUseCase.MaximumItems;
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var fixture = await factory.SeedReadyUiLedgerAsync();
        var path = $"/ledger/{fixture.PurchaseTransactionId:D}";
        var recorded = new List<Guid>();

        for (var index = 0; index < limit; index++)
        {
            recorded.Add(await RecordAsync(
                factory,
                fixture.PurchaseTransactionId,
                $"PRIVATE synthetic {index}",
                new DateOnly(2026, 8, 1).AddDays(index)));
        }

        var (_, full) = await M010UiTestData.GetPageAsync(client, path);
        recorded.Reverse();
        Assert.Equal(recorded, EvidenceIds(EvidenceSection(full)));
        Assert.DoesNotContain(MoreText, full);

        // One older record passes the limit and is the one left out.
        await RecordAsync(
            factory,
            fixture.PurchaseTransactionId,
            "PRIVATE oldest",
            new DateOnly(2026, 7, 31));
        var (_, truncated) = await M010UiTestData.GetPageAsync(client, path);
        var section = EvidenceSection(truncated);

        Assert.Equal(recorded, EvidenceIds(section));
        Assert.Contains($"En yeni tarihli {limit} kanıt gösteriliyor", section);
        Assert.Contains(MoreText, section);
        Assert.DoesNotContain("PRIVATE oldest", section);
    }

    [Theory]
    [InlineData(
        """
        DROP TRIGGER TR_EvidenceRecord_PreventUpdate;
        PRAGMA ignore_check_constraints = ON;
        UPDATE EvidenceRecord SET SourceKindCode = 'UNSUPPORTED';
        """)]
    [InlineData("DROP TABLE EvidenceTransactionLink;")]
    public async Task Transaction_KeepsTheLedgerExplanationWhenEvidenceCannotBeRead(
        string damage)
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var fixture = await factory.SeedReadyUiLedgerAsync();
        await RecordAsync(
            factory,
            fixture.PurchaseTransactionId,
            MarkupLabel,
            new DateOnly(2026, 9, 6));
        var path = $"/ledger/{fixture.PurchaseTransactionId:D}";
        var (_, healthy) = await M010UiTestData.GetPageAsync(client, path);

        await using (var context = factory.CreateDbContext())
        {
            await context.Database.OpenConnectionAsync();
            await context.Database.ExecuteSqlRawAsync(damage);
        }

        var (status, damaged) = await M010UiTestData.GetPageAsync(client, path);
        var section = EvidenceSection(damaged);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(LedgerPart(healthy), LedgerPart(damaged));
        Assert.Contains("SHELL-PURCHASE-REFERENCE", LedgerPart(damaged));
        Assert.Contains(UnavailableText, section);
        Assert.DoesNotContain(EmptyText, section);
        Assert.DoesNotContain("PRIVATE", damaged);
        Assert.DoesNotContain("UNSUPPORTED", damaged);
        M010UiTestData.AssertNoInternals(damaged);
        AssertPrivateLogs(factory);
    }

    /// <summary>
    /// Records evidence with private text and a retained file through the
    /// real use case, linked to one transaction.
    /// </summary>
    private static async Task<Guid> RecordAsync(
        WealthLedgerApiFactory factory,
        Guid transactionId,
        string label,
        DateOnly effectiveDate,
        Guid? supersedes = null)
    {
        await using var context = factory.CreateDbContext();
        var result = await new RecordEvidenceUseCase(
                new EfCoreEvidenceStore(context),
                TimeProvider.System)
            .ExecuteAsync(
                Guid.NewGuid().ToString("D"),
                new RecordEvidenceCommand(
                    factory.ReadySetup.HouseholdId,
                    EvidenceSourceKind.Statement,
                    effectiveDate,
                    label,
                    Reference: PrivateReference,
                    Note: PrivateNote,
                    SupersedesEvidenceId: supersedes,
                    TransactionIds: [transactionId],
                    Attachment: new EvidenceAttachmentUpload(
                        PrivateFileName,
                        EvidenceMediaType.Pdf,
                        "%PDF-1.7\n%synthetic\n%%EOF\n"u8.ToArray())));

        return result.EvidenceId;
    }

    private static void AssertPrivateLogs(WealthLedgerApiFactory factory)
    {
        var logs = string.Join(Environment.NewLine, factory.Logs.Messages);

        Assert.DoesNotContain("PRIVATE", logs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SELECT ", logs, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.DatabasePath, logs, StringComparison.OrdinalIgnoreCase);
    }

    private static string LedgerPart(string html)
        => html[..html.IndexOf(SectionStart, StringComparison.Ordinal)];

    private static string EvidenceSection(string html)
    {
        var start = html.IndexOf(SectionStart, StringComparison.Ordinal);
        Assert.True(start >= 0, "The page did not render its evidence section.");
        return html[start..html.IndexOf("</section>", start, StringComparison.Ordinal)];
    }

    private const string SectionStart =
        "<section class=\"flow\" aria-labelledby=\"linked-evidence-heading\">";

    private static IReadOnlyList<Guid> EvidenceIds(string section)
        => EvidenceLinkPattern()
            .Matches(section)
            .Select(match => Guid.Parse(match.Groups[1].Value))
            .ToArray();

    [GeneratedRegex(
        "href=\"/reconcile/evidence/([0-9a-f-]{36})\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex EvidenceLinkPattern();
}
