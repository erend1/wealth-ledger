using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WealthLedger.UI.BrowserTests;

[Collection(ChromiumCollection.Name)]
public sealed class PageLoadExtensionsTests
{
    private const string StartUrl = "http://127.0.0.1/synthetic-start";

    private const string PageUrl = "http://127.0.0.1/synthetic-page";

    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(60);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WaitForLoadedDocument_WaitsForAPendingStylesheetAndAcceptsALoadedPage(
        bool javaScriptEnabled)
        => RunWithHeldStylesheetAsync(
            javaScriptEnabled,
            async (page, releaseStylesheet) =>
            {
                await GoToHeldPageAsync(page);
                var wait = page.WaitForLoadedDocumentAsync(LoadTimeout);

                Assert.NotSame(
                    wait,
                    await Task.WhenAny(
                        wait,
                        Task.Delay(TimeSpan.FromMilliseconds(500))));

                releaseStylesheet();
                await wait;
                Assert.Equal(
                    "complete",
                    await page.EvaluateAsync<string>("document.readyState"));

                // The load event is in the past now, and none will follow.
                await page.WaitForLoadedDocumentAsync(LoadTimeout);
            });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WaitForLoadedUrl_WaitsForTheNavigationAndItsPendingStylesheet(
        bool javaScriptEnabled)
        => RunWithHeldStylesheetAsync(
            javaScriptEnabled,
            async (page, releaseStylesheet) =>
            {
                var target = new Regex("/synthetic-page$");
                await page.GotoAsync(StartUrl);
                var wait = page.WaitForLoadedUrlAsync(target, LoadTimeout);
                await page.Locator("a").ClickAsync();
                await page.Locator("h1").WaitForAsync();

                Assert.NotSame(
                    wait,
                    await Task.WhenAny(
                        wait,
                        Task.Delay(TimeSpan.FromMilliseconds(500))));

                releaseStylesheet();
                await wait;
                Assert.Equal(PageUrl, page.Url);

                // The navigation and its load event are in the past now.
                await page.WaitForLoadedUrlAsync(target, LoadTimeout);
            });

    [Fact]
    public Task WaitForLoadedDocument_ReportsTheReadyStateWhenAResourceNeverLoads()
        => RunWithHeldStylesheetAsync(
            javaScriptEnabled: false,
            async (page, _) =>
            {
                await GoToHeldPageAsync(page);
                var exception = await Assert.ThrowsAsync<TimeoutException>(
                    () => page.WaitForLoadedDocumentAsync(
                        TimeSpan.FromSeconds(1)));

                Assert.Contains("last ready state", exception.Message);
                Assert.DoesNotContain("'complete'", exception.Message);
            });

    private static Task GoToHeldPageAsync(IPage page)
        => page.GotoAsync(
            PageUrl,
            new PageGotoOptions { WaitUntil = WaitUntilState.Commit });

    private static async Task RunWithHeldStylesheetAsync(
        bool javaScriptEnabled,
        Func<IPage, Action, Task> exercise)
    {
        var stylesheet = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                JavaScriptEnabled = javaScriptEnabled
            });

        // Every request is answered here, so nothing reaches a network.
        await context.RouteAsync(
            "**/*",
            async route =>
            {
                if (route.Request.ResourceType == "stylesheet")
                {
                    await stylesheet.Task;
                    await route.FulfillAsync(
                        new RouteFulfillOptions
                        {
                            ContentType = "text/css",
                            Body = "h1 { color: black; }"
                        });
                    return;
                }

                await route.FulfillAsync(
                    new RouteFulfillOptions
                    {
                        ContentType = "text/html",
                        Body = "<!doctype html><title>Synthetic</title>"
                               + (route.Request.Url == StartUrl
                                   ? "<a href=\"/synthetic-page\">Next</a>"
                                   : "<h1>Synthetic</h1><link "
                                     + "rel=\"stylesheet\" href=\"/held.css\">")
                    });
            });
        var page = await context.NewPageAsync();

        try
        {
            await exercise(page, () => stylesheet.TrySetResult());
        }
        finally
        {
            stylesheet.TrySetResult();
        }
    }
}
