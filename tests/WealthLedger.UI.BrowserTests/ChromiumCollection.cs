namespace WealthLedger.UI.BrowserTests;

/// <summary>
/// Keeps the browser test classes from running at the same time, so that only
/// one Chromium and one synthetic host compete for the machine.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ChromiumCollection
{
    internal const string Name = "Chromium";
}
