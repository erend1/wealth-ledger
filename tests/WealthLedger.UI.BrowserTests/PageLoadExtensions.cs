using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WealthLedger.UI.BrowserTests;

internal static class PageLoadExtensions
{
    private static readonly TimeSpan PollInterval =
        TimeSpan.FromMilliseconds(25);

    /// <summary>
    /// Waits until the current document and its resources have loaded.
    /// </summary>
    /// <remarks>
    /// Playwright .NET 1.62 checks for a past load event and only then
    /// subscribes to the next one, while another thread delivers the events.
    /// A load event between those two steps is lost, and WaitForLoadStateAsync
    /// then times out on a loaded page
    /// (https://github.com/microsoft/playwright-dotnet/issues/3399, fixed in
    /// 1.66.0). Reading the state of the document again and again cannot miss
    /// it. The loop runs here and not in the page: WaitForFunctionAsync checks
    /// again from an animation frame, which never runs when JavaScript is
    /// disabled.
    ///
    /// Call this only after the target document is visible or its navigation
    /// has returned, so that the document it reads is the one that matters.
    /// </remarks>
    internal static async Task WaitForLoadedDocumentAsync(
        this IPage page,
        TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(page);

        using var deadline = new CancellationTokenSource(timeout);
        string? readyState = null;

        try
        {
            while (true)
            {
                // EvaluateAsync has no timeout of its own.
                readyState = await page
                    .EvaluateAsync<string>("document.readyState")
                    .WaitAsync(deadline.Token);

                if (readyState == "complete")
                {
                    return;
                }

                await Task.Delay(PollInterval, deadline.Token);
            }
        }
        catch (OperationCanceledException)
            when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"The document did not finish loading within {timeout}. "
                + $"Its last ready state was '{readyState ?? "unknown"}'.");
        }
    }

    /// <summary>
    /// Waits until the page has moved to a matching URL and that document has
    /// loaded. Each of the two waits may take up to the timeout.
    /// </summary>
    /// <remarks>
    /// WaitForURLAsync loses navigations and load events in the same way as
    /// WaitForLoadStateAsync
    /// (https://github.com/microsoft/playwright-dotnet/issues/3364). The URL
    /// assertion reads the current URL again on every retry instead.
    /// </remarks>
    internal static async Task WaitForLoadedUrlAsync(
        this IPage page,
        Regex url,
        TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(url);

        await Assertions.Expect(page).ToHaveURLAsync(
            url,
            new PageAssertionsToHaveURLOptions
            {
                Timeout = (float)timeout.TotalMilliseconds
            });
        await page.WaitForLoadedDocumentAsync(timeout);
    }
}
