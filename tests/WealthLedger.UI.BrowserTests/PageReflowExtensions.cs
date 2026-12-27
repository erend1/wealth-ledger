using Microsoft.Playwright;

namespace WealthLedger.UI.BrowserTests;

internal static class PageReflowExtensions
{
    /// <summary>
    /// The supported widths that docs/UX_MVP.md names: a desktop and a phone
    /// viewport, and the half of each that 200% browser zoom leaves.
    /// </summary>
    private static readonly int[] SupportedWidths = [1280, 640, 390, 195];

    /// <summary>
    /// Opens every closed details element, measures the document, and closes
    /// them again before anything else can run or be painted.
    /// </summary>
    /// <remarks>
    /// The scroll width of the document leaves out content that scrolls
    /// inside its own container, such as the primary navigation. The element
    /// list only explains a failure, so it leaves that content out too.
    /// </remarks>
    private const string MeasureScript =
        """
        () => {
            const closed = [...document.querySelectorAll('details:not([open])')];
            closed.forEach(details => details.open = true);

            const root = document.documentElement;
            const scrollsInside = element => {
                for (let parent = element.parentElement;
                     parent && parent !== document.body;
                     parent = parent.parentElement) {
                    if (getComputedStyle(parent).overflowX !== 'visible') {
                        return true;
                    }
                }

                return false;
            };
            // Text can leave a box that itself still fits.
            const rightEdge = element => Math.max(
                element.getBoundingClientRect().right,
                ...[...element.childNodes]
                    .filter(node => node.nodeType === Node.TEXT_NODE)
                    .map(text => {
                        const range = document.createRange();
                        range.selectNodeContents(text);
                        return range.getBoundingClientRect().right;
                    }));
            const scrollWidth = root.scrollWidth;
            const wide = scrollWidth <= root.clientWidth
                ? []
                : [...document.body.querySelectorAll('*')].filter(element =>
                    rightEdge(element) > root.clientWidth
                    && !scrollsInside(element));
            const wideElements = wide
                .filter(element => !wide.some(other =>
                    other !== element && element.contains(other)))
                .slice(0, 5)
                .map(element =>
                    element.tagName.toLowerCase()
                    + (element.id ? '#' + element.id : '')
                    + [...element.classList].map(name => '.' + name).join('')
                    + ' to '
                    + rightEdge(element).toFixed(1));

            closed.forEach(details => details.open = false);
            return { scrollWidth, wideElements };
        }
        """;

    /// <summary>
    /// Asserts that the loaded page fits every supported width with every
    /// details element open, and restores the viewport.
    /// </summary>
    /// <remarks>
    /// Call this once the target document is visible, as for
    /// <see cref="PageLoadExtensions.WaitForLoadedDocumentAsync"/>. Without
    /// its style sheets a page would be measured in the wrong layout.
    /// </remarks>
    internal static async Task AssertResponsiveReflowAsync(
        this IPage page,
        TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(page);

        var viewport = page.ViewportSize;
        Assert.NotNull(viewport);
        await page.WaitForLoadedDocumentAsync(timeout);

        foreach (var width in SupportedWidths)
        {
            await page.SetViewportSizeAsync(width, viewport.Height);
            await AssertFitsWidthAsync(page, width);
        }

        await page.SetViewportSizeAsync(viewport.Width, viewport.Height);
    }

    private static async Task AssertFitsWidthAsync(IPage page, int width)
    {
        var bounds = await page.Locator("main#main-content")
            .BoundingBoxAsync();
        Assert.NotNull(bounds);
        Assert.True(bounds.X >= -0.5);
        Assert.True(bounds.X + bounds.Width <= width + 0.5);

        var measured = await page.EvaluateAsync<Measurement>(MeasureScript);
        Assert.True(
            measured.ScrollWidth <= width,
            $"{new Uri(page.Url).AbsolutePath} is {measured.ScrollWidth} px "
            + $"wide in a {width} px viewport. Elements past the edge: "
            + string.Join(", ", measured.WideElements));
    }

    private sealed class Measurement
    {
        public int ScrollWidth { get; set; }

        public string[] WideElements { get; set; } = [];
    }
}
