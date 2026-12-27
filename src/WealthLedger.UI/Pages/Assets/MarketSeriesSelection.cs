using System.Globalization;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// The series named by one form or query value.
/// </summary>
/// <remarks>
/// A series is a kind plus at most one identity. Separate kind, asset and
/// currency controls would need a script to stay consistent, so one select
/// carries the whole identity as one token.
/// </remarks>
public sealed record MarketSeriesSelection
{
    private const char Separator = ':';

    private MarketSeriesSelection(MarketSeries series)
    {
        Series = series;
    }

    public MarketSeries Series { get; }

    /// <summary>
    /// <c>FUND_NAV:{asset}</c>, <c>EQUITY_CLOSE:{asset}</c>,
    /// <c>FX_RATE:{currency}</c> or <c>PHYSICAL_GOLD_BID_ASK</c>.
    /// </summary>
    public string Token
    {
        get
        {
            var kind = StableCodes.ToCode(Series.Kind);

            return Series switch
            {
                { AssetId: Guid assetId } => kind + Separator + assetId.ToString("D"),
                { ForeignCurrency: { } currency } => kind + Separator + currency.Value,
                _ => kind
            };
        }
    }

    public MarketSeriesInput ToInput()
        => new(Series.Kind, Series.AssetId, Series.ForeignCurrency?.Value);

    public static MarketSeriesSelection From(MarketSeries series)
    {
        ArgumentNullException.ThrowIfNull(series);

        return new MarketSeriesSelection(series);
    }

    /// <summary>
    /// Accepts only the exact token this UI writes. Whether the household can
    /// use the series is the use case's decision.
    /// </summary>
    public static bool TryParse(string? token, out MarketSeriesSelection? selection)
    {
        selection = null;

        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var separator = token.IndexOf(Separator, StringComparison.Ordinal);
        var code = separator < 0 ? token : token[..separator];
        var identity = separator < 0 ? null : token[(separator + 1)..];

        foreach (var kind in Enum.GetValues<MarketSeriesKind>())
        {
            if (string.Equals(StableCodes.ToCode(kind), code, StringComparison.Ordinal))
            {
                selection = Create(kind, identity);
                return selection is not null;
            }
        }

        return false;
    }

    private static MarketSeriesSelection? Create(MarketSeriesKind kind, string? identity)
    {
        switch (kind)
        {
            case MarketSeriesKind.FundNav or MarketSeriesKind.EquityClose
                when Guid.TryParseExact(identity, "D", out var assetId)
                     && assetId != Guid.Empty:
                return From(MarketSeries.Create(kind, assetId));

            case MarketSeriesKind.FxRate
                when identity is { Length: 3 }
                     && identity.All(character => character is >= 'A' and <= 'Z'):
                return From(MarketSeries.Create(
                    kind,
                    foreignCurrency: new CurrencyCode(identity)));

            case MarketSeriesKind.PhysicalGoldBidAsk when identity is null:
                return From(MarketSeries.Create(kind));

            default:
                return null;
        }
    }
}

public sealed record SeriesOptionGroup(
    string Label,
    IReadOnlyList<ScopeOption> Options);

/// <summary>
/// Everything the shared series picker needs to render one GET form.
/// </summary>
public sealed record SeriesPicker(
    string Page,
    IReadOnlyList<SeriesOptionGroup> Groups,
    string? Selected,
    string SubmitLabel,
    string? Date = null,
    string? Corrects = null)
{
    /// <summary>True when only the household gold series can be offered.</summary>
    public bool OffersOnlyGold => Groups.Count == 1;
}

public static class MarketSeriesOptions
{
    /// <summary>
    /// Offers every series that the loaded masters support. Inactive assets
    /// stay because historical holdings still need dated prices, and the base
    /// currency is left out because it has no exchange rate.
    /// </summary>
    public static IReadOnlyList<SeriesOptionGroup> Build(
        ScopeChoices choices,
        string baseCurrencyCode,
        UiText text)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseCurrencyCode);
        ArgumentNullException.ThrowIfNull(text);

        return new[]
            {
                new SeriesOptionGroup(
                    text["MarketObservations_GroupFunds"],
                    AssetOptions(choices, MarketSeriesKind.FundNav, AssetType.Fund, AssetUnit.FundUnit)),
                new SeriesOptionGroup(
                    text["MarketObservations_GroupEquities"],
                    AssetOptions(choices, MarketSeriesKind.EquityClose, AssetType.Equity, AssetUnit.Share)),
                new SeriesOptionGroup(
                    text["MarketObservations_GroupFx"],
                    choices.Currencies
                        .Where(currency => currency.Code != baseCurrencyCode)
                        .Select(currency => Option(
                            MarketSeries.Create(
                                MarketSeriesKind.FxRate,
                                foreignCurrency: new CurrencyCode(currency.Code)),
                            $"{currency.Name} · {QuoteBasis(text, currency.Code, baseCurrencyCode)}",
                            isActive: true))
                        .ToArray()),
                new SeriesOptionGroup(
                    text["MarketObservations_GroupGold"],
                    [
                        Option(
                            MarketSeries.Create(MarketSeriesKind.PhysicalGoldBidAsk),
                            $"{text["MarketObservations_GoldOption"]} · {baseCurrencyCode}",
                            isActive: true)
                    ])
            }
            .Where(group => group.Options.Count > 0)
            .ToArray();
    }

    internal static string QuoteBasis(
        UiText text,
        string unit,
        string quoteCurrencyCode)
        => string.Format(
            CultureInfo.InvariantCulture,
            text["MarketObservations_QuoteBasis"],
            unit,
            quoteCurrencyCode);

    private static ScopeOption[] AssetOptions(
        ScopeChoices choices,
        MarketSeriesKind kind,
        AssetType type,
        AssetUnit unit)
        => choices.Assets
            .Where(asset => asset.Type == type
                            && asset.BaseUnit == unit
                            && asset.BaseCurrencyCode is not null)
            .Select(asset => Option(
                MarketSeries.Create(kind, asset.AssetId),
                $"{asset.Name} ({asset.Code}) · {asset.BaseCurrencyCode}",
                asset.IsActive))
            .ToArray();

    private static ScopeOption Option(MarketSeries series, string label, bool isActive)
        => new(MarketSeriesSelection.From(series).Token, label, isActive);
}
