using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Domain.MarketReference
{
    /// <summary>
    /// The identity of one observation series inside a household.
    /// </summary>
    /// <remarks>
    /// A fund or equity series is named by its asset, an FX series by its
    /// foreign currency, and physical gold by neither: a household has one
    /// gold series, whatever gold assets it holds.
    /// </remarks>
    public sealed record MarketSeries
    {
        private MarketSeries(
            MarketSeriesKind kind,
            Guid? assetId,
            CurrencyCode? foreignCurrency)
        {
            Kind = kind;
            AssetId = assetId;
            ForeignCurrency = foreignCurrency;
        }

        public MarketSeriesKind Kind { get; }

        public Guid? AssetId { get; }

        public CurrencyCode? ForeignCurrency { get; }

        public MarketQuoteUnit QuoteUnit
            => Kind switch
            {
                MarketSeriesKind.FundNav => MarketQuoteUnit.FundUnit,
                MarketSeriesKind.EquityClose => MarketQuoteUnit.Share,
                MarketSeriesKind.FxRate => MarketQuoteUnit.ForeignCurrencyUnit,
                _ => MarketQuoteUnit.FineGram
            };

        public static MarketSeries Create(
            MarketSeriesKind kind,
            Guid? assetId = null,
            CurrencyCode? foreignCurrency = null)
        {
            if (assetId == Guid.Empty)
            {
                throw new ArgumentException(
                    "A series asset identity cannot be empty.",
                    nameof(assetId));
            }

            var hasExpectedIdentity = kind switch
            {
                MarketSeriesKind.FundNav or MarketSeriesKind.EquityClose =>
                    assetId is not null && foreignCurrency is null,
                MarketSeriesKind.FxRate =>
                    assetId is null && foreignCurrency is not null,
                MarketSeriesKind.PhysicalGoldBidAsk =>
                    assetId is null && foreignCurrency is null,
                _ => throw new ArgumentOutOfRangeException(
                    nameof(kind),
                    kind,
                    "Unsupported market series kind.")
            };

            if (!hasExpectedIdentity)
            {
                throw new ArgumentException(
                    "The series identity does not match its kind.",
                    nameof(kind));
            }

            return new MarketSeries(kind, assetId, foreignCurrency);
        }
    }
}
