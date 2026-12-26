using Microsoft.Playwright;

namespace WealthLedger.UI.BrowserTests;

[Collection(ChromiumCollection.Name)]
public sealed class PageLoadExtensionsTests
{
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

    [Fact]
    public Task WaitForLoadedDocument_ReportsTheReadyStateWhenAResourceNeverLoads()
        => RunWithHeldStylesheetAsync(
            javaScriptEnabled: false,
            async (page, _) =>
            {
                var exception = await Assert.ThrowsAsync<TimeoutException>(
                    () => page.WaitForLoadedDocumentAsync(
                        TimeSpan.FromSeconds(1)));

                Assert.Contains("last ready state", exception.Message);
                Assert.DoesNotContain("'complete'", exception.Message);
            });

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
                               + "<h1>Synthetic</h1>"
                               + "<link rel=\"stylesheet\" href=\"/held.css\">"
                    });
            });
        var page = await context.NewPageAsync();

        try
        {
            await page.GotoAsync(
                PageUrl,
                new PageGotoOptions { WaitUntil = WaitUntilState.Commit });
            await exercise(page, () => stylesheet.TrySetResult());
        }
        finally
        {
            stylesheet.TrySetResult();
        }
    }
}
