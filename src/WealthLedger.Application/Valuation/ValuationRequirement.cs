using WealthLedger.Domain.Assets;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.Valuation;

/// <summary>
/// One observation that a line needs, and the only quote currency it accepts.
/// </summary>
internal sealed record RequiredObservation(
    MarketSeries Series,
    CurrencyCode QuoteCurrency);

/// <summary>
/// The observations one holding needs under the M011 Gate 2 conventions.
/// </summary>
internal sealed record ValuationRequirement(
    bool IsSupported,
    RequiredObservation? Price = null,
    RequiredObservation? Fx = null)
{
    private static readonly ValuationRequirement Unsupported = new(false);

    internal IEnumerable<MarketSeries> Series
        => new[] { Price?.Series, Fx?.Series }.OfType<MarketSeries>();

    internal static ValuationRequirement For(
        ValuationHolding holding,
        CurrencyCode householdCurrency)
    {
        if (holding.AssetBaseCurrency is not { } currency)
        {
            return Unsupported;
        }

        MarketSeriesKind? priceKind;

        switch (holding.AssetType, holding.AssetBaseUnit)
        {
            case (AssetType.Cash or AssetType.Currency, AssetUnit.CurrencyUnit):
                priceKind = null;
                break;

            case (AssetType.Fund, AssetUnit.FundUnit):
                priceKind = MarketSeriesKind.FundNav;
                break;

            case (AssetType.Equity, AssetUnit.Share):
                priceKind = MarketSeriesKind.EquityClose;
                break;

            // Gold is quoted once per household, in the household currency.
            // The contract does not say what that means for a gold asset with
            // another base currency, so no amount is shown for one.
            case (AssetType.PhysicalGold, AssetUnit.GrossGram)
                when currency == householdCurrency:
                priceKind = MarketSeriesKind.PhysicalGoldBidAsk;
                break;

            default:
                return Unsupported;
        }

        if (holding.Exposure.IsZero)
        {
            // Exactly nothing is worth zero without any quote.
            return new ValuationRequirement(true);
        }

        return new ValuationRequirement(
            true,
            priceKind is { } kind
                ? new RequiredObservation(
                    MarketSeries.Create(
                        kind,
                        kind == MarketSeriesKind.PhysicalGoldBidAsk
                            ? null
                            : holding.AssetId),
                    currency)
                : null,
            currency == householdCurrency
                ? null
                : new RequiredObservation(
                    MarketSeries.Create(
                        MarketSeriesKind.FxRate,
                        foreignCurrency: currency),
                    householdCurrency));
    }
}
