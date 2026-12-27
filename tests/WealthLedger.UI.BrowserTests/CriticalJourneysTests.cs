using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WealthLedger.Api.Contracts;

namespace WealthLedger.UI.BrowserTests;

[Collection(ChromiumCollection.Name)]
public sealed partial class CriticalJourneysTests
{
    private static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(60);

    // One unbroken word that is wider than a card at 640 CSS pixels.
    private const string EvidenceLabel =
        "SYNTHETIC_BROWSER_STATEMENT_FOR_THE_PHYSICAL_GOLD_VAULT_COUNT_2026";

    private const string EvidenceReference = "BROWSER-EVIDENCE-REFERENCE";

    private const string EvidenceFileName = "browser-statement.pdf";

    private const string ExceptionExplanation =
        "Synthetic browser exception for the vault count.";

    private static readonly byte[] EvidencePdf = Encoding.ASCII.GetBytes(
        "%PDF-1.7\n%synthetic browser statement\n%%EOF\n");

    [Fact]
    public Task CompleteFirstRunAndReadyNavigation_WorkAtDesktopViewport()
        => RunJourneyAsync(
            new JourneyOptions(
                JavaScriptEnabled: true,
                KeyboardOnly: false,
                EmulateAccessibilityPreferences: false,
                ExerciseOpeningCutover: false,
                ViewportWidth: 1280,
                ViewportHeight: 800));

    [Fact]
    public Task CompleteFirstRunAndReadyNavigation_WorkWithoutJavaScriptAtNarrowViewport()
        => RunJourneyAsync(
            new JourneyOptions(
                JavaScriptEnabled: false,
                KeyboardOnly: false,
                EmulateAccessibilityPreferences: true,
                ExerciseOpeningCutover: true,
                ViewportWidth: 390,
                ViewportHeight: 844,
                ExerciseFundLifecycle: true,
                ExercisePhysicalGoldLifecycle: true,
                ExerciseM010Workflows: true,
                ExerciseMarketReference: true));

    [Fact]
    public Task FirstRunAndLedgerNavigation_WorkByKeyboardWithValidationFocus()
        => RunJourneyAsync(
            new JourneyOptions(
                JavaScriptEnabled: true,
                KeyboardOnly: true,
                EmulateAccessibilityPreferences: false,
                ExerciseOpeningCutover: false,
                ViewportWidth: 1280,
                ViewportHeight: 800,
                ExerciseMarketReference: true));

    private static async Task RunJourneyAsync(JourneyOptions options)
    {
        var workspace = BrowserTestWorkspace.Create();
        IPlaywright? playwright = null;
        IBrowser? browser = null;
        IBrowserContext? context = null;
        var consoleErrors = new ConcurrentQueue<string>();
        var requestFailures = new ConcurrentQueue<string>();
        var browserDisconnected = false;

        try
        {
            playwright = await Playwright.CreateAsync();
            browser = await playwright.Chromium.LaunchAsync(
                new BrowserTypeLaunchOptions
                {
                    Headless = true,
                    DownloadsPath = workspace.BrowserArtifactsDirectory
                });
            context = await browser.NewContextAsync(
                new BrowserNewContextOptions
                {
                    JavaScriptEnabled = options.JavaScriptEnabled,
                    Locale = "tr-TR",
                    ForcedColors = options.EmulateAccessibilityPreferences
                        ? ForcedColors.Active
                        : null,
                    ReducedMotion = options.EmulateAccessibilityPreferences
                        ? ReducedMotion.Reduce
                        : null,
                    ServiceWorkers = ServiceWorkerPolicy.Block,
                    ViewportSize = new ViewportSize
                    {
                        Width = options.ViewportWidth,
                        Height = options.ViewportHeight
                    }
                });
            var networkGuard = new LoopbackNetworkGuard();
            await networkGuard.AttachAsync(context);
            var page = await context.NewPageAsync();
            page.SetDefaultTimeout(
                (float)PageTimeout.TotalMilliseconds);
            page.SetDefaultNavigationTimeout(
                (float)PageTimeout.TotalMilliseconds);
            page.Console += (_, message) =>
            {
                if (string.Equals(
                        message.Type,
                        "error",
                        StringComparison.OrdinalIgnoreCase))
                {
                    consoleErrors.Enqueue(message.Text);
                }
            };
            page.PageError += (_, exception) =>
                consoleErrors.Enqueue(exception);
            page.RequestFailed += (_, request) =>
                requestFailures.Enqueue(request.Url);

            await RunStorageStepAsync(
                page,
                workspace,
                options.KeyboardOnly);
            await RunWorkspaceStepAsync(
                page,
                workspace,
                options.KeyboardOnly);
            await RunBackupStepAsync(
                page,
                workspace,
                options.KeyboardOnly);
            await RunReadyNavigationAsync(
                page,
                workspace,
                options);

            Assert.Empty(networkGuard.ExternalRequests);
            // Chromium reports a refused form as a failed resource. The M011
            // legs submit exactly one.
            Assert.Equal(
                options.ExerciseMarketReference ? [RefusedSubmission] : [],
                consoleErrors);
            Assert.Empty(requestFailures);
            Assert.True(File.Exists(workspace.DatabasePath));
            Assert.True(Directory.Exists(workspace.BackupDirectory));
            Assert.NotEmpty(
                Directory.EnumerateFiles(
                    workspace.BackupDirectory,
                    "*.wlbackup",
                    SearchOption.TopDirectoryOnly));
            Assert.Empty(
                Directory.EnumerateFiles(
                    workspace.BrowserArtifactsDirectory,
                    "*",
                    SearchOption.AllDirectories));

            var hostOutput = string.Join(
                Environment.NewLine,
                workspace.HostOutputs);
            Assert.DoesNotContain(
                workspace.DatabasePath,
                hostOutput,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                workspace.BackupDirectory,
                hostOutput,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Browser Test Household", hostOutput);
            Assert.DoesNotContain("BROWSER-JOURNEY-REFERENCE", hostOutput);
            Assert.DoesNotContain("BROWSER-OPENING-REFERENCE", hostOutput);
            Assert.DoesNotContain("Synthetic browser opening", hostOutput);
            Assert.DoesNotContain(EvidenceLabel, hostOutput);
            Assert.DoesNotContain(EvidenceReference, hostOutput);
            Assert.DoesNotContain(EvidenceFileName, hostOutput);
            Assert.DoesNotContain(ExceptionExplanation, hostOutput);
            Assert.DoesNotContain(QuoteSourceCode, hostOutput);
            Assert.DoesNotContain(QuoteSourceLabel, hostOutput);
            Assert.DoesNotContain(QuoteSourceReference, hostOutput);
            Assert.DoesNotContain(QuoteReason, hostOutput);
            Assert.DoesNotContain("41,2573", hostOutput);
            Assert.DoesNotContain("4125730000", hostOutput);
            Assert.DoesNotContain("27647338", hostOutput);
            Assert.DoesNotContain(
                Convert.ToHexString(SHA256.HashData(EvidencePdf)),
                hostOutput,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                "Data Source=",
                hostOutput,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                "SELECT ",
                hostOutput,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                "SqliteException",
                hostOutput,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                " at WealthLedger",
                hostOutput,
                StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (context is not null)
            {
                await context.CloseAsync();
            }

            if (browser is not null)
            {
                await browser.CloseAsync();
                browserDisconnected = !browser.IsConnected;
            }

            playwright?.Dispose();
            await workspace.DisposeAsync();
        }

        Assert.True(browserDisconnected);
        Assert.True(workspace.CleanedUp);
        Assert.False(Directory.Exists(workspace.RootPath));
    }

    private static async Task RunStorageStepAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        bool keyboardOnly)
    {
        var baseAddress = await workspace.StartHostAsync();
        await GoToAsync(page, baseAddress, "/setup/storage");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.False(File.Exists(workspace.DatabasePath));

        var confirmationLabel = await page
            .Locator("label[for=\"ConfirmInitialization\"]")
            .BoundingBoxAsync();
        var submitButton = await page
            .Locator("button[type=\"submit\"]")
            .BoundingBoxAsync();
        Assert.NotNull(confirmationLabel);
        Assert.NotNull(submitButton);
        Assert.True(confirmationLabel.Height >= 44);
        Assert.True(submitButton.Height >= 44);

        if (keyboardOnly)
        {
            await ActivateSkipLinkAsync(page);
            await TabToAsync(page, "#ConfirmInitialization");
            await page.Keyboard.PressAsync("Space");
            await TabToAsync(page, "button[type=\"submit\"]");
            await page.Keyboard.PressAsync("Enter");
        }
        else
        {
            await page.Locator("#ConfirmInitialization").CheckAsync();
            await page.Locator("button[type=\"submit\"]").ClickAsync();
        }

        await page.Locator(".panel--success").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.True(File.Exists(workspace.DatabasePath));
        await StopHostAfterLeavingPageAsync(page, workspace);
    }

    private static async Task RunWorkspaceStepAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        bool keyboardOnly)
    {
        var baseAddress = await workspace.StartHostAsync();
        await GoToAsync(page, baseAddress, "/setup/workspace");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        if (keyboardOnly)
        {
            await ActivateSkipLinkAsync(page);
            await TabToAsync(page, "button[type=\"submit\"]");
            await page.Keyboard.PressAsync("Enter");
            await page.Locator(".validation-summary:focus").WaitForAsync();
            await page.WaitForLoadedDocumentAsync(PageTimeout);
            Assert.Equal(
                1,
                await page.Locator(".validation-summary:focus").CountAsync());
            await page.AssertResponsiveReflowAsync(PageTimeout);

            const string householdValidationLink =
                ".validation-summary a[href=\"#Input_HouseholdName\"]";
            await TabToAsync(page, householdValidationLink);
            var validationLink = page.Locator(
                $"{householdValidationLink}:focus");
            Assert.Equal(1, await validationLink.CountAsync());
            var target = await validationLink.GetAttributeAsync("href");
            Assert.NotNull(target);
            await page.Keyboard.PressAsync("Enter");
            Assert.Equal(
                1,
                await page.Locator($"{target}:focus").CountAsync());

            await TypeFocusedAndAssertAsync(
                page,
                "#Input_HouseholdName",
                "Browser Test Household");
            await TabToAndTypeAsync(
                page,
                "#Input_HouseholdMemberDisplayName",
                "Browser Test Member");
            await TabToAndTypeAsync(
                page,
                "#Input_InstitutionName",
                "Browser Test Institution");
            await TabToAndTypeAsync(
                page,
                "#Input_PortfolioName",
                "Browser Test Portfolio");
            await TabToAndTypeAsync(
                page,
                "#Input_AccountName",
                "Browser Test Account");
            await TabToAndTypeAsync(
                page,
                "#Input_FundAssetName",
                "Browser Test Fund");
        }
        else
        {
            await FillWorkspaceAsync(page);
        }

        if (keyboardOnly)
        {
            Assert.Equal(
                "Browser Test Household",
                await page.Locator("#Input_HouseholdName")
                    .InputValueAsync());
            await TabToAsync(page, "button[type=\"submit\"]");
            await page.Keyboard.PressAsync("Enter");
        }
        else
        {
            await page.Locator("button[type=\"submit\"]").ClickAsync();
        }

        await page.Locator(".panel--success, .validation-summary")
            .First
            .WaitForAsync();
        var successCount = await page.Locator(".panel--success")
            .CountAsync();
        var validationDetails = string.Empty;

        if (successCount != 1)
        {
            var validationText = await page.Locator(".validation-summary")
                .AllInnerTextsAsync();
            var validationTarget = await page
                .Locator(".validation-summary a")
                .First
                .GetAttributeAsync("href");
            validationDetails =
                $"{validationTarget}: {string.Join(" | ", validationText)}";
        }

        Assert.True(
            successCount == 1,
            validationDetails);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await StopHostAfterLeavingPageAsync(page, workspace);
    }

    private static async Task RunBackupStepAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        bool keyboardOnly)
    {
        var baseAddress = await workspace.StartHostAsync();
        await GoToAsync(page, baseAddress, "/setup/backup");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.False(Directory.Exists(workspace.BackupDirectory));

        if (keyboardOnly)
        {
            await ActivateSkipLinkAsync(page);
            await TabToAsync(page, "#ConfirmBackupCreation");
            await page.Keyboard.PressAsync("Space");
            await TabToAsync(page, "button[type=\"submit\"]");
            await page.Keyboard.PressAsync("Enter");
        }
        else
        {
            await page.Locator("#ConfirmBackupCreation").CheckAsync();
            await page.Locator("button[type=\"submit\"]").ClickAsync();
        }

        await page.Locator("#complete-heading").WaitForAsync();
        Assert.Equal(
            "/setup/complete",
            new Uri(page.Url).AbsolutePath);
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Contains(
            "yeniden başlat",
            await page.Locator("main").InnerTextAsync(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Single(
            Directory.EnumerateFiles(
                workspace.BackupDirectory,
                "*.wlbackup",
                SearchOption.TopDirectoryOnly));
        await StopHostAfterLeavingPageAsync(page, workspace);
    }

    private static async Task RunReadyNavigationAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        JourneyOptions options)
    {
        var baseAddress = await workspace.StartHostAsync();

        if (options.ExerciseOpeningCutover)
        {
            baseAddress = await RunOpeningCutoverAsync(
                page,
                workspace,
                baseAddress);
        }

        if (options.ExerciseFundLifecycle)
        {
            baseAddress = await RunFundLifecycleAsync(
                page,
                workspace,
                baseAddress);
        }

        if (options.ExercisePhysicalGoldLifecycle)
        {
            baseAddress = await RunPhysicalGoldLifecycleAsync(
                page,
                workspace,
                baseAddress);
        }

        if (options.ExerciseM010Workflows)
        {
            baseAddress = await RunM010WorkflowsAsync(
                page,
                workspace,
                baseAddress);
        }

        if (options.ExerciseMarketReference)
        {
            if (options.KeyboardOnly)
            {
                await RunMarketReferenceByKeyboardAsync(page, baseAddress);
            }
            else
            {
                baseAddress = await RunMarketReferenceAsync(
                    page,
                    workspace,
                    baseAddress);
            }
        }

        await GoToAsync(page, baseAddress, "/record");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        foreach (var destination in new[]
                 {
                     "/record/physical-gold-purchase",
                     "/record/physical-gold-sale",
                     "/record/physical-gold-transfer"
                 })
        {
            Assert.Equal(
                1,
                await page.Locator($"a[href=\"{destination}\"]").CountAsync());
        }

        var transactionId = await SeedContributionAsync(baseAddress);

        await GoToAsync(page, baseAddress, "/");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        if (options.KeyboardOnly)
        {
            await ActivateSkipLinkAsync(page);
            await GoToAsync(page, baseAddress, "/");
            await TabToAsync(page, ".primary-nav a[href=\"/ledger\"]");
            await page.Keyboard.PressAsync("Enter");
        }
        else
        {
            await page
                .Locator(".primary-nav a[href=\"/ledger\"]")
                .ClickAsync();
        }

        await page.Locator("#ledger-heading").WaitForAsync();
        Assert.Equal("/ledger", new Uri(page.Url).AbsolutePath);
        Assert.Equal(1, await page.Locator("h1").CountAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);
        var transactionLink = page.Locator(
            ".transaction-card h2 a").First;
        var transactionHref = await transactionLink
            .GetAttributeAsync("href");
        Assert.Equal($"/ledger/{transactionId:D}", transactionHref);

        if (options.KeyboardOnly)
        {
            await TabToAsync(
                page,
                ".transaction-card h2 a");
            await page.Keyboard.PressAsync("Enter");
        }
        else
        {
            await transactionLink.ClickAsync();
        }

        await page.Locator("#detail-heading").WaitForAsync();
        Assert.Equal(
            $"/ledger/{transactionId:D}",
            new Uri(page.Url).AbsolutePath);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Contains(
            "+123,45 para birimi",
            await page.Locator("main").InnerTextAsync(),
            StringComparison.Ordinal);

        if (options.KeyboardOnly)
        {
            await TabToAsync(
                page,
                ".primary-nav a[href=\"/settings\"]");
            await page.Keyboard.PressAsync("Enter");
        }
        else
        {
            await page
                .Locator(".primary-nav a[href=\"/settings\"]")
                .ClickAsync();
        }

        await page.Locator("#settings-heading").WaitForAsync();
        Assert.Equal("/settings", new Uri(page.Url).AbsolutePath);
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await StopHostAfterLeavingPageAsync(page, workspace);
    }

    private static async Task<Uri> RunOpeningCutoverAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        Uri baseAddress)
    {
        await GoToAsync(page, baseAddress, "/record/opening-balance");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        /*
         * The primary nav marks the Record section, not one workflow inside
         * it, because M008 adds three more recording destinations.
         */
        Assert.Equal(
            1,
            await page.Locator(
                ".primary-nav a[href=\"/record\"][aria-current=\"page\"]")
                .CountAsync());

        await SelectOptionContainingAsync(
            page.Locator("#Input_AssetId"),
            "TRY_NAKIT");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Varlık seçimini uygula",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#Input_Quantity").FillAsync("12345,67");
        await page.Locator("#Input_ExternalReference")
            .FillAsync("BROWSER-OPENING-REFERENCE-CASH");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser opening for cash evidence.");
        var cashReceipt = await ReviewAndPostOpeningAsync(page);
        Assert.Contains(
            "12.345,67 para birimi",
            await page.Locator("main").InnerTextAsync());

        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Başka bir açılış başlat",
                    Exact = true
                })
            .ClickAsync();
        await SelectOptionContainingAsync(
            page.Locator("#Input_AssetId"),
            "ILK_FON");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Varlık seçimini uygula",
                    Exact = true
                })
            .ClickAsync();
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Lot ekle",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#Input_Quantity").FillAsync("123,456789");
        await page.Locator("#Input_Lots_0__Quantity").FillAsync("100,000001");
        await page.Locator("#Input_Lots_0__CostBasisStatusCode")
            .SelectOptionAsync("UNKNOWN");
        await page.Locator("#Input_Lots_1__Quantity").FillAsync("23,456787");
        await page.Locator("#Input_Lots_1__CostBasisStatusCode")
            .SelectOptionAsync("UNKNOWN");
        await page.Locator("#Input_ExternalReference")
            .FillAsync("BROWSER-OPENING-REFERENCE-FUND");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser opening for two fund lots.");

        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Açılışı incele",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator(".validation-summary").WaitForAsync();
        Assert.Contains(
            "tam eşleşmelidir",
            await page.Locator(".validation-summary").InnerTextAsync());
        Assert.Equal(
            "#Input_Lots",
            await page.Locator(".validation-summary a").GetAttributeAsync("href"));
        Assert.Equal(1, await page.Locator("#Input_Lots").CountAsync());
        Assert.Equal(0, await page.Locator("#opening-review-heading").CountAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await page.Locator("#Input_Lots_1__Quantity").FillAsync("23,456788");
        var fundReceipt = await ReviewAndPostOpeningAsync(page);
        Assert.Contains(
            "123,456789 fon birimi",
            await page.Locator("main").InnerTextAsync());

        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Başka bir açılış başlat",
                    Exact = true
                })
            .ClickAsync();
        await OpenReferenceCreateAsync(page);
        await page.Locator("#AssetInput_Code").FillAsync("BROWSER_EQUITY");
        await page.Locator("#AssetInput_Name").FillAsync("Browser Test Equity");
        await page.Locator("#AssetInput_TypeCode").SelectOptionAsync("EQUITY");
        await page.Locator("#AssetInput_BaseCurrencyCode").SelectOptionAsync("TRY");
        await page.Locator("#AssetInput_LotTrackingModeCode")
            .SelectOptionAsync("REQUIRED");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Varlığı oluştur ve kullan",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#Input_Quantity").FillAsync("17");
        await page.Locator("#Input_Lots_0__Quantity").FillAsync("17");
        await page.Locator("#Input_Lots_0__CostBasisStatusCode")
            .SelectOptionAsync("UNKNOWN");
        await page.Locator("#Input_ExternalReference")
            .FillAsync("BROWSER-OPENING-REFERENCE-EQUITY");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser opening for equity evidence.");
        var equityReceipt = await ReviewAndPostOpeningAsync(page);
        Assert.Contains(
            "17 pay",
            await page.Locator("main").InnerTextAsync());

        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Başka bir açılış başlat",
                    Exact = true
                })
            .ClickAsync();
        await OpenReferenceCreateAsync(page);
        await page.Locator("#AccountInput_Code").FillAsync("BROWSER_VAULT");
        await page.Locator("#AccountInput_Name").FillAsync("Browser Test Vault");
        await page.Locator("#AccountInput_TypeCode")
            .SelectOptionAsync("PHYSICAL_VAULT");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Hesabı oluştur ve kullan",
                    Exact = true
                })
            .ClickAsync();
        await OpenReferenceCreateAsync(page);
        await page.Locator("#AssetInput_Code").FillAsync("BROWSER_GOLD");
        await page.Locator("#AssetInput_Name").FillAsync("Browser Test Gold");
        await page.Locator("#AssetInput_TypeCode")
            .SelectOptionAsync("PHYSICAL_GOLD");
        await page.Locator("#AssetInput_BaseCurrencyCode").SelectOptionAsync("TRY");
        await page.Locator("#AssetInput_LotTrackingModeCode")
            .SelectOptionAsync("REQUIRED");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Varlığı oluştur ve kullan",
                    Exact = true
                })
            .ClickAsync();
        await SelectOptionContainingAsync(
            page.Locator("#Input_AccountId"),
            "BROWSER_VAULT");
        await page.Locator("#Input_Quantity").FillAsync("25,25");
        await page.Locator("#Input_Lots_0__Quantity").FillAsync("25,25");
        await page.Locator("#Input_Lots_0__CostBasisStatusCode")
            .SelectOptionAsync("UNKNOWN");
        await page.Locator("#Input_Lots_0__FinenessChoiceCode")
            .SelectOptionAsync("22K_916");
        await page.Locator("#Input_Lots_0__PieceCount").FillAsync("2");
        await page.Locator("#Input_Lots_0__Hallmark")
            .FillAsync("BROWSER-916");
        await page.Locator("#Input_Lots_0__Note")
            .FillAsync("Two synthetic matching browser bracelets.");
        await page.Locator("#Input_ExternalReference")
            .FillAsync("BROWSER-OPENING-REFERENCE-GOLD");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser opening for physical inventory.");
        var goldReceipt = await ReviewAndPostOpeningAsync(page);
        Assert.Contains(
            "23,129 g",
            await page.Locator("main").InnerTextAsync());

        await GoToAsync(page, baseAddress, equityReceipt);
        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Bu açılışı ters kaydet",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#reverse-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Contains(
            "Uygun — zıt etkiler",
            await page.Locator("main").InnerTextAsync());
        await page.Locator("#Input_Reason")
            .FillAsync("Synthetic browser correction for equity evidence.");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Kalıcı ters kaydı oluştur",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#receipt-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);

        using (var readbackClient = new HttpClient { BaseAddress = baseAddress })
        {
            var equityTransactionId = Guid.Parse(
                equityReceipt.Split('/').Last());
            var detail = await readbackClient.GetFromJsonAsync<
                LedgerTransactionResponse>(
                $"/api/ledger/transactions/{equityTransactionId:D}");
            Assert.NotNull(detail);
            Assert.NotNull(detail.ReversedByTransactionId);
        }

        await page.ReloadAsync(
            new PageReloadOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
        Assert.Equal(
            1,
            await page.GetByRole(
                    AriaRole.Link,
                    new PageGetByRoleOptions
                    {
                        Name = "Ters kayıt işlemini aç",
                        Exact = true
                    })
                .CountAsync());

        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Başka bir açılış başlat",
                    Exact = true
                })
            .ClickAsync();
        await SelectOptionContainingAsync(
            page.Locator("#Input_AssetId"),
            "BROWSER_EQUITY");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Varlık seçimini uygula",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#Input_Quantity").FillAsync("18");
        await page.Locator("#Input_Lots_0__Quantity").FillAsync("18");
        await page.Locator("#Input_Lots_0__CostBasisStatusCode")
            .SelectOptionAsync("UNKNOWN");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser corrected equity opening.");
        var correctedEquityReceipt = await ReviewAndPostOpeningAsync(page);
        Assert.Contains("18 pay", await page.Locator("main").InnerTextAsync());

        await page.ReloadAsync(
            new PageReloadOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
        Assert.Equal(
            correctedEquityReceipt,
            new Uri(page.Url).AbsolutePath);
        Assert.Equal(1, await page.Locator("#receipt-heading").CountAsync());

        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Tam işlem ayrıntısını aç",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#detail-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await page.GoBackAsync(
            new PageGoBackOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
        Assert.Equal(
            correctedEquityReceipt,
            new Uri(page.Url).AbsolutePath);

        await StopHostAfterLeavingPageAsync(page, workspace);
        baseAddress = await workspace.StartHostAsync();

        foreach (var receiptPath in new[]
                 {
                     cashReceipt,
                     fundReceipt,
                     goldReceipt,
                     correctedEquityReceipt
                 })
        {
            await GoToAsync(page, baseAddress, receiptPath);
            Assert.Equal(1, await page.Locator("#receipt-heading").CountAsync());
        }

        return baseAddress;
    }

    /// <summary>
    /// The ordinary monthly path: cash arrives, two purchases build lots, and
    /// one sale consumes them oldest first.
    /// </summary>
    /// <remarks>
    /// This runs after the opening cutover, so the fund already holds two
    /// undated opening lots with no recorded cost. Selling across all four
    /// lots is what proves the mixed result is reported honestly rather than
    /// treating the missing cost as zero.
    /// </remarks>
    private static async Task<Uri> RunFundLifecycleAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        Uri baseAddress)
    {
        await GoToAsync(page, baseAddress, "/record");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        // The hub names each workflow rather than offering one generic form.
        foreach (var destination in new[]
                 {
                     "/record/contribution",
                     "/record/fund-purchase",
                     "/record/fund-sale",
                     "/record/opening-balance"
                 })
        {
            Assert.Equal(
                1,
                await page.Locator($"a[href=\"{destination}\"]").CountAsync());
        }

        await GoToAsync(page, baseAddress, "/record/contribution");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await SelectOptionContainingAsync(
            page.Locator("#Input_AccountId"),
            "ANA_HESAP");
        await SelectOptionContainingAsync(
            page.Locator("#Input_CashAssetId"),
            "TRY_NAKIT");
        await page.Locator("#Input_Amount").FillAsync("5000");
        await page.Locator("#Input_CategoryCode").SelectOptionAsync("SALARY");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser monthly contribution.");
        await ClickFundButtonAsync(page, "Gözden geçir");
        await page.Locator("#contribution-review-heading").WaitForAsync();
        Assert.Contains(
            "5.000,00 TRY",
            await page.Locator("main").InnerTextAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await ClickFundButtonAsync(page, "Nakit girişini kaydet");
        await page.Locator("#detail-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);

        var firstPurchase = await RecordFundPurchaseAsync(
            page,
            baseAddress,
            quantity: "10",
            unitPrice: "10",
            consideration: "100",
            executionDate: "2026-09-08",
            reference: "BROWSER-PURCHASE-1");

        Assert.Contains(
            "Açılan lot",
            await page.Locator("main").InnerTextAsync());

        var secondPurchase = await RecordFundPurchaseAsync(
            page,
            baseAddress,
            quantity: "20",
            unitPrice: "12",
            consideration: "240",
            executionDate: "2026-09-09",
            reference: "BROWSER-PURCHASE-2");

        Assert.NotEqual(firstPurchase, secondPurchase);

        /*
         * Sell across every lot the household holds: both undated opening
         * lots first, then both purchases. The undated lots carry no recorded
         * cost, so the result must come back partially known.
         */
        await GoToAsync(page, baseAddress, "/record/fund-sale");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await FillFundTradeScopeAsync(page);
        await page.Locator("#Input_Quantity").FillAsync("140");
        await page.Locator("#Input_UnitPrice").FillAsync("15");
        await page.Locator("#Input_CashConsideration").FillAsync("2100");
        await page.Locator("#Input_ExecutionDate").FillAsync("2026-09-10");
        await page.Locator("#Input_ExternalReference")
            .FillAsync("BROWSER-SALE-1");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser partial liquidation.");
        await ClickFundButtonAsync(page, "Gözden geçir");
        await page.Locator("#fund-sale-review-heading, .validation-summary")
            .First
            .WaitForAsync();

        if (await page.Locator("#fund-sale-review-heading").CountAsync() != 1)
        {
            throw new InvalidOperationException(
                "Fund sale review failed: "
                + string.Join(
                    " | ",
                    await page.Locator(".validation-summary")
                        .AllInnerTextsAsync()));
        }

        var reviewText = await page.Locator("main").InnerTextAsync();

        Assert.Contains("Kullanılacak lotlar", reviewText);
        Assert.Contains("PARTIALLY_KNOWN", reviewText);
        Assert.Contains("ADR009_CUMULATIVE_ROUND_HALF_TO_EVEN_V1", reviewText);
        Assert.Contains("yalnızca maliyeti bilinen kısmı", reviewText);

        // Four lots: two opening, two purchases.
        Assert.Equal(
            4,
            await page.Locator(
                    "input[name^=\"Input.ReviewedPlan\"][name$=\"AssetLotId\"]")
                .CountAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await ClickFundButtonAsync(page, "Satışı kaydet");
        await page.Locator("#fund-receipt-heading, .validation-summary")
            .First
            .WaitForAsync();

        if (await page.Locator("#fund-receipt-heading").CountAsync() != 1)
        {
            throw new InvalidOperationException(
                "Fund sale post failed: "
                + string.Join(
                    " | ",
                    await page.Locator(".validation-summary")
                        .AllInnerTextsAsync()));
        }

        var saleReceipt = new Uri(page.Url).AbsolutePath;
        var receiptText = await page.Locator("main").InnerTextAsync();

        Assert.Contains("Kullanılan lotlar", receiptText);
        Assert.Contains("PARTIALLY_KNOWN", receiptText);
        Assert.Contains("13,456789 fon birimi", receiptText);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        // Refreshing a receipt must not record anything a second time.
        await page.ReloadAsync(
            new PageReloadOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
        Assert.Equal(saleReceipt, new Uri(page.Url).AbsolutePath);
        Assert.Equal(
            1,
            await page.Locator("#fund-receipt-heading").CountAsync());

        await RunFundCorrectionAsync(
            page,
            baseAddress,
            saleReceipt);

        // Everything survives a restart, because nothing is held in memory.
        await StopHostAfterLeavingPageAsync(page, workspace);
        baseAddress = await workspace.StartHostAsync();

        foreach (var receiptPath in new[]
                 {
                     firstPurchase,
                     secondPurchase,
                     saleReceipt
                 })
        {
            await GoToAsync(page, baseAddress, receiptPath);
            Assert.Equal(
                1,
                await page.Locator("#fund-receipt-heading").CountAsync());
        }

        // The reversed sale still reads back, and says it is not effective.
        Assert.Contains(
            "ters kayıtla iptal edilmiş",
            await page.Locator("main").InnerTextAsync());

        // The host moved to a new port on restart; the caller needs it.
        return baseAddress;
    }

    /// <summary>
    /// Records, moves, corrects, restarts, and independently reads back exact
    /// physical-gold custody using only the reviewed Razor write workflows.
    /// </summary>
    private static async Task<Uri> RunPhysicalGoldLifecycleAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        Uri baseAddress)
    {
        await CreateGoldReferencesAsync(page, baseAddress);

        var bracelet = await RecordPhysicalGoldPurchaseAsync(
            page,
            baseAddress,
            grossWeight: "10",
            finenessCode: "916",
            pieceCount: "1",
            unitPrice: "95",
            consideration: "1000",
            executionDate: "2026-09-12",
            reference: "BROWSER-GOLD-PURCHASE-BRACELET",
            hallmark: "BROWSER-916",
            certificate: "BROWSER-CERTIFICATE-1",
            lotNote: "One synthetic 22K bracelet.",
            includePurchaseCosts: true,
            exerciseKeyboardSubmission: true);

        var group = await RecordPhysicalGoldPurchaseAsync(
            page,
            baseAddress,
            grossWeight: "20",
            finenessCode: "750",
            pieceCount: "2",
            unitPrice: "120",
            consideration: "2400",
            executionDate: "2026-09-13",
            reference: "BROWSER-GOLD-PURCHASE-GROUP",
            hallmark: "BROWSER-750",
            certificate: "BROWSER-CERTIFICATE-2",
            lotNote: "Two synthetic homogeneous gold pieces.",
            includePurchaseCosts: false,
            exerciseKeyboardSubmission: false);

        Assert.NotEqual(bracelet.ReceiptPath, group.ReceiptPath);
        Assert.NotEqual(bracelet.AssetLotId, group.AssetLotId);

        var saleReceipt = await RecordPhysicalGoldSaleAsync(
            page,
            baseAddress,
            group.AssetLotId,
            // Eight decimals make the lot tables as wide as real weights do.
            grossWeight: "7,12345678",
            pieceCount: "1",
            unitPrice: "150",
            consideration: "1200",
            executionDate: "2026-09-14",
            reference: "BROWSER-GOLD-SALE-ORIGINAL");

        var transferReceipt = await RecordPhysicalGoldTransferAsync(
            page,
            baseAddress,
            bracelet.AssetLotId,
            grossWeight: "10",
            pieceCount: "1",
            executionDate: "2026-09-14");

        await GoToAsync(page, baseAddress, saleReceipt);
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Ters kayıt uygunluğunu incele",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#gold-reverse-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Contains(
            "Uygun",
            await page.Locator("main").InnerTextAsync());

        // The correction submission is exercised by keyboard with JavaScript off.
        await page.Locator("#Input_Reason")
            .FillAsync("Synthetic browser correction for the physical-gold sale.");
        await TabToAsync(page, "button[data-final-submit]");
        await page.Keyboard.PressAsync("Enter");
        await page.Locator("#gold-receipt-heading").WaitForAsync();
        Assert.Contains(
            "ayrı bir ters kayıtla düzeltilmiş",
            await page.Locator("main").InnerTextAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Ayrı bir düzeltilmiş işlem başlat",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#gold-sale-heading").WaitForAsync();

        var correctedSaleReceipt = await RecordPhysicalGoldSaleAsync(
            page,
            baseAddress,
            group.AssetLotId,
            grossWeight: "6",
            pieceCount: "1",
            unitPrice: "150",
            consideration: "900",
            executionDate: "2026-09-15",
            reference: "BROWSER-GOLD-SALE-CORRECTED",
            navigate: false);

        await page.ReloadAsync(
            new PageReloadOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
        Assert.Equal(
            correctedSaleReceipt,
            new Uri(page.Url).AbsolutePath);
        Assert.Equal(1, await page.Locator("#gold-receipt-heading").CountAsync());

        await StopHostAfterLeavingPageAsync(page, workspace);
        baseAddress = await workspace.StartHostAsync();

        foreach (var receiptPath in new[]
                 {
                     bracelet.ReceiptPath,
                     group.ReceiptPath,
                     saleReceipt,
                     transferReceipt,
                     correctedSaleReceipt
                 })
        {
            await GoToAsync(page, baseAddress, receiptPath);
            Assert.Equal(
                1,
                await page.Locator("#gold-receipt-heading").CountAsync());
        }

        await AssertPhysicalGoldReadbackAsync(
            baseAddress,
            bracelet,
            group,
            saleReceipt,
            transferReceipt,
            correctedSaleReceipt);

        return baseAddress;
    }

    /// <summary>
    /// M010 over the history the earlier legs posted: a filtered Ledger
    /// search, the Assets drilldown from a position to its lot and
    /// transaction, evidence with a retained synthetic file, one matching and
    /// one out-of-tolerance gold count, a documented exception, and exact
    /// readback after a restart.
    /// </summary>
    /// <remarks>
    /// The statement is dated 2026-09-30, after the gold lifecycle. The
    /// second vault then holds only the transferred 10 g, one-piece bracelet;
    /// the first vault's count of 15 g differs from its ledger quantity
    /// whatever the opening cutover's date. Link candidates are Posted on or
    /// before that date, newest first, 20 to a page. The cutover's openings
    /// take the host operating date, which is later, so the corrected gold
    /// sale of 2026-09-15 heads the first page.
    /// </remarks>
    private static async Task<Uri> RunM010WorkflowsAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        Uri baseAddress)
    {
        // Asset, account and reference filters combine. The original sale and
        // its corrected replacement match; their reversal has no reference.
        await GoToAsync(page, baseAddress, "/ledger");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await SelectOptionContainingAsync(
            page.Locator("#assetId"),
            "(BROWSER_GOLD)");
        await SelectOptionContainingAsync(
            page.Locator("#accountId"),
            "(BROWSER_VAULT)");
        await page.Locator("#reference").FillAsync("BROWSER-GOLD-SALE");
        await TabToAsync(page, "form[role=\"search\"] button[type=\"submit\"]");
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForLoadedUrlAsync(
            new Regex("reference=BROWSER-GOLD-SALE"),
            PageTimeout);
        Assert.Equal(2, await page.Locator(".transaction-card").CountAsync());
        Assert.Equal(
            1,
            await page.Locator(".transaction-card a.status-badge").CountAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await page.Locator(".transaction-card h2 a").First.ClickAsync();
        await page.Locator("#detail-heading").WaitForAsync();
        Assert.Contains(
            "BROWSER-GOLD-SALE-CORRECTED",
            await page.Locator("main").TextContentAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);

        // Assets, by keyboard: filter to the second vault, then follow its
        // gold position to the lot and the lot's acquisition transaction.
        await GoToAsync(page, baseAddress, "/assets");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await SelectOptionContainingAsync(
            page.Locator("#accountId"),
            "(BROWSER_SECOND_VAULT)");
        await TabToAsync(page, "form.filter-panel button[type=\"submit\"]");
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForLoadedUrlAsync(
            new Regex("accountId="),
            PageTimeout);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Equal(1, await page.Locator("section.transaction-card").CountAsync());
        var secondVaultGold = page
            .Locator(
                "section.transaction-card",
                new PageLocatorOptions { HasText = "Browser Test Second Vault" })
            .Locator(
                "li.entry-card",
                new LocatorLocatorOptions { HasText = "BROWSER_GOLD" });
        Assert.Equal(
            "1000000000",
            await secondVaultGold
                .Locator("details.technical-details code")
                .First
                .TextContentAsync());
        await secondVaultGold
            .GetByRole(
                AriaRole.Link,
                new LocatorGetByRoleOptions
                {
                    Name = "Bu pozisyonu açıklayan işlemler",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#ledger-results-heading").WaitForAsync();
        Assert.Equal(1, await page.Locator(".transaction-card").CountAsync());

        await page.AssertResponsiveReflowAsync(PageTimeout);

        await page.GoBackAsync(
            new PageGoBackOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
        var lotsHref = await secondVaultGold
            .GetByRole(
                AriaRole.Link,
                new LocatorGetByRoleOptions
                {
                    Name = "Edinim lotları",
                    Exact = true
                })
            .GetAttributeAsync("href");
        Assert.StartsWith("/assets/lots?", lotsHref, StringComparison.Ordinal);
        await TabToAsync(page, $"a[href=\"{lotsHref}\"]");
        await page.Keyboard.PressAsync("Enter");
        await page.Locator("#lot-results-heading").WaitForAsync();
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        var lot = page.Locator("ol.transaction-list > li.transaction-card");
        Assert.Equal(1, await lot.CountAsync());
        Assert.Contains(
            "Browser Test Second Vault",
            await lot.InnerTextAsync(),
            StringComparison.Ordinal);
        await TabToAsync(page, "a.card-link:has-text(\"Edinim işlemini aç\")");
        await page.Keyboard.PressAsync("Enter");
        await page.Locator("#detail-heading").WaitForAsync();
        Assert.Contains(
            "BROWSER-GOLD-PURCHASE-BRACELET",
            await page.Locator("main").TextContentAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);

        // Evidence with a retained file. The file exists only in memory, so
        // nothing on disk ever holds it apart from the database.
        await GoToAsync(page, baseAddress, "/reconcile");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Yeni kanıt kaydet",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#new-evidence-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await page.Locator("#Input_EffectiveDate").FillAsync("2026-09-30");
        await page.Locator("#Input_Label").FillAsync(EvidenceLabel);
        await page.Locator("#Input_Reference").FillAsync(EvidenceReference);
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser statement note.");
        await page.Locator("#Attachment").SetInputFilesAsync(
            new FilePayload
            {
                Name = EvidenceFileName,
                MimeType = "application/pdf",
                Buffer = EvidencePdf
            });
        await ClickReconcileButtonAsync(page, "Kanıtı kaydet");
        await page.Locator("#evidence-heading").WaitForAsync();
        Assert.Equal(
            EvidenceLabel,
            (await page.Locator("h1").InnerTextAsync()).Trim());
        var evidencePath = new Uri(page.Url).AbsolutePath;
        Assert.Matches("^/reconcile/evidence/[0-9a-f-]{36}$", evidencePath);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await page.Locator(
                "label",
                new PageLocatorOptions { HasText = "BROWSER-GOLD-SALE-CORRECTED" })
            .ClickAsync();
        await ClickReconcileButtonAsync(page, "Seçilen işlemleri bağla");
        await page.Locator("#evidence-links-heading").WaitForAsync();
        Assert.Contains(
            "1 işlem bağlandı",
            await page.Locator("main").InnerTextAsync(),
            StringComparison.Ordinal);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await FollowTransactionToEvidenceAndBackAsync(page, evidencePath);

        await RecordObservationAsync(
            page,
            "(BROWSER_SECOND_VAULT)",
            quantity: "10",
            pieces: "1",
            byKeyboard: false);
        await RecordObservationAsync(
            page,
            "(BROWSER_VAULT)",
            quantity: "15",
            pieces: "1",
            byKeyboard: true);

        await ClickReconcileButtonAsync(page, "Defterle karşılaştır");
        await page.Locator("#run-heading").WaitForAsync();
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        var runPath = new Uri(page.Url).AbsolutePath;
        Assert.Matches("^/reconcile/runs/[0-9a-f-]{36}$", runPath);
        Assert.Equal(1, await page.Locator("[data-state=\"MATCHED\"]").CountAsync());
        Assert.Equal(
            1,
            await page.Locator("[data-state=\"OUT_OF_TOLERANCE\"]").CountAsync());
        Assert.Equal(0, await page.Locator("#run-stale-heading").CountAsync());

        // The documented exception is submitted by keyboard.
        var outOfTolerance = page.Locator(
            "li.transaction-card",
            new PageLocatorOptions
            {
                Has = page.Locator("[data-state=\"OUT_OF_TOLERANCE\"]")
            });
        await outOfTolerance.Locator("textarea[name=\"explanation\"]")
            .FillAsync(ExceptionExplanation);
        await TabToAsync(page, "button:has-text(\"İstisna olarak belgele\")");
        await page.Keyboard.PressAsync("Enter");
        await page.Locator("[data-state=\"DOCUMENTED_EXCEPTION\"]").WaitForAsync();
        Assert.Equal(runPath, new Uri(page.Url).AbsolutePath);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Equal(
            1,
            await page.Locator("[data-state=\"OUT_OF_TOLERANCE\"]").CountAsync());

        // A retained file is only ever downloaded. The download is read and
        // deleted at once, so no browser artifact keeps the evidence.
        // Chromium reports the navigation that turns into a download as an
        // aborted request, so it runs on its own page, outside the journey's
        // request-failure check; the context's loopback guard still applies.
        var downloadPage = await page.Context.NewPageAsync();

        try
        {
            await GoToAsync(downloadPage, baseAddress, evidencePath);
            var download = await downloadPage.RunAndWaitForDownloadAsync(
                () => downloadPage.GetByRole(
                        AriaRole.Link,
                        new PageGetByRoleOptions
                        {
                            Name = "Dosyayı indir",
                            Exact = true
                        })
                    .ClickAsync());
            Assert.Equal(EvidenceFileName, download.SuggestedFilename);
            Assert.Equal(
                EvidencePdf,
                await File.ReadAllBytesAsync(await download.PathAsync()));
            await download.DeleteAsync();
            Assert.Equal(evidencePath, new Uri(downloadPage.Url).AbsolutePath);
        }
        finally
        {
            await downloadPage.CloseAsync();
        }

        // Rendered run items, observations and links, compared after restart.
        await GoToAsync(page, baseAddress, runPath);
        var runItems = await SectionTextAsync(page, "run-items-heading");
        await GoToAsync(page, baseAddress, evidencePath);
        var observations = await SectionTextAsync(
            page,
            "evidence-observations-heading");
        var links = await SectionTextAsync(page, "evidence-links-heading");

        await StopHostAfterLeavingPageAsync(page, workspace);
        baseAddress = await workspace.StartHostAsync();

        await GoToAsync(page, baseAddress, runPath);
        Assert.Equal(runItems, await SectionTextAsync(page, "run-items-heading"));
        Assert.Equal(1, await page.Locator("[data-state=\"MATCHED\"]").CountAsync());
        Assert.Equal(
            1,
            await page.Locator("[data-state=\"OUT_OF_TOLERANCE\"]").CountAsync());
        Assert.Equal(
            1,
            await page.Locator("[data-state=\"DOCUMENTED_EXCEPTION\"]").CountAsync());
        Assert.Equal(0, await page.Locator("#run-stale-heading").CountAsync());
        Assert.Contains(
            ExceptionExplanation,
            await page.Locator("main").InnerTextAsync(),
            StringComparison.Ordinal);

        await GoToAsync(page, baseAddress, evidencePath);
        var evidenceText = await page.Locator("main").TextContentAsync();
        Assert.Contains(EvidenceFileName, evidenceText, StringComparison.Ordinal);
        Assert.Contains(
            Convert.ToHexString(SHA256.HashData(EvidencePdf)).ToLowerInvariant(),
            evidenceText,
            StringComparison.Ordinal);
        Assert.Equal(
            observations,
            await SectionTextAsync(page, "evidence-observations-heading"));
        Assert.Equal(
            2,
            await page.Locator(
                    "section[aria-labelledby=\"evidence-observations-heading\"] li.entry-card")
                .CountAsync());
        Assert.Equal(
            links,
            await SectionTextAsync(page, "evidence-links-heading"));
        Assert.Equal(
            1,
            await page.Locator("#evidence-links-heading")
                .Locator("xpath=..")
                .Locator("li a[href^=\"/ledger/\"]")
                .CountAsync());

        using (var client = new HttpClient { BaseAddress = baseAddress })
        using (var response = await client.GetAsync(
                   $"{evidencePath}?handler=Attachment"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(
                "attachment",
                response.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal(
                "nosniff",
                Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal(EvidencePdf, await response.Content.ReadAsByteArrayAsync());
        }

        await GoToAsync(page, baseAddress, "/reconcile");
        var reconcileText = await page.Locator("main").InnerTextAsync();
        Assert.Contains(EvidenceLabel, reconcileText, StringComparison.Ordinal);
        Assert.Equal(
            1,
            await page.Locator($"a[href=\"{runPath}\"]").CountAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);

        return baseAddress;
    }

    /// <summary>
    /// Adds one gold count for the given vault from the evidence page, through
    /// the review step, and returns to the evidence page.
    /// </summary>
    private static async Task RecordObservationAsync(
        IPage page,
        string accountCode,
        string quantity,
        string pieces,
        bool byKeyboard)
    {
        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Gözlem ekle",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#observe-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await SelectOptionContainingAsync(
            page.Locator("#Input_PortfolioId"),
            "Browser Test Portfolio");
        await SelectOptionContainingAsync(
            page.Locator("#Input_AccountId"),
            accountCode);
        await SelectOptionContainingAsync(
            page.Locator("#Input_AssetId"),
            "(BROWSER_GOLD)");
        await page.Locator("#Input_ObservedQuantity").FillAsync(quantity);
        await page.Locator("#Input_ObservedPieceCount").FillAsync(pieces);

        if (byKeyboard)
        {
            await TabToAsync(page, "button:has-text(\"Gözlemi incele\")");
            await page.Keyboard.PressAsync("Enter");
            await page.Locator("#observe-review-heading").WaitForAsync();
            await TabToAsync(page, "button:has-text(\"Gözlemi kaydet\")");
            await page.Keyboard.PressAsync("Enter");
        }
        else
        {
            await ClickReconcileButtonAsync(page, "Gözlemi incele");
            await page.Locator("#observe-review-heading").WaitForAsync();
            await page.AssertResponsiveReflowAsync(PageTimeout);
            Assert.Contains(
                $"{quantity}00000000",
                await page.Locator("main").TextContentAsync(),
                StringComparison.Ordinal);
            await ClickReconcileButtonAsync(page, "Gözlemi kaydet");
        }

        await page.Locator("#evidence-heading").WaitForAsync();
        Assert.Contains(
            "1 gözlem kaydedildi",
            await page.Locator("main").InnerTextAsync(),
            StringComparison.Ordinal);
        await page.AssertResponsiveReflowAsync(PageTimeout);
    }

    /// <summary>
    /// Opens the linked transaction from the evidence page, follows it to its
    /// evidence and back, and ends on the evidence page.
    /// </summary>
    private static async Task FollowTransactionToEvidenceAndBackAsync(
        IPage page,
        string evidencePath)
    {
        const string transactionLink =
            "section[aria-labelledby=\"evidence-links-heading\"] a[href^=\"/ledger/\"]";
        var evidenceLink =
            $"section[aria-labelledby=\"linked-evidence-heading\"] a[href=\"{evidencePath}\"]";

        await page.Locator(transactionLink).ClickAsync();
        await page.Locator("#linked-evidence-heading").WaitForAsync();
        var transactionPath = new Uri(page.Url).AbsolutePath;
        Assert.Matches("^/ledger/[0-9a-f-]{36}$", transactionPath);
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Contains(
            "işlemin doğru olduğunu kanıtlamaz",
            await SectionTextAsync(page, "linked-evidence-heading"),
            StringComparison.Ordinal);
        Assert.Equal(
            EvidenceLabel,
            (await page.Locator(evidenceLink).InnerTextAsync()).Trim());

        await page.Locator(evidenceLink).ClickAsync();
        await page.Locator("#evidence-links-heading").WaitForAsync();
        Assert.Equal(evidencePath, new Uri(page.Url).AbsolutePath);

        await page.Locator(transactionLink).ClickAsync();
        await page.Locator("#linked-evidence-heading").WaitForAsync();
        Assert.Equal(transactionPath, new Uri(page.Url).AbsolutePath);

        await page.Locator(evidenceLink).ClickAsync();
        await page.Locator("#evidence-links-heading").WaitForAsync();
    }

    /// <summary>
    /// The visible text of the section a heading labels.
    /// </summary>
    private static Task<string> SectionTextAsync(IPage page, string headingId)
        => page.Locator($"#{headingId}")
            .Locator("xpath=..")
            .InnerTextAsync();

    private static Task ClickReconcileButtonAsync(IPage page, string name)
        => page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = name,
                    Exact = true
                })
            .ClickAsync();

    private static async Task CreateGoldReferencesAsync(
        IPage page,
        Uri baseAddress)
    {
        await GoToAsync(page, baseAddress, "/record/opening-balance");
        await OpenReferenceCreateAsync(page);
        await page.Locator("#InstitutionInput_Code")
            .FillAsync("BROWSER_JEWELER");
        await page.Locator("#InstitutionInput_Name")
            .FillAsync("Browser Test Jeweler");
        await page.Locator("#InstitutionInput_TypeCode")
            .SelectOptionAsync("JEWELER");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Kurumu oluştur",
                    Exact = true
                })
            .ClickAsync();

        await OpenReferenceCreateAsync(page);
        await page.Locator("#AccountInput_Code")
            .FillAsync("BROWSER_SECOND_VAULT");
        await page.Locator("#AccountInput_Name")
            .FillAsync("Browser Test Second Vault");
        await page.Locator("#AccountInput_TypeCode")
            .SelectOptionAsync("PHYSICAL_VAULT");
        await page.Locator("#AccountInput_OpenedOn")
            .FillAsync("2026-01-01");
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Hesabı oluştur ve kullan",
                    Exact = true
                })
            .ClickAsync();
        Assert.Contains(
            "BROWSER_SECOND_VAULT",
            await page.Locator("#Input_AccountId option:checked").InnerTextAsync());
    }

    private static async Task<GoldBrowserReceipt>
        RecordPhysicalGoldPurchaseAsync(
            IPage page,
            Uri baseAddress,
            string grossWeight,
            string finenessCode,
            string pieceCount,
            string unitPrice,
            string consideration,
            string executionDate,
            string reference,
            string hallmark,
            string certificate,
            string lotNote,
            bool includePurchaseCosts,
            bool exerciseKeyboardSubmission)
    {
        await GoToAsync(page, baseAddress, "/record/physical-gold-purchase");
        await FillPhysicalGoldTradeScopeAsync(page);
        await page.Locator("#Input_FinenessChoice")
            .SelectOptionAsync(finenessCode);
        await page.Locator("#Input_PieceCount").FillAsync(pieceCount);
        await page.Locator("#Input_CashConsideration")
            .FillAsync(consideration);
        await page.Locator("#Input_ExecutionDate").FillAsync(executionDate);
        await page.Locator("#Input_ExternalReference").FillAsync(reference);
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser physical-gold purchase evidence.");
        await OpenGoldAdvancedAsync(page);
        await page.Locator("#Input_UnitPrice").FillAsync(unitPrice);
        await page.Locator("#Input_Hallmark").FillAsync(hallmark);
        await page.Locator("#Input_CertificateReference")
            .FillAsync(certificate);
        await page.Locator("#Input_LotNote").FillAsync(lotNote);

        if (includePurchaseCosts)
        {
            await page.Locator("#Input_Costs_0__TypeCode")
                .SelectOptionAsync("MAKING_CHARGE");
            await page.Locator("#Input_Costs_0__TreatmentCode")
                .SelectOptionAsync("INCLUDED_IN_CONSIDERATION");
            await page.Locator("#Input_Costs_0__Amount").FillAsync("50");
            await ClickGoldButtonAsync(page, "Bir masraf daha ekle");
            await page.Locator("#Input_Costs_1__TypeCode").WaitForAsync();
            await page.Locator("#Input_Costs_1__TypeCode")
                .SelectOptionAsync("COMMISSION");
            await page.Locator("#Input_Costs_1__TreatmentCode")
                .SelectOptionAsync("ADDITIONAL_CASH_OUTFLOW");
            await page.Locator("#Input_Costs_1__Amount").FillAsync("10");
        }

        await page.Locator("#Input_GrossWeight").FillAsync(grossWeight);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        if (exerciseKeyboardSubmission)
        {
            await TabToAsync(page, "button:has-text(\"Etkiyi gözden geçir\")");
            await page.Keyboard.PressAsync("Enter");
        }
        else
        {
            await ClickGoldButtonAsync(page, "Etkiyi gözden geçir");
        }
        await page.Locator("#gold-purchase-review-heading, .validation-summary")
            .First
            .WaitForAsync();
        Assert.Equal(
            1,
            await page.Locator("#gold-purchase-review-heading").CountAsync());

        var reviewText = await page.Locator("main").InnerTextAsync();
        Assert.Contains("Kesin etkiyi gözden geçirin", reviewText);
        Assert.Contains("BROWSER_GOLD", reviewText);
        if (finenessCode == "916")
        {
            Assert.Contains("9,16 gram saf altın", reviewText);
            Assert.Contains("MAKING_CHARGE", reviewText);
            Assert.Contains("COMMISSION", reviewText);
        }
        else
        {
            Assert.Contains("15 gram saf altın", reviewText);
        }

        await page.AssertResponsiveReflowAsync(PageTimeout);
        await ClickGoldButtonAsync(page, "Altın alımını kaydet");
        await page.Locator("#gold-receipt-heading, .validation-summary")
            .First
            .WaitForAsync();
        Assert.Equal(1, await page.Locator("#gold-receipt-heading").CountAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);
        var receiptPath = new Uri(page.Url).AbsolutePath;
        var lotIdText = await page
            .Locator("#gold-receipt-movements-heading")
            .Locator("xpath=following::table[1]//tbody/tr[1]/td[1]/code")
            .InnerTextAsync();
        var assetLotId = Guid.Parse(lotIdText.Trim());

        if (exerciseKeyboardSubmission)
        {
            // Returning to the reviewed POST and submitting the same hidden
            // idempotency key must replay the original receipt, not add a lot.
            await page.GoBackAsync(
                new PageGoBackOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded
                });
            await page.Locator("#gold-purchase-review-heading").WaitForAsync();
            await ClickGoldButtonAsync(page, "Altın alımını kaydet");
            await page.Locator("#gold-receipt-heading").WaitForAsync();
            Assert.Equal(receiptPath, new Uri(page.Url).AbsolutePath);
        }

        return new GoldBrowserReceipt(
            receiptPath,
            assetLotId);
    }

    private static async Task<string> RecordPhysicalGoldSaleAsync(
        IPage page,
        Uri baseAddress,
        Guid assetLotId,
        string grossWeight,
        string pieceCount,
        string unitPrice,
        string consideration,
        string executionDate,
        string reference,
        bool navigate = true)
    {
        if (navigate)
        {
            await GoToAsync(page, baseAddress, "/record/physical-gold-sale");
        }

        await FillPhysicalGoldTradeScopeAsync(page);
        await ClickGoldButtonAsync(page, "Bu kapsamdaki lotları getir");
        var lot = page.Locator($"[data-gold-lot=\"{assetLotId:D}\"]");
        Assert.Equal(1, await lot.CountAsync());
        await lot.Locator("input[name$='.GrossWeight']")
            .FillAsync(grossWeight);
        await lot.Locator("input[name$='.PieceCount']")
            .FillAsync(pieceCount);
        await page.Locator("#Input_CashConsideration")
            .FillAsync(consideration);
        await page.Locator("#Input_ExecutionDate").FillAsync(executionDate);
        await page.Locator("#Input_ExternalReference").FillAsync(reference);
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser selected-lot gold sale.");
        await OpenGoldAdvancedAsync(page);
        await page.Locator("#Input_UnitPrice").FillAsync(unitPrice);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await ClickGoldButtonAsync(page, "Etkiyi gözden geçir");
        await page.Locator("#gold-sale-review-heading, .validation-summary")
            .First
            .WaitForAsync();
        Assert.Equal(1, await page.Locator("#gold-sale-review-heading").CountAsync());
        Assert.Equal(
            1,
            await page.Locator("#gold-sale-review-heading")
                .Locator("xpath=following::table[1]//tbody/tr")
                .CountAsync());
        var reviewText = await page.Locator("main").InnerTextAsync();
        Assert.Contains(assetLotId.ToString("D"), reviewText);
        Assert.Contains("ADR009_CUMULATIVE_ROUND_HALF_TO_EVEN_V1", reviewText);
        Assert.Contains("KNOWN", reviewText);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await ClickGoldButtonAsync(page, "Altın satışını kaydet");
        await page.Locator("#gold-receipt-heading, .validation-summary")
            .First
            .WaitForAsync();
        Assert.Equal(1, await page.Locator("#gold-receipt-heading").CountAsync());
        await page.AssertResponsiveReflowAsync(PageTimeout);
        return new Uri(page.Url).AbsolutePath;
    }

    private static async Task<string> RecordPhysicalGoldTransferAsync(
        IPage page,
        Uri baseAddress,
        Guid assetLotId,
        string grossWeight,
        string pieceCount,
        string executionDate)
    {
        await GoToAsync(page, baseAddress, "/record/physical-gold-transfer");
        await SelectOptionContainingAsync(
            page.Locator("#Input_SourcePortfolioId"),
            "Browser Test Portfolio");
        await SelectOptionContainingAsync(
            page.Locator("#Input_DestinationPortfolioId"),
            "Browser Test Portfolio");
        await SelectOptionContainingAsync(
            page.Locator("#Input_SourceGoldAccountId"),
            "BROWSER_VAULT");
        await SelectOptionContainingAsync(
            page.Locator("#Input_DestinationGoldAccountId"),
            "BROWSER_SECOND_VAULT");
        await SelectOptionContainingAsync(
            page.Locator("#Input_GoldAssetId"),
            "BROWSER_GOLD");
        await ClickGoldButtonAsync(page, "Bu kapsamdaki lotları getir");

        var lot = page.Locator($"[data-gold-lot=\"{assetLotId:D}\"]");
        Assert.Equal(1, await lot.CountAsync());
        await lot.Locator("input[name$='.GrossWeight']")
            .FillAsync(grossWeight);
        await lot.Locator("input[name$='.PieceCount']")
            .FillAsync(pieceCount);
        await page.Locator("#Input_ExecutionDate").FillAsync(executionDate);
        await page.Locator("#Input_ExternalReference")
            .FillAsync("BROWSER-GOLD-TRANSFER");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser exact custody transfer.");
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await ClickGoldButtonAsync(page, "Etkiyi gözden geçir");
        await page.Locator("#gold-transfer-review-heading, .validation-summary")
            .First
            .WaitForAsync();
        Assert.Equal(
            1,
            await page.Locator("#gold-transfer-review-heading").CountAsync());
        var reviewText = await page.Locator("main").InnerTextAsync();
        Assert.Contains(assetLotId.ToString("D"), reviewText);
        Assert.Contains("Browser Test Vault", reviewText);
        Assert.Contains("Browser Test Second Vault", reviewText);
        Assert.Contains("Değişmez", reviewText);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await ClickGoldButtonAsync(page, "Saklama transferini kaydet");
        await page.Locator("#gold-receipt-heading, .validation-summary")
            .First
            .WaitForAsync();
        Assert.Equal(1, await page.Locator("#gold-receipt-heading").CountAsync());
        var receiptText = await page.Locator("main").InnerTextAsync();
        Assert.Contains("+10 gram — artış", receiptText);
        Assert.Contains("-10 gram — azalış", receiptText);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        return new Uri(page.Url).AbsolutePath;
    }

    private static async Task FillPhysicalGoldTradeScopeAsync(IPage page)
    {
        await SelectOptionContainingAsync(
            page.Locator("#Input_PortfolioId"),
            "Browser Test Portfolio");
        await SelectOptionContainingAsync(
            page.Locator("#Input_GoldAccountId"),
            "BROWSER_VAULT");
        await SelectOptionContainingAsync(
            page.Locator("#Input_CashAccountId"),
            "ANA_HESAP");
        await SelectOptionContainingAsync(
            page.Locator("#Input_GoldAssetId"),
            "BROWSER_GOLD");
        await SelectOptionContainingAsync(
            page.Locator("#Input_CashAssetId"),
            "TRY_NAKIT");
        await SelectOptionContainingAsync(
            page.Locator("#Input_CounterpartyInstitutionId"),
            "BROWSER_JEWELER");
    }

    private static async Task OpenGoldAdvancedAsync(IPage page)
    {
        var details = page.Locator("details.panel");
        if (await details.GetAttributeAsync("open") is null)
        {
            await details.Locator("summary").ClickAsync();
        }
    }

    private static Task ClickGoldButtonAsync(IPage page, string name)
        => page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = name,
                    Exact = true
                })
            .ClickAsync();

    private static async Task AssertPhysicalGoldReadbackAsync(
        Uri baseAddress,
        GoldBrowserReceipt bracelet,
        GoldBrowserReceipt group,
        string originalSaleReceipt,
        string transferReceipt,
        string correctedSaleReceipt)
    {
        using var client = new HttpClient { BaseAddress = baseAddress };
        var households = await client.GetFromJsonAsync<
            NavigationPageResponse<HouseholdNavigationResponse>>(
            "/api/households?pageSize=100");
        var household = Assert.Single(households!.Items);
        var custody = await client.GetFromJsonAsync<
            PhysicalGoldCustodyInventoryResponse>(
            $"/api/households/{household.HouseholdId:D}/physical-gold/custody");
        Assert.NotNull(custody);

        var braceletPosition = Assert.Single(
            custody.Items,
            x => x.AssetLotId == bracelet.AssetLotId);
        Assert.Equal("Browser Test Second Vault", braceletPosition.AccountName);
        Assert.Equal(10_00000000L, braceletPosition.GrossWeightRawE8);
        Assert.Equal(1, braceletPosition.PieceCount);
        Assert.Equal(9.16m, braceletPosition.FineWeightGrams);

        var groupPosition = Assert.Single(
            custody.Items,
            x => x.AssetLotId == group.AssetLotId);
        Assert.Contains("Vault", groupPosition.AccountName, StringComparison.Ordinal);
        Assert.Equal(14_00000000L, groupPosition.GrossWeightRawE8);
        Assert.Equal(1, groupPosition.PieceCount);
        Assert.Equal(10.5m, groupPosition.FineWeightGrams);

        var braceletPurchase = await GetGoldVerificationAsync(
            client,
            household.HouseholdId,
            bracelet.ReceiptPath);
        var groupPurchase = await GetGoldVerificationAsync(
            client,
            household.HouseholdId,
            group.ReceiptPath);
        var originalSale = await GetGoldVerificationAsync(
            client,
            household.HouseholdId,
            originalSaleReceipt);
        var transfer = await GetGoldVerificationAsync(
            client,
            household.HouseholdId,
            transferReceipt);
        var correctedSale = await GetGoldVerificationAsync(
            client,
            household.HouseholdId,
            correctedSaleReceipt);

        Assert.Equal(-101_000, braceletPurchase.Economics.NetCashEffectMinorUnits);
        Assert.Equal(101_000, braceletPurchase.Economics.AcquisitionLotCostMinorUnits);
        Assert.Equal(-240_000, groupPurchase.Economics.NetCashEffectMinorUnits);
        Assert.Equal(120_000, originalSale.Economics.NetCashEffectMinorUnits);
        Assert.NotNull(originalSale.ReversedByTransactionId);
        Assert.False(originalSale.RealizedCost!.SourceSaleIsEffective);
        Assert.Equal(0, transfer.Economics.NetCashEffectMinorUnits);
        Assert.Equal(2, transfer.Allocations.Count);
        Assert.Equal(
            0,
            transfer.Allocations.Sum(x => x.GrossWeightDeltaRawE8));
        Assert.Equal(0, transfer.Allocations.Sum(x => x.PieceDelta));
        Assert.Equal(90_000, correctedSale.Economics.NetCashEffectMinorUnits);
        Assert.Equal(72_000, Assert.Single(correctedSale.RealizedCost!.KnownAmounts).MinorUnits);
        Assert.True(correctedSale.RealizedCost.SourceSaleIsEffective);
    }

    private static async Task<PhysicalGoldActivityVerificationResponse>
        GetGoldVerificationAsync(
            HttpClient client,
            Guid householdId,
            string receiptPath)
    {
        var transactionId = Guid.Parse(
            receiptPath.Split('/', StringSplitOptions.RemoveEmptyEntries)[^2]);
        var response = await client.GetFromJsonAsync<
            PhysicalGoldActivityVerificationResponse>(
            $"/api/households/{householdId:D}/ledger/physical-gold-activities/{transactionId:D}/verification");
        return Assert.IsType<PhysicalGoldActivityVerificationResponse>(response);
    }

    private sealed record GoldBrowserReceipt(
        string ReceiptPath,
        Guid AssetLotId);

    /// <summary>
    /// Corrects a posted fund sale from its receipt, without JavaScript.
    /// </summary>
    /// <remarks>
    /// A correction is the one workflow a household reaches for when
    /// something is already wrong, so it has to work in the plainest possible
    /// browser. The original stays Posted, the reversal is a separate record,
    /// and the consumed lot quantities come back.
    /// </remarks>
    private static async Task RunFundCorrectionAsync(
        IPage page,
        Uri baseAddress,
        string saleReceipt)
    {
        await GoToAsync(page, baseAddress, saleReceipt);
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = "Bu işlemi ters kayıtla düzelt",
                    Exact = true
                })
            .ClickAsync();

        await page.Locator("#fund-reverse-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);

        var eligibility = await page.Locator("main").InnerTextAsync();

        Assert.Contains("Uygun", eligibility);
        Assert.Contains("Geri verilecek lotlar", eligibility);

        // Posting without a reason must be refused, with focus on the field.
        await ClickFundButtonAsync(page, "Kalıcı ters kaydı oluştur");
        await page.Locator(".validation-summary").WaitForAsync();

        Assert.Equal(
            "#Input_Reason",
            await page.Locator(".validation-summary a")
                .First
                .GetAttributeAsync("href"));
        await page.AssertResponsiveReflowAsync(PageTimeout);

        await page.Locator("#Input_Reason")
            .FillAsync("Synthetic browser correction for the fund sale.");

        await ClickFundButtonAsync(page, "Kalıcı ters kaydı oluştur");
        await page.Locator("#fund-receipt-heading").WaitForAsync();

        // Back on the receipt, the correction is reported, not offered again.
        var corrected = await page.Locator("main").InnerTextAsync();

        Assert.Contains("zaten ters kayıtla düzeltilmiş", corrected);
        await page.AssertResponsiveReflowAsync(PageTimeout);

        Assert.Equal(
            0,
            await page.GetByRole(
                    AriaRole.Link,
                    new PageGetByRoleOptions
                    {
                        Name = "Bu işlemi ters kayıtla düzelt",
                        Exact = true
                    })
                .CountAsync());

        /*
         * The sale consumed one hundred and forty units, so reversing it puts
         * all of them back. A corrected sale is then reviewed afresh against
         * the restored holding.
         */
        await GoToAsync(page, baseAddress, "/record/fund-sale");
        await FillFundTradeScopeAsync(page);
        await page.Locator("#Input_Quantity").FillAsync("120");
        await page.Locator("#Input_UnitPrice").FillAsync("15");
        await page.Locator("#Input_CashConsideration").FillAsync("1800");
        await page.Locator("#Input_ExecutionDate").FillAsync("2026-09-11");
        await page.Locator("#Input_ExternalReference")
            .FillAsync("BROWSER-SALE-CORRECTED");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser corrected liquidation.");

        await ClickFundButtonAsync(page, "Gözden geçir");
        await page.Locator("#fund-sale-review-heading").WaitForAsync();

        await ClickFundButtonAsync(page, "Satışı kaydet");
        await page.Locator("#fund-receipt-heading").WaitForAsync();

        Assert.NotEqual(saleReceipt, new Uri(page.Url).AbsolutePath);
    }

    private static async Task<string> RecordFundPurchaseAsync(
        IPage page,
        Uri baseAddress,
        string quantity,
        string unitPrice,
        string consideration,
        string executionDate,
        string reference)
    {
        await GoToAsync(page, baseAddress, "/record/fund-purchase");
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await FillFundTradeScopeAsync(page);
        await page.Locator("#Input_Quantity").FillAsync(quantity);
        await page.Locator("#Input_UnitPrice").FillAsync(unitPrice);
        await page.Locator("#Input_CashConsideration").FillAsync(consideration);
        await page.Locator("#Input_ExecutionDate").FillAsync(executionDate);
        await page.Locator("#Input_ExternalReference").FillAsync(reference);
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser fund purchase.");

        await ClickFundButtonAsync(page, "Gözden geçir");
        await page.Locator("#fund-review-heading, .validation-summary")
            .First
            .WaitForAsync();

        if (await page.Locator("#fund-review-heading").CountAsync() != 1)
        {
            throw new InvalidOperationException(
                "Fund purchase review failed: "
                + string.Join(
                    " | ",
                    await page.Locator(".validation-summary")
                        .AllInnerTextsAsync()));
        }

        await page.AssertResponsiveReflowAsync(PageTimeout);
        await ClickFundButtonAsync(page, "Alımı kaydet");
        await page.Locator("#fund-receipt-heading, .validation-summary")
            .First
            .WaitForAsync();

        if (await page.Locator("#fund-receipt-heading").CountAsync() != 1)
        {
            throw new InvalidOperationException(
                "Fund purchase post failed: "
                + string.Join(
                    " | ",
                    await page.Locator(".validation-summary")
                        .AllInnerTextsAsync()));
        }

        await page.AssertResponsiveReflowAsync(PageTimeout);
        return new Uri(page.Url).AbsolutePath;
    }

    private static async Task FillFundTradeScopeAsync(IPage page)
    {
        await SelectOptionContainingAsync(
            page.Locator("#Input_FundAccountId"),
            "ANA_HESAP");
        await SelectOptionContainingAsync(
            page.Locator("#Input_CashAccountId"),
            "ANA_HESAP");
        await SelectOptionContainingAsync(
            page.Locator("#Input_FundAssetId"),
            "ILK_FON");
        await SelectOptionContainingAsync(
            page.Locator("#Input_CashAssetId"),
            "TRY_NAKIT");
    }

    private static Task ClickFundButtonAsync(IPage page, string name)
        => page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = name,
                    Exact = true
                })
            .ClickAsync();

    private static async Task<string> ReviewAndPostOpeningAsync(IPage page)
    {
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "Açılışı incele",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#opening-review-heading, .validation-summary")
            .First
            .WaitForAsync();
        if (await page.Locator("#opening-review-heading").CountAsync() != 1)
        {
            var validation = await page.Locator(".validation-summary")
                .AllInnerTextsAsync();
            throw new InvalidOperationException(
                "Opening review failed: " + string.Join(" | ", validation));
        }

        await page.AssertResponsiveReflowAsync(PageTimeout);
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions
                {
                    Name = "İncelenen açılışı kalıcı olarak kaydet",
                    Exact = true
                })
            .ClickAsync();
        await page.Locator("#receipt-heading, .validation-summary")
            .First
            .WaitForAsync();
        if (await page.Locator("#receipt-heading").CountAsync() != 1)
        {
            var validation = await page.Locator(".validation-summary")
                .AllInnerTextsAsync();
            throw new InvalidOperationException(
                "Opening post failed: " + string.Join(" | ", validation));
        }

        await page.AssertResponsiveReflowAsync(PageTimeout);
        return new Uri(page.Url).AbsolutePath;
    }

    private static async Task OpenReferenceCreateAsync(IPage page)
    {
        var details = page.Locator("details.reference-create");

        if (await details.GetAttributeAsync("open") is null)
        {
            await details.Locator("summary").ClickAsync();
        }
    }

    private static async Task SelectOptionContainingAsync(
        ILocator select,
        string expectedText)
    {
        var options = select.Locator("option");
        var count = await options.CountAsync();

        for (var index = 0; index < count; index++)
        {
            var option = options.Nth(index);
            var text = await option.InnerTextAsync();

            if (!text.Contains(expectedText, StringComparison.Ordinal))
            {
                continue;
            }

            var value = await option.GetAttributeAsync("value");
            Assert.False(string.IsNullOrWhiteSpace(value));
            await select.SelectOptionAsync(value);
            return;
        }

        throw new InvalidOperationException(
            $"No option containing '{expectedText}' was available.");
    }

    private static async Task<Guid> SeedContributionAsync(Uri baseAddress)
    {
        using var client = new HttpClient
        {
            BaseAddress = baseAddress
        };
        var households = await client.GetFromJsonAsync<
            NavigationPageResponse<HouseholdNavigationResponse>>(
            "/api/households?pageSize=100");
        var household = Assert.Single(households!.Items);
        var portfolios = await client.GetFromJsonAsync<
            NavigationPageResponse<PortfolioNavigationResponse>>(
            $"/api/households/{household.HouseholdId:D}/portfolios?pageSize=100");
        var portfolio = Assert.Single(portfolios!.Items);
        var accounts = await client.GetFromJsonAsync<
            NavigationPageResponse<AccountNavigationResponse>>(
            $"/api/households/{household.HouseholdId:D}/accounts?pageSize=100");
        var account = Assert.Single(
            accounts!.Items,
            item => string.Equals(
                item.Code,
                "ANA_HESAP",
                StringComparison.Ordinal));
        var assets = await client.GetFromJsonAsync<
            NavigationPageResponse<AssetNavigationResponse>>(
            "/api/assets?pageSize=100");
        var cashAsset = Assert.Single(
            assets!.Items,
            item => string.Equals(
                item.Code,
                "TRY_NAKIT",
                StringComparison.Ordinal));
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/ledger/contributions")
        {
            Content = JsonContent.Create(
                new RecordContributionRequest(
                    household.HouseholdId,
                    portfolio.PortfolioId,
                    account.AccountId,
                    cashAsset.AssetId,
                    AmountMinorUnits: 12_345,
                    CurrencyCode: "TRY",
                    CashFlowCategoryCode: "ACADEMIC_INCOME",
                    // M010 orders the Ledger by financial date, then by
                    // posting time. Dated on the host's operating date and
                    // posted last, this contribution is the newest result
                    // whatever date earlier journey steps defaulted to.
                    ExecutionDate: DateOnly.FromDateTime(DateTime.Now),
                    ExternalReference: "BROWSER-JOURNEY-REFERENCE",
                    Note: "Synthetic browser journey note."))
        };
        request.Headers.Add(
            "Idempotency-Key",
            $"browser-{Guid.NewGuid():N}");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content
            .ReadFromJsonAsync<RecordContributionResponse>();
        Assert.NotNull(result);
        return result.TransactionId;
    }

    private static async Task FillWorkspaceAsync(IPage page)
    {
        await page.Locator("#Input_HouseholdName")
            .FillAsync("Browser Test Household");
        await page.Locator("#Input_HouseholdMemberDisplayName")
            .FillAsync("Browser Test Member");
        await page.Locator("#Input_InstitutionName")
            .FillAsync("Browser Test Institution");
        await page.Locator("#Input_PortfolioName")
            .FillAsync("Browser Test Portfolio");
        await page.Locator("#Input_AccountName")
            .FillAsync("Browser Test Account");
        await page.Locator("#Input_FundAssetName")
            .FillAsync("Browser Test Fund");
    }

    private static async Task StopHostAfterLeavingPageAsync(
        IPage page,
        BrowserTestWorkspace workspace)
    {
        // A visible heading can precede resource loads. Keep the host available
        // until the document has loaded and Chromium has left the app origin.
        await page.WaitForLoadedDocumentAsync(PageTimeout);
        await page.GotoAsync("about:blank");
        await workspace.StopHostAsync();
    }

    private static async Task GoToAsync(
        IPage page,
        Uri baseAddress,
        string path)
    {
        var response = await page.GotoAsync(
            new Uri(baseAddress, path).AbsoluteUri,
            new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });

        Assert.NotNull(response);
        Assert.True(response.Ok, $"Navigation to {path} returned {response.Status}.");
    }

    private static async Task AssertPageFrameAsync(IPage page)
    {
        Assert.Equal(1, await page.Locator("h1").CountAsync());
        Assert.Equal(1, await page.Locator("body > header").CountAsync());
        Assert.Equal(1, await page.Locator("body > main#main-content").CountAsync());
        Assert.Equal(1, await page.Locator("body > footer").CountAsync());
        Assert.True(await page.Locator("main#main-content").IsVisibleAsync());
    }

    private static async Task ActivateSkipLinkAsync(IPage page)
    {
        await page.Keyboard.PressAsync("Tab");
        Assert.Equal(1, await page.Locator(".skip-link:focus").CountAsync());
        await page.Keyboard.PressAsync("Enter");
        Assert.Equal(
            1,
            await page.Locator("main#main-content:focus").CountAsync());
    }

    private static async Task TabToAsync(
        IPage page,
        string selector)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await page.Keyboard.PressAsync("Tab");

            if (await page.Locator($"{selector}:focus").CountAsync() == 1)
            {
                return;
            }
        }

        throw new InvalidOperationException(
            $"Keyboard focus did not reach {selector}.");
    }

    private static async Task TabToAndTypeAsync(
        IPage page,
        string selector,
        string value)
    {
        await TabToAsync(page, selector);
        await TypeFocusedAndAssertAsync(page, selector, value);
    }

    private static async Task TypeFocusedAndAssertAsync(
        IPage page,
        string selector,
        string value)
    {
        var field = page.Locator(selector);
        var focusedCount = await page.Locator($"{selector}:focus")
            .CountAsync();
        var activeElement = await page.EvaluateAsync<string>(
            "document.activeElement?.id || document.activeElement?.tagName || 'none'");
        Assert.True(
            focusedCount == 1,
            $"Expected {selector} to be focused; active element was {activeElement}.");
        await field.PressSequentiallyAsync(value);
        Assert.Equal(
            value,
            await field.InputValueAsync());
    }

    private sealed record JourneyOptions(
        bool JavaScriptEnabled,
        bool KeyboardOnly,
        bool EmulateAccessibilityPreferences,
        bool ExerciseOpeningCutover,
        int ViewportWidth,
        int ViewportHeight,
        bool ExerciseFundLifecycle = false,
        bool ExercisePhysicalGoldLifecycle = false,
        bool ExerciseM010Workflows = false,
        bool ExerciseMarketReference = false);
}
