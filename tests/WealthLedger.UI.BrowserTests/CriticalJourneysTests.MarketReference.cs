using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WealthLedger.Api.Contracts;

namespace WealthLedger.UI.BrowserTests;

/// <summary>
/// The M011 legs: market observations, their correction history, and complete,
/// partial and unavailable dated valuations.
/// </summary>
public sealed partial class CriticalJourneysTests
{
    private const string QuoteSourceCode = "BROWSER-BULLETIN";

    private const string QuoteSourceLabel = "Synthetic browser bulletin";

    private const string QuoteSourceReference = "BROWSER-QUOTE-REFERENCE";

    private const string QuoteReason = "Synthetic browser quote correction.";

    private const string RefusedSubmission =
        "Failed to load resource: the server responded with a status of 422 "
        + "(Unprocessable Entity)";

    // The dollar opening precedes every other dated effect of the journeys, so
    // on the second date the dollars are the only holding.
    private const string DollarOpeningDate = "2026-09-01";

    private const string DollarOnlyDate = "2026-09-05";

    // After the dated trades, and before the openings that the cutover dates
    // on the day of the run. Sales then exceed what was held.
    private const string OversoldDate = "2026-09-30";

    private const string ValuationResult =
        "section[aria-labelledby=\"valuation-result-heading\"]";

    private const string RecordForm =
        "form[aria-labelledby=\"observation-form-heading\"]";

    private const string ReplaceForm =
        "form[aria-labelledby=\"observation-replace-heading\"]";

    private const string WithdrawForm =
        "form[aria-labelledby=\"observation-withdraw-heading\"]";

    /// <summary>
    /// Values the history of the earlier legs by pointer: from no value at all
    /// to a complete total, through a stale rate, a replaced fund price and an
    /// equity price that was recorded on the wrong date.
    /// </summary>
    private static async Task<Uri> RunMarketReferenceAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        Uri baseAddress)
    {
        await OpenDollarHoldingAsync(page, baseAddress);

        // Without a rate, a dollar holding has neither a total nor a subtotal.
        await GoToAsync(page, baseAddress, "/assets");
        await page.Locator("main a[href=\"/assets/valuation\"]").ClickAsync();
        await page.Locator("#valuation-heading").WaitForAsync();
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Equal(0, await page.Locator(ValuationResult).CountAsync());
        var today = await page.Locator("#asOf").InputValueAsync();
        await page.Locator("#asOf").FillAsync(DollarOnlyDate);
        await page.Locator("form.filter-panel button[type=\"submit\"]").ClickAsync();
        await page.WaitForLoadedUrlAsync(
            new Regex($"asOf={DollarOnlyDate}"),
            PageTimeout);
        await AssertValuationAsync(
            page,
            "UNAVAILABLE",
            sum: null,
            "BROWSER_USD: FX_MISSING");

        // The reason links to the form for the missing rate and its date. A
        // refused rate is reported at its field and records nothing.
        await FollowIssueAsync(page, "BROWSER_USD", "FX_MISSING", DollarOnlyDate);
        await FillQuoteAsync(page, "Input", "0");
        await page.Locator("#Input_SourceReference").FillAsync(QuoteSourceReference);
        await page.Locator("#Input_SourceObservedAt").FillAsync("2026-09-05T18:30");
        await page.Locator($"{RecordForm} button[type=\"submit\"]").ClickAsync();
        await page.Locator(".validation-summary").WaitForAsync();
        Assert.Equal(
            "#Input_Price",
            await page.Locator(".validation-summary a").GetAttributeAsync("href"));
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await page.Locator("#Input_Price").FillAsync("41,2573");
        var septemberRate = await SubmitRecordAsync(page);
        var recorded = await page.Locator("main").InnerTextAsync();
        Assert.Contains("41,2573 TRY / USD", recorded, StringComparison.Ordinal);
        Assert.Contains("05.09.2026 18:30", recorded, StringComparison.Ordinal);
        Assert.Contains(QuoteSourceLabel, recorded, StringComparison.Ordinal);
        Assert.Contains(QuoteSourceReference, recorded, StringComparison.Ordinal);

        // The rate that the total used is one link away from it.
        await OpenValuationAsync(page, baseAddress, DollarOnlyDate);
        await AssertValuationAsync(
            page,
            "COMPLETE",
            "41.277,93 TRY",
            "BROWSER_USD: 41.277,93 TRY");
        await ValuationLine(page, "BROWSER_USD")
            .Locator("a[href^=\"/assets/observations/\"]")
            .ClickAsync();
        await page.Locator("#observation-facts-heading").WaitForAsync();
        Assert.Equal(septemberRate, new Uri(page.Url).AbsolutePath);

        // On the day of the run that rate is stale: shown, but not used.
        await OpenValuationAsync(page, baseAddress, today);
        await AssertValuationAsync(
            page,
            "PARTIAL",
            "16.295,67 TRY",
            "BROWSER_EQUITY: PRICE_MISSING",
            "BROWSER_GOLD: PRICE_MISSING",
            "BROWSER_USD: FX_STALE",
            "ILK_FON: PRICE_MISSING",
            "TRY_NAKIT: 16.295,67 TRY");
        var staleDollars = await ValuationLine(page, "BROWSER_USD").InnerTextAsync();
        Assert.Contains("Bulunan kur", staleDollars, StringComparison.Ordinal);
        Assert.Contains("41,2573 TRY / USD", staleDollars, StringComparison.Ordinal);
        Assert.Equal(
            1,
            await ValuationLine(page, "BROWSER_USD")
                .Locator("[data-state=\"STALE\"]")
                .CountAsync());

        await FollowIssueAsync(page, "BROWSER_USD", "FX_STALE", today);
        await FillQuoteAsync(page, "Input", "42");
        await SubmitRecordAsync(page);

        await OpenValuationAsync(page, baseAddress, today);
        await FollowIssueAsync(page, "BROWSER_GOLD", "PRICE_MISSING", today);
        await FillQuoteAsync(page, "Input", "5000", ask: "5100,25");
        await SubmitRecordAsync(page);

        await RecordAndReplaceFundPriceAsync(page, baseAddress, today);
        await CorrectEquityDateAsync(page, baseAddress, today);

        // 16,295.67 cash, 33.456789 units at 12.50, 18 shares at 210.75,
        // 42.789 g of fine gold at the bid of 5,000, and 1,000.50 USD at 42.
        await OpenValuationAsync(page, baseAddress, today);
        await AssertValuationAsync(
            page,
            "COMPLETE",
            "276.473,38 TRY",
            "BROWSER_EQUITY: 3.793,50 TRY",
            "BROWSER_GOLD: 213.945,00 TRY",
            "BROWSER_USD: 42.021,00 TRY",
            "ILK_FON: 418,21 TRY",
            "TRY_NAKIT: 16.295,67 TRY");
        Assert.Contains(
            "7 gün",
            await ValuationLine(page, "BROWSER_EQUITY").InnerTextAsync(),
            StringComparison.Ordinal);
        var gold = await ValuationLine(page, "BROWSER_GOLD").InnerTextAsync();
        Assert.Contains("42,789 g", gold, StringComparison.Ordinal);
        Assert.Contains("5.100,25 TRY", gold, StringComparison.Ordinal);

        // The only portfolio holds everything, so its value is the same.
        await SelectOptionContainingAsync(
            page.Locator("#portfolioId"),
            "Browser Test Portfolio");
        await page.Locator("form.filter-panel button[type=\"submit\"]").ClickAsync();
        await page.WaitForLoadedUrlAsync(
            new Regex("portfolioId=[0-9a-f-]{36}"),
            PageTimeout);
        Assert.Contains(
            "276.473,38 TRY",
            await page.Locator($"{ValuationResult} > .summary-card").InnerTextAsync(),
            StringComparison.Ordinal);

        // A dated sale of units that were only opened later keeps its sign.
        await OpenValuationAsync(page, baseAddress, OversoldDate);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        var oversold = ValuationLine(page, "ILK_FON");
        Assert.Equal(1, await oversold.Locator("[data-warning]").CountAsync());
        Assert.StartsWith(
            "-",
            await oversold.Locator("details code").First.TextContentAsync(),
            StringComparison.Ordinal);

        return await AssertMarketReadbackAfterRestartAsync(
            page,
            workspace,
            baseAddress,
            today);
    }

    /// <summary>
    /// Records, replaces and withdraws one exchange rate with the keyboard
    /// alone, and reads what each step does to the value of the dollars.
    /// </summary>
    private static async Task RunMarketReferenceByKeyboardAsync(
        IPage page,
        Uri baseAddress)
    {
        await OpenDollarHoldingAsync(page, baseAddress);

        await ValueTodayByKeyboardAsync(page, baseAddress);
        await AssertValuationAsync(
            page,
            "UNAVAILABLE",
            sum: null,
            "BROWSER_USD: FX_MISSING");

        await PressAsync(page, "li[data-issue=\"FX_MISSING\"] a");
        await page.Locator("#observation-form-heading").WaitForAsync();
        await AssertPageFrameAsync(page);
        await TabToAndTypeAsync(page, "#Input_Price", "0");
        await TabToAndTypeAsync(page, "#Input_SourceCode", QuoteSourceCode);
        await TabToAndTypeAsync(page, "#Input_SourceLabel", QuoteSourceLabel);
        await PressAsync(page, $"{RecordForm} button[type=\"submit\"]");

        // Focus moves to the summary, and from its link to the refused field.
        await page.Locator(".validation-summary:focus").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await PressAsync(page, ".validation-summary a[href=\"#Input_Price\"]");
        Assert.Equal(1, await page.Locator("#Input_Price:focus").CountAsync());
        await page.Keyboard.PressAsync("Control+A");
        await TypeFocusedAndAssertAsync(page, "#Input_Price", "41,5");
        await PressAsync(page, $"{RecordForm} button[type=\"submit\"]");
        await page.Locator("#observation-facts-heading").WaitForAsync();
        await AssertObservationAsync(page, "CURRENT");

        await ValueTodayByKeyboardAsync(page, baseAddress);
        await AssertValuationAsync(
            page,
            "COMPLETE",
            "41.520,75 TRY",
            "BROWSER_USD: 41.520,75 TRY");

        await PressAsync(
            page,
            "[data-asset=\"BROWSER_USD\"] a[href^=\"/assets/observations/\"]");
        await page.Locator("#observation-facts-heading").WaitForAsync();
        var first = new Uri(page.Url).AbsolutePath;
        await TabToAndTypeAsync(page, "#Replace_Price", "42");
        await TabToAndTypeAsync(page, "#Replace_Reason", QuoteReason);
        await PressAsync(page, $"{ReplaceForm} button[type=\"submit\"]");
        var second = await WaitForNextRevisionAsync(page, first);
        await AssertObservationAsync(page, "CURRENT");

        await ValueTodayByKeyboardAsync(page, baseAddress);
        await AssertValuationAsync(
            page,
            "COMPLETE",
            "42.021,00 TRY",
            "BROWSER_USD: 42.021,00 TRY");

        await PressAsync(
            page,
            "[data-asset=\"BROWSER_USD\"] a[href^=\"/assets/observations/\"]");
        await page.Locator("#observation-facts-heading").WaitForAsync();
        Assert.Equal(second, new Uri(page.Url).AbsolutePath);
        await TabToAndTypeAsync(page, "#Withdraw_Reason", QuoteReason);
        await PressAsync(page, $"{WithdrawForm} button:not([name])");
        await WaitForNextRevisionAsync(page, second);
        await AssertObservationAsync(page, "WITHDRAWN");

        // The history is reached by choosing the series in its list.
        await PressAsync(page, "main .page-heading a[href=\"/assets/observations\"]");
        await page.Locator("#series").WaitForAsync();
        await TabToAsync(page, "#series");

        for (var step = 0; step < 10; step++)
        {
            await page.Keyboard.PressAsync("ArrowDown");

            if (await page.Locator("#series").InputValueAsync() == "FX_RATE:USD")
            {
                break;
            }
        }

        Assert.Equal("FX_RATE:USD", await page.Locator("#series").InputValueAsync());
        await PressAsync(page, "form.filter-panel button[type=\"submit\"]");
        await page.Locator("#history-heading").WaitForAsync();
        await AssertHistoryAsync(page, "WITHDRAWN", "REPLACED", "REPLACED");

        await ValueTodayByKeyboardAsync(page, baseAddress);
        await AssertValuationAsync(
            page,
            "UNAVAILABLE",
            sum: null,
            "BROWSER_USD: FX_MISSING");

        // Quotes and values stay out of the browser's own storage.
        Assert.Equal(
            0,
            await page.EvaluateAsync<int>(
                "localStorage.length + sessionStorage.length"));
        Assert.All(
            await page.Context.CookiesAsync(),
            cookie => Assert.StartsWith(
                ".AspNetCore.Antiforgery.",
                cookie.Name,
                StringComparison.Ordinal));
    }

    /// <summary>
    /// Creates the dollar and its cash asset, and opens 1,000.50 USD.
    /// </summary>
    private static async Task OpenDollarHoldingAsync(IPage page, Uri baseAddress)
    {
        await GoToAsync(page, baseAddress, "/record/opening-balance");
        await OpenReferenceCreateAsync(page);
        await page.Locator("#CurrencyInput_Code").FillAsync("USD");
        await page.Locator("#CurrencyInput_Name").FillAsync("Browser Test Dollar");
        await page.Locator("#CurrencyInput_MinorUnitDigits").FillAsync("2");
        await page.Locator("form[action*=\"handler=CreateCurrency\"] button").ClickAsync();
        await page.Locator("#AssetInput_BaseCurrencyCode option[value=\"USD\"]")
            .WaitForAsync(
                new LocatorWaitForOptions { State = WaitForSelectorState.Attached });

        await OpenReferenceCreateAsync(page);
        await page.Locator("#AssetInput_Code").FillAsync("BROWSER_USD");
        await page.Locator("#AssetInput_Name").FillAsync("Browser Test Dollar Cash");
        await page.Locator("#AssetInput_TypeCode").SelectOptionAsync("CURRENCY");
        await page.Locator("#AssetInput_BaseCurrencyCode").SelectOptionAsync("USD");
        await page.Locator("#AssetInput_LotTrackingModeCode").SelectOptionAsync("NONE");
        await page.Locator("form[action*=\"handler=CreateAsset\"] button").ClickAsync();
        await page.Locator("#Input_Quantity").WaitForAsync();

        await SelectOptionContainingAsync(
            page.Locator("#Input_AccountId"),
            "ANA_HESAP");
        await page.Locator("#Input_AsOfDate").FillAsync(DollarOpeningDate);
        await page.Locator("#Input_Quantity").FillAsync("1000,50");
        await page.Locator("#Input_Note")
            .FillAsync("Synthetic browser opening for dollar cash.");
        await ReviewAndPostOpeningAsync(page);
    }

    /// <summary>
    /// Records a wrong fund price and replaces it. Both revisions stay
    /// readable, and reloading a page records nothing again.
    /// </summary>
    private static async Task RecordAndReplaceFundPriceAsync(
        IPage page,
        Uri baseAddress,
        string today)
    {
        await OpenValuationAsync(page, baseAddress, today);
        await FollowIssueAsync(page, "ILK_FON", "PRICE_MISSING", today);
        await FillQuoteAsync(page, "Input", "99");
        var wrong = await SubmitRecordAsync(page);

        await FillQuoteAsync(page, "Replace", "12,5");
        await page.Locator("#Replace_Reason").FillAsync(QuoteReason);
        await page.Locator($"{ReplaceForm} button[type=\"submit\"]").ClickAsync();
        var right = await WaitForNextRevisionAsync(page, wrong);
        await page.ReloadAsync(
            new PageReloadOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
        Assert.Equal(right, new Uri(page.Url).AbsolutePath);
        await AssertObservationAsync(page, "CURRENT");
        var replacement = await page.Locator("main").InnerTextAsync();
        Assert.Contains("12,5 TRY", replacement, StringComparison.Ordinal);
        Assert.Contains(QuoteReason, replacement, StringComparison.Ordinal);

        await ClickLinkAsync(page, "Önceki kayıt");
        await page.WaitForLoadedUrlAsync(new Regex($"{wrong}$"), PageTimeout);
        await AssertObservationAsync(page, "REPLACED");
        Assert.Contains(
            "99 TRY",
            await page.Locator("main").InnerTextAsync(),
            StringComparison.Ordinal);
        Assert.Equal(0, await page.Locator($"{ReplaceForm}, {WithdrawForm}").CountAsync());

        await ClickLinkAsync(page, "Bu serinin geçmişini aç");
        await page.Locator("#history-heading").WaitForAsync();
        await AssertHistoryAsync(page, "CURRENT", "REPLACED");
    }

    /// <summary>
    /// Records an equity close one day too early, where it is already stale,
    /// and corrects its date by withdrawing it and recording it again.
    /// </summary>
    private static async Task CorrectEquityDateAsync(
        IPage page,
        Uri baseAddress,
        string today)
    {
        var valuationDate = DateOnly.ParseExact(today, "yyyy-MM-dd");
        var staleDate = valuationDate.AddDays(-8).ToString("yyyy-MM-dd");
        var lastFreshDate = valuationDate.AddDays(-7).ToString("yyyy-MM-dd");

        await GoToAsync(page, baseAddress, "/assets/observations");
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        await SelectOptionContainingAsync(
            page.Locator("#series"),
            "(BROWSER_EQUITY)");
        await page.Locator("form.filter-panel button[type=\"submit\"]").ClickAsync();
        await page.Locator("#history-heading").WaitForAsync();
        await AssertHistoryAsync(page);
        await ClickLinkAsync(page, "Yeni gözlem kaydet");
        await page.Locator("#observation-form-heading").WaitForAsync();
        await page.Locator("#Input_EffectiveDate").FillAsync(staleDate);
        await FillQuoteAsync(page, "Input", "210,75");
        var wrong = await SubmitRecordAsync(page);

        await OpenValuationAsync(page, baseAddress, today);
        await AssertValuationAsync(
            page,
            "PARTIAL",
            "272.679,88 TRY",
            "BROWSER_EQUITY: PRICE_STALE",
            "BROWSER_GOLD: 213.945,00 TRY",
            "BROWSER_USD: 42.021,00 TRY",
            "ILK_FON: 418,21 TRY",
            "TRY_NAKIT: 16.295,67 TRY");
        Assert.Contains(
            "8 gün",
            await ValuationLine(page, "BROWSER_EQUITY").InnerTextAsync(),
            StringComparison.Ordinal);

        await GoToAsync(page, baseAddress, wrong);
        await page.Locator("#Withdraw_Reason").FillAsync(QuoteReason);
        await page.Locator($"{WithdrawForm} button[value=\"record\"]").ClickAsync();

        // Until the second step is recorded, the page says that it is open.
        await page.Locator("#correction-heading").WaitForAsync();
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Contains(
            "2. adım henüz kaydedilmedi",
            await SectionTextAsync(page, "correction-heading"),
            StringComparison.Ordinal);
        await SelectOptionContainingAsync(
            page.Locator("#series"),
            "(BROWSER_EQUITY)");
        await page.Locator("form.filter-panel button[type=\"submit\"]").ClickAsync();
        await page.Locator("#observation-form-heading").WaitForAsync();
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Equal(
            string.Empty,
            await page.Locator("#Input_EffectiveDate").InputValueAsync());
        await page.Locator("#Input_EffectiveDate").FillAsync(lastFreshDate);
        await FillQuoteAsync(page, "Input", "210,75");
        await SubmitRecordAsync(page);
        Assert.Contains(
            "2. adım tamamlandı",
            await SectionTextAsync(page, "correction-heading"),
            StringComparison.Ordinal);
        Assert.Equal(
            2,
            await page.Locator("section[aria-labelledby=\"correction-heading\"] a")
                .CountAsync());

        await ClickLinkAsync(page, "Bu serinin geçmişini aç");
        await page.Locator("#history-heading").WaitForAsync();
        await AssertHistoryAsync(page, "CURRENT", "WITHDRAWN", "REPLACED");
    }

    /// <summary>
    /// Every valuation and history renders the same after a restart, and the
    /// API derives the same total.
    /// </summary>
    private static async Task<Uri> AssertMarketReadbackAfterRestartAsync(
        IPage page,
        BrowserTestWorkspace workspace,
        Uri baseAddress,
        string today)
    {
        var histories = new List<string>();
        await GoToAsync(page, baseAddress, "/assets/observations");

        foreach (var option in await page.Locator("#series option:not([value=\"\"])")
                     .AllAsync())
        {
            histories.Add(
                "/assets/observations?series="
                + Uri.EscapeDataString((await option.GetAttributeAsync("value"))!));
        }

        // One fund, one equity, the dollar and the household's gold.
        Assert.Equal(4, histories.Count);

        var before = await ReadAsync();
        await StopHostAfterLeavingPageAsync(page, workspace);
        baseAddress = await workspace.StartHostAsync();
        Assert.Equal(before, await ReadAsync());

        using var client = new HttpClient { BaseAddress = baseAddress };
        var households = await client.GetFromJsonAsync<
            NavigationPageResponse<HouseholdNavigationResponse>>(
            "/api/households?pageSize=100");
        var household = Assert.Single(households!.Items);
        var valuation = await client.GetFromJsonAsync<DatedValuationResponse>(
            $"/api/households/{household.HouseholdId:D}/valuations?asOf={today}");
        Assert.Equal("COMPLETE", valuation!.CompletenessCode);
        Assert.Equal(27_647_338, valuation.TotalMinorUnits);

        return baseAddress;

        async Task<List<string>> ReadAsync()
        {
            var sections = new List<string>();

            foreach (var date in new[] { DollarOnlyDate, OversoldDate, today })
            {
                await OpenValuationAsync(page, baseAddress, date);
                sections.Add(await SectionTextAsync(page, "valuation-result-heading"));
            }

            foreach (var history in histories)
            {
                await GoToAsync(page, baseAddress, history);
                sections.Add(await SectionTextAsync(page, "history-heading"));
            }

            return sections;
        }
    }

    private static Task OpenValuationAsync(IPage page, Uri baseAddress, string date)
        => GoToAsync(page, baseAddress, $"/assets/valuation?asOf={date}");

    private static ILocator ValuationLine(IPage page, string assetCode)
        => page.Locator($"li[data-asset=\"{assetCode}\"]");

    /// <summary>
    /// Asserts the completeness, the only sum that it allows, and every line
    /// in order as its amount or the reasons for having none.
    /// </summary>
    private static async Task AssertValuationAsync(
        IPage page,
        string completeness,
        string? sum,
        params string[] expectedLines)
    {
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        var summary = page.Locator($"{ValuationResult} > .summary-card").First;
        Assert.Equal(
            completeness,
            await summary.Locator("[data-state]").GetAttributeAsync("data-state"));
        var sums = await summary.Locator("dl > div:has(.quantity-figure)")
            .AllTextContentsAsync();
        Assert.Equal(
            completeness switch
            {
                "COMPLETE" => ["Toplam değer " + sum],
                "PARTIAL" => ["Bilinen ara toplam " + sum],
                _ => Array.Empty<string>()
            },
            sums.Select(text => Regex.Replace(text, @"\s+", " ").Trim()));

        var lines = new List<string>();

        foreach (var line in await page.Locator("li[data-asset]").AllAsync())
        {
            var amount = await line.Locator(".quantity-figure").TextContentAsync();
            var issues = await line.Locator("li[data-issue]")
                .EvaluateAllAsync<string[]>(
                    "items => items.map(item => item.dataset.issue)");
            Assert.Equal(issues.Length > 0, amount == "Değerlenemedi");
            lines.Add(
                $"{await line.GetAttributeAsync("data-asset")}: "
                + (issues.Length > 0 ? string.Join(", ", issues) : amount));
        }

        Assert.Equal(expectedLines, lines);
    }

    /// <summary>
    /// Follows a line's reason to the form that already names the missing
    /// series and the valuation date.
    /// </summary>
    private static async Task FollowIssueAsync(
        IPage page,
        string assetCode,
        string issueCode,
        string date)
    {
        await ValuationLine(page, assetCode)
            .Locator($"li[data-issue=\"{issueCode}\"] a")
            .ClickAsync();
        await page.Locator("#observation-form-heading").WaitForAsync();
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Equal(
            date,
            await page.Locator("#Input_EffectiveDate").InputValueAsync());
    }

    private static async Task FillQuoteAsync(
        IPage page,
        string prefix,
        string price,
        string? ask = null)
    {
        await page.Locator($"#{prefix}_{(ask is null ? "Price" : "Bid")}")
            .FillAsync(price);

        if (ask is not null)
        {
            await page.Locator($"#{prefix}_Ask").FillAsync(ask);
        }

        await page.Locator($"#{prefix}_SourceCode").FillAsync(QuoteSourceCode);
        await page.Locator($"#{prefix}_SourceLabel").FillAsync(QuoteSourceLabel);
    }

    /// <summary>
    /// Submits the entry form and returns the path of the new observation.
    /// </summary>
    private static async Task<string> SubmitRecordAsync(IPage page)
    {
        await page.Locator($"{RecordForm} button[type=\"submit\"]").ClickAsync();
        await page.Locator("#observation-facts-heading").WaitForAsync();
        await AssertObservationAsync(page, "CURRENT");
        var path = new Uri(page.Url).AbsolutePath;
        Assert.Matches("^/assets/observations/[0-9a-f-]{36}$", path);

        return path;
    }

    /// <summary>
    /// Waits for the page of the revision that followed the given one. Both
    /// pages have the same headings, so only the URL tells them apart.
    /// </summary>
    private static async Task<string> WaitForNextRevisionAsync(
        IPage page,
        string previousPath)
    {
        var previousId = previousPath.Split('/').Last();
        await page.WaitForLoadedUrlAsync(
            new Regex($"/assets/observations/(?!{previousId})[0-9a-f-]{{36}}$"),
            PageTimeout);

        return new Uri(page.Url).AbsolutePath;
    }

    private static async Task AssertObservationAsync(IPage page, string state)
    {
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Equal(
            state,
            await page.Locator(
                    "section[aria-labelledby=\"observation-facts-heading\"] [data-state]")
                .GetAttributeAsync("data-state"));
    }

    private static async Task AssertHistoryAsync(
        IPage page,
        params string[] expectedStates)
    {
        await AssertPageFrameAsync(page);
        await page.AssertResponsiveReflowAsync(PageTimeout);
        Assert.Equal(
            expectedStates,
            await page.Locator("section[aria-labelledby=\"history-heading\"] [data-state]")
                .EvaluateAllAsync<string[]>(
                    "items => items.map(item => item.dataset.state)"));
    }

    private static Task ClickLinkAsync(IPage page, string name)
        => page.GetByRole(
                AriaRole.Link,
                new PageGetByRoleOptions
                {
                    Name = name,
                    Exact = true
                })
            .ClickAsync();

    /// <summary>
    /// Opens the valuation from Assets and submits the offered date.
    /// </summary>
    private static async Task ValueTodayByKeyboardAsync(IPage page, Uri baseAddress)
    {
        await GoToAsync(page, baseAddress, "/assets");
        await PressAsync(page, "main a[href=\"/assets/valuation\"]");
        await page.Locator("#valuation-heading").WaitForAsync();
        await PressAsync(page, "form.filter-panel button[type=\"submit\"]");
        await page.Locator("#valuation-result-heading").WaitForAsync();
    }

    /// <summary>Tabs to a link or button and activates it.</summary>
    private static async Task PressAsync(IPage page, string selector)
    {
        await TabToAsync(page, selector);
        await page.Keyboard.PressAsync("Enter");
    }
}
