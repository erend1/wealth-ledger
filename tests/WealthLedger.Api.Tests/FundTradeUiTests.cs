using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Domain.Ledger;

namespace WealthLedger.Api.Tests;

/// <summary>
/// Drives the M008 workflows through the real UI host.
/// </summary>
public sealed partial class FundTradeUiTests
{
    [Fact]
    public async Task Purchase_ReviewWritesNothingThenPostRedirectsToReceipt()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        var page = await GetFormAsync(client, "/record/fund-purchase");
        var form = PurchaseForm(factory, page);

        using var review = await client.PostAsync(
            "/record/fund-purchase?handler=Review",
            new FormUrlEncodedContent(form));

        var reviewHtml = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, review.StatusCode);
        Assert.Contains("Ekonomik etki", reviewHtml);

        // Preview must leave the database exactly as it found it.
        await using (var previewContext = factory.CreateDbContext())
        {
            Assert.Equal(
                0,
                await previewContext.LedgerTransactions
                    .CountAsync(x => x.Type == TransactionType.Buy));

            Assert.Equal(
                0,
                await previewContext.CommandReceipts.CountAsync(x =>
                    x.OperationCode
                        == LedgerOperationCodes.RecordFundPurchase));
        }

        form["__RequestVerificationToken"] = TokenFrom(reviewHtml);

        using var post = await client.PostAsync(
            "/record/fund-purchase?handler=Post",
            new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        var receiptPath =
            Assert.IsType<Uri>(post.Headers.Location).OriginalString;

        Assert.Matches(
            @"^/record/fund-trade/[0-9a-f-]{36}/receipt$",
            receiptPath);

        using var receipt = await client.GetAsync(receiptPath);
        var receiptHtml = WebUtility.HtmlDecode(
            await receipt.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        Assert.Contains("Kaydedildi", receiptHtml);
        Assert.Contains("Açılan lot", receiptHtml);

        // Refreshing a receipt must never create a second transaction.
        using var refreshed = await client.GetAsync(receiptPath);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);

        await using var context = factory.CreateDbContext();

        Assert.Equal(
            1,
            await context.LedgerTransactions
                .CountAsync(x => x.Type == TransactionType.Buy));
    }

    [Fact]
    public async Task Purchase_WithoutProvenance_IsRefusedAndWritesNothing()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        var page = await GetFormAsync(client, "/record/fund-purchase");
        var form = PurchaseForm(factory, page);

        form["Input.ExternalReference"] = string.Empty;
        form["Input.Note"] = string.Empty;

        using var review = await client.PostAsync(
            "/record/fund-purchase?handler=Review",
            new FormUrlEncodedContent(form));

        var html = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        Assert.Equal(
            HttpStatusCode.UnprocessableEntity,
            review.StatusCode);

        Assert.Contains("referans numarası veya açıklama", html);

        await using var context = factory.CreateDbContext();

        Assert.Equal(
            0,
            await context.LedgerTransactions
                .CountAsync(x => x.Type == TransactionType.Buy));
    }

    [Fact]
    public async Task Purchase_UnexplainedDiscrepancy_RequiresANote()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        var page = await GetFormAsync(client, "/record/fund-purchase");
        var form = PurchaseForm(factory, page);

        // Ten units at ten lira is a hundred; entering five hundred is a
        // difference no rounding can explain.
        form["Input.CashConsideration"] = "500";
        form["Input.Note"] = string.Empty;
        form["Input.ExternalReference"] = "REF-DISCREPANCY";

        using var review = await client.PostAsync(
            "/record/fund-purchase?handler=Review",
            new FormUrlEncodedContent(form));

        var html = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        Assert.Equal(
            HttpStatusCode.UnprocessableEntity,
            review.StatusCode);

        Assert.Contains("farkın nedenini", html);

        // The same figures post once the difference is explained.
        form["__RequestVerificationToken"] = TokenFrom(html);
        form["Input.Note"] = "Broker ekstresinde düzeltme uygulandı.";

        using var explained = await client.PostAsync(
            "/record/fund-purchase?handler=Review",
            new FormUrlEncodedContent(form));

        var explainedHtml = WebUtility.HtmlDecode(
            await explained.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, explained.StatusCode);

        // The entered fact is preserved, not normalized towards the price.
        Assert.Contains("500,00 TRY", explainedHtml);
        Assert.Contains("100,00 TRY", explainedHtml);
    }

    [Fact]
    public async Task Sale_ReviewShowsFifoPlanAndPostConsumesIt()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        await PostPurchaseAsync(factory, client, quantity: "10", note: "İlk alım.");

        var page = await GetFormAsync(client, "/record/fund-sale");
        var form = SaleForm(factory, page, quantity: "4");

        using var review = await client.PostAsync(
            "/record/fund-sale?handler=Review",
            new FormUrlEncodedContent(form));

        var reviewHtml = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, review.StatusCode);
        Assert.Contains("Kullanılacak lotlar", reviewHtml);
        Assert.Contains("Gerçekleşen alım maliyeti", reviewHtml);
        Assert.Contains("ADR009_CUMULATIVE_ROUND_HALF_TO_EVEN_V1", reviewHtml);

        await using (var previewContext = factory.CreateDbContext())
        {
            Assert.Equal(
                0,
                await previewContext.LedgerTransactions
                    .CountAsync(x => x.Type == TransactionType.Sell));
        }

        // The reviewed plan is carried forward exactly as displayed.
        var posting = CarryReviewedPlan(form, reviewHtml);

        using var post = await client.PostAsync(
            "/record/fund-sale?handler=Post",
            new FormUrlEncodedContent(posting));

        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        var receiptPath =
            Assert.IsType<Uri>(post.Headers.Location).OriginalString;

        using var receipt = await client.GetAsync(receiptPath);
        var receiptHtml = WebUtility.HtmlDecode(
            await receipt.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        Assert.Contains("Kullanılan lotlar", receiptHtml);
        Assert.Contains("COMPLETE_KNOWN", receiptHtml);

        await using var context = factory.CreateDbContext();

        Assert.Equal(
            1,
            await context.LedgerTransactions
                .CountAsync(x => x.Type == TransactionType.Sell));

        // Six of the ten units remain.
        Assert.Equal(
            6_00000000L,
            await context.LotEntryAllocations.SumAsync(
                x => x.QuantityDeltaE8));
    }

    [Fact]
    public async Task Sale_ExceedingHeldQuantity_IsRefused()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        await PostPurchaseAsync(factory, client, quantity: "3", note: "Küçük alım.");

        var page = await GetFormAsync(client, "/record/fund-sale");
        var form = SaleForm(factory, page, quantity: "9");

        using var review = await client.PostAsync(
            "/record/fund-sale?handler=Review",
            new FormUrlEncodedContent(form));

        var html = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        Assert.Equal(
            HttpStatusCode.UnprocessableEntity,
            review.StatusCode);

        Assert.Contains("yeterli adet bulunmuyor", html);
    }

    [Fact]
    public async Task Contribution_ReviewThenPostRedirectsToTransactionDetail()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        var page = await GetFormAsync(client, "/record/contribution");

        var form = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = page.Token,
            ["Input.IdempotencyKey"] = page.CommandKey,
            ["Input.PortfolioId"] =
                factory.ReadySetup.PortfolioId.ToString("D"),
            ["Input.AccountId"] =
                factory.ReadySetup.AccountId.ToString("D"),
            ["Input.CashAssetId"] =
                factory.ReadySetup.CashAssetId.ToString("D"),
            ["Input.CategoryCode"] = "SALARY",
            ["Input.Amount"] = "1500",
            ["Input.ExecutionDate"] = "2026-09-08",
            ["Input.Note"] = "Aylık maaş girişi."
        };

        using var review = await client.PostAsync(
            "/record/contribution?handler=Review",
            new FormUrlEncodedContent(form));

        var reviewHtml = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, review.StatusCode);
        Assert.Contains("1.500,00 TRY", reviewHtml);
        Assert.Contains("artış", reviewHtml);

        form["__RequestVerificationToken"] = TokenFrom(reviewHtml);

        using var post = await client.PostAsync(
            "/record/contribution?handler=Post",
            new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        Assert.Matches(
            @"^/ledger/[0-9a-f-]{36}$",
            Assert.IsType<Uri>(post.Headers.Location).OriginalString);

        await using var context = factory.CreateDbContext();

        Assert.Equal(
            1,
            await context.LedgerTransactions
                .CountAsync(x => x.Type == TransactionType.Contribution));
    }

    [Fact]
    public async Task Contribution_RefusesUnsupportedAmountsOnTheAmountField()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        var page = await GetFormAsync(client, "/record/contribution");

        var form = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = page.Token,
            ["Input.IdempotencyKey"] = page.CommandKey,
            ["Input.PortfolioId"] =
                factory.ReadySetup.PortfolioId.ToString("D"),
            ["Input.AccountId"] =
                factory.ReadySetup.AccountId.ToString("D"),
            ["Input.CashAssetId"] =
                factory.ReadySetup.CashAssetId.ToString("D"),
            ["Input.CategoryCode"] = "OTHER",
            ["Input.ExecutionDate"] = "2026-09-08"
        };

        foreach (var amount in new[]
                 {
                     "0.99999999999999999999999999999",
                     "1.00000000000000000000000000001",
                     "1.001",
                     "1.234,5",
                     "1e3",
                     "0",
                     "-1",
                     "+1"
                 })
        {
            form["Input.Amount"] = amount;

            using var refused = await client.PostAsync(
                "/record/contribution?handler=Post",
                new FormUrlEncodedContent(form));

            var html = WebUtility.HtmlDecode(
                await refused.Content.ReadAsStringAsync());

            Assert.True(
                refused.StatusCode == HttpStatusCode.UnprocessableEntity,
                $"Amount '{amount}' returned {refused.StatusCode}.");
            Assert.Matches(
                "<span id=\"Input_Amount-error\"[^>]*>Tutar sıfırdan büyük olmalı",
                html);
        }

        form["Input.Amount"] = "1500,5000";

        using var review = await client.PostAsync(
            "/record/contribution?handler=Review",
            new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.OK, review.StatusCode);
        Assert.Contains(
            "1.500,50 TRY",
            WebUtility.HtmlDecode(await review.Content.ReadAsStringAsync()));

        await using var context = factory.CreateDbContext();

        Assert.Equal(
            0,
            await context.LedgerTransactions
                .CountAsync(x => x.Type == TransactionType.Contribution));
    }

    [Fact]
    public async Task FundPages_AreReachableOnlyInReadyMode()
    {
        using var factory = new WealthLedgerApiFactory(
            ApiTestStartupMode.WorkspaceUninitialized);

        using var client = CreateClient(factory);

        foreach (var path in new[]
                 {
                     "/record/contribution",
                     "/record/fund-purchase",
                     "/record/fund-sale"
                 })
        {
            using var response = await client.GetAsync(path);

            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task FundPages_RequireAntiforgeryTokens()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        foreach (var path in new[]
                 {
                     "/record/contribution?handler=Review",
                     "/record/fund-purchase?handler=Review",
                     "/record/fund-sale?handler=Review"
                 })
        {
            using var response = await client.PostAsync(
                path,
                new FormUrlEncodedContent([]));

            Assert.Equal(
                HttpStatusCode.BadRequest,
                response.StatusCode);
        }
    }

    /*
     * A note is the one field a user is required to fill in when something
     * needs explaining, so it is exactly the field most likely to contain
     * something private. It must never reach a log.
     */
    [Fact]
    public async Task FundTradeLogs_OmitNotesReferencesAndResolvedPaths()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        const string privateReference = "PRIVATE-FUND-REFERENCE-PAYLOAD";
        const string privateNote = "PRIVATE-FUND-NOTE-PAYLOAD";

        var page = await GetFormAsync(client, "/record/fund-purchase");
        var form = PurchaseForm(factory, page);

        form["Input.ExternalReference"] = privateReference;
        form["Input.Note"] = privateNote;

        using var review = await client.PostAsync(
            "/record/fund-purchase?handler=Review",
            new FormUrlEncodedContent(form));

        var reviewHtml = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        form["__RequestVerificationToken"] = TokenFrom(reviewHtml);

        using var post = await client.PostAsync(
            "/record/fund-purchase?handler=Post",
            new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        // A refused submission exercises the error paths too.
        var refusedPage = await GetFormAsync(client, "/record/fund-sale");
        var refused = SaleForm(factory, refusedPage, quantity: "9999");
        refused["Input.Note"] = privateNote;
        refused["Input.ExternalReference"] = privateReference;

        using var refusedResponse = await client.PostAsync(
            "/record/fund-sale?handler=Review",
            new FormUrlEncodedContent(refused));

        Assert.Equal(
            HttpStatusCode.UnprocessableEntity,
            refusedResponse.StatusCode);

        var logs = string.Join(
            Environment.NewLine,
            factory.Logs.Messages);

        Assert.DoesNotContain(privateReference, logs);
        Assert.DoesNotContain(privateNote, logs);
        Assert.DoesNotContain("Sentetik", logs);
        Assert.DoesNotContain("sha256-", logs);
        Assert.DoesNotContain("SELECT", logs, StringComparison.Ordinal);
        Assert.DoesNotContain(
            factory.DatabasePath,
            logs,
            StringComparison.OrdinalIgnoreCase);
    }

    /*
     * The verification route explains fund-specific facts. A contribution is
     * not a fund trade, and neither is an equity Buy, so the route must give
     * the same not-found answer it gives for a transaction that does not
     * exist rather than leaking that one is there.
     */
    [Fact]
    public async Task Verification_RejectsNonFundTransactions()
    {
        using var factory = new WealthLedgerApiFactory();
        var fixture = await factory.SeedReadyUiLedgerAsync();
        using var client = CreateClient(factory);

        var household = factory.ReadySetup.HouseholdId;

        foreach (var transactionId in new[]
                 {
                     fixture.ContributionTransactionId,
                     Guid.NewGuid()
                 })
        {
            using var response = await client.GetAsync(
                $"/api/households/{household:D}/ledger/fund-trades/{transactionId:D}/verification");

            Assert.Equal(
                HttpStatusCode.NotFound,
                response.StatusCode);

            var body = await response.Content.ReadAsStringAsync();

            Assert.DoesNotContain("SHELL-", body, StringComparison.Ordinal);
            Assert.DoesNotContain("SELECT", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Verification_RejectsAnotherHousehold()
    {
        using var factory = new WealthLedgerApiFactory();
        await factory.SeedReadyUiLedgerAsync();
        using var client = CreateClient(factory);

        var page = await GetFormAsync(client, "/record/fund-purchase");
        var form = PurchaseForm(factory, page);

        using var review = await client.PostAsync(
            "/record/fund-purchase?handler=Review",
            new FormUrlEncodedContent(form));

        form["__RequestVerificationToken"] =
            TokenFrom(
                WebUtility.HtmlDecode(
                    await review.Content.ReadAsStringAsync()));

        using var post = await client.PostAsync(
            "/record/fund-purchase?handler=Post",
            new FormUrlEncodedContent(form));

        var receiptPath =
            Assert.IsType<Uri>(post.Headers.Location).OriginalString;

        var transactionId =
            Guid.Parse(
                receiptPath.Split('/')[3]);

        using var response = await client.GetAsync(
            $"/api/households/{Guid.NewGuid():D}/ledger/fund-trades/{transactionId:D}/verification");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /*
     * The correction path must be walkable from the receipt without raw ids
     * or API calls: receipt, reversal eligibility, posted reversal, then a
     * separately reviewed replacement.
     */
    [Fact]
    public async Task Purchase_CorrectionRunsFromReceiptToReplacement()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        var receiptPath =
            await PostPurchaseAsync(
                factory,
                client,
                quantity: "10",
                note: "Yanlis adetle kaydedildi.");

        var transactionId = TransactionIdFrom(receiptPath);
        var reversePath = $"/record/fund-trade/{transactionId:D}/reverse";

        // The receipt offers the correction path.
        using var receipt = await client.GetAsync(receiptPath);
        var receiptHtml = WebUtility.HtmlDecode(
            await receipt.Content.ReadAsStringAsync());

        Assert.Contains(reversePath, receiptHtml, StringComparison.Ordinal);

        // Eligibility is shown before anything is posted.
        var reversePage = await GetFormAsync(client, reversePath);

        Assert.Contains(
            "Uygun",
            WebUtility.HtmlDecode(reversePage.Html),
            StringComparison.Ordinal);

        await using (var beforeContext = factory.CreateDbContext())
        {
            Assert.Equal(
                0,
                await beforeContext.LedgerTransactions
                    .CountAsync(x => x.Type == TransactionType.Reversal));
        }

        using var reversed = await client.PostAsync(
            $"{reversePath}?handler=Reverse",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = reversePage.Token,
                    ["Input.IdempotencyKey"] = reversePage.CommandKey,
                    ["Input.Reason"] = "Adet yanlis girilmisti."
                }));

        Assert.Equal(HttpStatusCode.Redirect, reversed.StatusCode);

        Assert.Equal(
            receiptPath,
            Assert.IsType<Uri>(reversed.Headers.Location).OriginalString);

        await using (var context = factory.CreateDbContext())
        {
            var reversal =
                Assert.Single(
                    await context.LedgerTransactions
                        .Where(x => x.Type == TransactionType.Reversal)
                        .ToListAsync());

            Assert.Equal(transactionId, reversal.ReversalOfTransactionId);
            Assert.Equal(TransactionStatus.Posted, reversal.Status);

            // The original is untouched and still Posted.
            var original =
                await context.LedgerTransactions
                    .SingleAsync(x => x.Id == transactionId);

            Assert.Equal(TransactionStatus.Posted, original.Status);

            // The lot the purchase opened is back to zero.
            Assert.Equal(
                0,
                await context.LotEntryAllocations
                    .SumAsync(x => x.QuantityDeltaE8));
        }

        // The receipt now reports the correction rather than offering it.
        using var afterReceipt = await client.GetAsync(receiptPath);
        var afterHtml = WebUtility.HtmlDecode(
            await afterReceipt.Content.ReadAsStringAsync());

        Assert.DoesNotContain(
            reversePath,
            afterHtml,
            StringComparison.Ordinal);

        // A corrected purchase is a separate, separately reviewed record.
        var replacementPath =
            await PostPurchaseAsync(
                factory,
                client,
                quantity: "12",
                note: "Duzeltilmis alim.");

        Assert.NotEqual(receiptPath, replacementPath);

        await using var finalContext = factory.CreateDbContext();

        Assert.Equal(
            2,
            await finalContext.LedgerTransactions
                .CountAsync(x => x.Type == TransactionType.Buy));

        Assert.Equal(
            12_00000000L,
            await finalContext.LotEntryAllocations
                .SumAsync(x => x.QuantityDeltaE8));
    }

    [Fact]
    public async Task Sale_CorrectionRestoresConsumedLotQuantities()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        await PostPurchaseAsync(
            factory,
            client,
            quantity: "10",
            note: "Alim.");

        var salePath = await PostSaleAsync(factory, client, quantity: "4");
        var saleId = TransactionIdFrom(salePath);

        await using (var afterSale = factory.CreateDbContext())
        {
            Assert.Equal(
                6_00000000L,
                await afterSale.LotEntryAllocations
                    .SumAsync(x => x.QuantityDeltaE8));
        }

        var reversePath = $"/record/fund-trade/{saleId:D}/reverse";
        var reversePage = await GetFormAsync(client, reversePath);

        using var reversed = await client.PostAsync(
            $"{reversePath}?handler=Reverse",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = reversePage.Token,
                    ["Input.IdempotencyKey"] = reversePage.CommandKey,
                    ["Input.Reason"] = "Satis adedi yanlisti."
                }));

        Assert.Equal(HttpStatusCode.Redirect, reversed.StatusCode);

        await using (var context = factory.CreateDbContext())
        {
            // The consumed units are back in the lot, exactly.
            Assert.Equal(
                10_00000000L,
                await context.LotEntryAllocations
                    .SumAsync(x => x.QuantityDeltaE8));

            Assert.Equal(
                TransactionStatus.Posted,
                (await context.LedgerTransactions
                    .SingleAsync(x => x.Id == saleId)).Status);
        }

        // A corrected sale is a new review against the restored holding.
        var replacementPath =
            await PostSaleAsync(factory, client, quantity: "5");

        Assert.NotEqual(salePath, replacementPath);

        await using var finalContext = factory.CreateDbContext();

        Assert.Equal(
            5_00000000L,
            await finalContext.LotEntryAllocations
                .SumAsync(x => x.QuantityDeltaE8));
    }

    /*
     * Reversing a purchase whose units have since been sold would strand the
     * sale, so the dependency is explained and no reversal form is offered.
     */
    [Fact]
    public async Task Purchase_ReversalIsBlockedWhileItsUnitsAreSold()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = CreateClient(factory);

        var purchasePath =
            await PostPurchaseAsync(
                factory,
                client,
                quantity: "10",
                note: "Alim.");

        await PostSaleAsync(factory, client, quantity: "4");

        var reversePath =
            $"/record/fund-trade/{TransactionIdFrom(purchasePath):D}/reverse";

        using var page = await client.GetAsync(reversePath);
        var html = WebUtility.HtmlDecode(
            await page.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        // The blocked eligibility message names the dependency.
        Assert.Contains("sonradan", html, StringComparison.Ordinal);

        // No reversal form is offered at all.
        Assert.DoesNotContain(
            "handler=Reverse",
            html,
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            "Input_Reason",
            html,
            StringComparison.Ordinal);
    }

    private static Guid TransactionIdFrom(string receiptPath)
        => Guid.Parse(receiptPath.Split('/')[3]);

    private static async Task<string> PostSaleAsync(
        WealthLedgerApiFactory factory,
        HttpClient client,
        string quantity)
    {
        var page = await GetFormAsync(client, "/record/fund-sale");
        var form = SaleForm(factory, page, quantity);

        using var review = await client.PostAsync(
            "/record/fund-sale?handler=Review",
            new FormUrlEncodedContent(form));

        var html = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, review.StatusCode);

        using var post = await client.PostAsync(
            "/record/fund-sale?handler=Post",
            new FormUrlEncodedContent(CarryReviewedPlan(form, html)));

        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        return Assert.IsType<Uri>(post.Headers.Location).OriginalString;
    }

    private static async Task<string> PostPurchaseAsync(
        WealthLedgerApiFactory factory,
        HttpClient client,
        string quantity,
        string note)
    {
        var page = await GetFormAsync(client, "/record/fund-purchase");
        var form = PurchaseForm(factory, page);

        form["Input.Quantity"] = quantity;
        form["Input.CashConsideration"] =
            (decimal.Parse(
                quantity,
                System.Globalization.CultureInfo.InvariantCulture) * 10m)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        form["Input.Note"] = note;

        using var review = await client.PostAsync(
            "/record/fund-purchase?handler=Review",
            new FormUrlEncodedContent(form));

        var html = WebUtility.HtmlDecode(
            await review.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, review.StatusCode);

        form["__RequestVerificationToken"] = TokenFrom(html);

        using var post = await client.PostAsync(
            "/record/fund-purchase?handler=Post",
            new FormUrlEncodedContent(form));

        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        return Assert.IsType<Uri>(post.Headers.Location).OriginalString;
    }

    private static Dictionary<string, string> PurchaseForm(
        WealthLedgerApiFactory factory,
        FormPage page)
    {
        var setup = factory.ReadySetup;

        return new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = page.Token,
            ["Input.IdempotencyKey"] = page.CommandKey,
            ["Input.PortfolioId"] = setup.PortfolioId.ToString("D"),
            ["Input.FundAccountId"] = setup.AccountId.ToString("D"),
            ["Input.CashAccountId"] = setup.AccountId.ToString("D"),
            ["Input.FundAssetId"] = setup.FundAssetId.ToString("D"),
            ["Input.CashAssetId"] = setup.CashAssetId.ToString("D"),
            ["Input.Quantity"] = "10",
            ["Input.UnitPrice"] = "10",
            ["Input.CashConsideration"] = "100",
            ["Input.ExecutionDate"] = "2026-09-08",
            ["Input.ExternalReference"] = "UI-PURCHASE",
            ["Input.Note"] = "Sentetik alım."
        };
    }

    private static Dictionary<string, string> SaleForm(
        WealthLedgerApiFactory factory,
        FormPage page,
        string quantity)
    {
        var setup = factory.ReadySetup;

        return new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = page.Token,
            ["Input.IdempotencyKey"] = page.CommandKey,
            ["Input.PortfolioId"] = setup.PortfolioId.ToString("D"),
            ["Input.FundAccountId"] = setup.AccountId.ToString("D"),
            ["Input.CashAccountId"] = setup.AccountId.ToString("D"),
            ["Input.FundAssetId"] = setup.FundAssetId.ToString("D"),
            ["Input.CashAssetId"] = setup.CashAssetId.ToString("D"),
            ["Input.Quantity"] = quantity,
            ["Input.UnitPrice"] = "12",
            ["Input.CashConsideration"] =
                (decimal.Parse(
                    quantity,
                    System.Globalization.CultureInfo.InvariantCulture) * 12m)
                .ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Input.ExecutionDate"] = "2026-09-09",
            ["Input.ExternalReference"] = "UI-SALE",
            ["Input.Note"] = "Sentetik satış."
        };
    }

    /// <summary>
    /// Copies the reviewed plan out of the rendered page into the next post.
    /// </summary>
    /// <remarks>
    /// This is what a browser does with the hidden fields, so posting through
    /// them proves the plan really does travel with the submission.
    /// </remarks>
    private static Dictionary<string, string> CarryReviewedPlan(
        Dictionary<string, string> form,
        string reviewHtml)
    {
        var posting = new Dictionary<string, string>(form)
        {
            ["__RequestVerificationToken"] = TokenFrom(reviewHtml),
            ["Input.ReviewedPlanFingerprint"] =
                HiddenValue(
                    PlanFingerprintPattern(),
                    reviewHtml,
                    "reviewed plan fingerprint")
        };

        var lotIds = PlanLotPattern().Matches(reviewHtml);
        var quantities = PlanQuantityPattern().Matches(reviewHtml);

        Assert.NotEmpty(lotIds);
        Assert.Equal(lotIds.Count, quantities.Count);

        for (var index = 0; index < lotIds.Count; index++)
        {
            posting[$"Input.ReviewedPlan[{index}].AssetLotId"] =
                lotIds[index].Groups[1].Value;

            posting[$"Input.ReviewedPlan[{index}].QuantityRawE8"] =
                quantities[index].Groups[1].Value;
        }

        return posting;
    }

    private static async Task<FormPage> GetFormAsync(
        HttpClient client,
        string path)
    {
        using var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return new FormPage(
            html,
            TokenFrom(html),
            HiddenValue(CommandKeyPattern(), html, "command key"));
    }

    private static string TokenFrom(string html)
        => WebUtility.HtmlDecode(
            HiddenValue(
                AntiforgeryTokenPattern(),
                html,
                "antiforgery token"));

    private static string HiddenValue(
        Regex pattern,
        string html,
        string description)
    {
        var match = pattern.Match(html);

        Assert.True(
            match.Success,
            $"The form did not render its {description}.");

        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static HttpClient CreateClient(WealthLedgerApiFactory factory)
        => factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing
                .WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

    private sealed record FormPage(
        string Html,
        string Token,
        string CommandKey);

    [GeneratedRegex(
        "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex AntiforgeryTokenPattern();

    [GeneratedRegex(
        "name=\"Input.IdempotencyKey\"[^>]*value=\"([^\"]+)\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex CommandKeyPattern();

    [GeneratedRegex(
        "name=\"Input.ReviewedPlanFingerprint\"[^>]*value=\"([^\"]+)\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex PlanFingerprintPattern();

    [GeneratedRegex(
        "name=\"Input.ReviewedPlan\\[\\d+\\].AssetLotId\"[^>]*value=\"([^\"]+)\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex PlanLotPattern();

    [GeneratedRegex(
        "name=\"Input.ReviewedPlan\\[\\d+\\].QuantityRawE8\"[^>]*value=\"([^\"]+)\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex PlanQuantityPattern();
}
