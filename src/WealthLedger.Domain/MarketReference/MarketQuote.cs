using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Domain.MarketReference
{
    /// <summary>
    /// One positive E8 price or rate, or one gold bid/ask pair, with its
    /// explicit unit and currency.
    /// </summary>
    /// <remarks>
    /// <see cref="UnitPrice"/> admits zero because a trade price can be zero.
    /// A market quote cannot, so it is checked again here.
    /// </remarks>
    public sealed record MarketQuote
    {
        private MarketQuote(
            MarketQuoteUnit unit,
            CurrencyCode currency,
            UnitPrice? price,
            UnitPrice? bid,
            UnitPrice? ask)
        {
            Unit = unit;
            Currency = currency;
            Price = price;
            Bid = bid;
            Ask = ask;
        }

        public MarketQuoteUnit Unit { get; }

        public CurrencyCode Currency { get; }

        public UnitPrice? Price { get; }

        public UnitPrice? Bid { get; }

        public UnitPrice? Ask { get; }

        public static MarketQuote Create(
            MarketQuoteUnit unit,
            CurrencyCode currency,
            long? priceRawE8 = null,
            long? bidRawE8 = null,
            long? askRawE8 = null)
        {
            ArgumentNullException.ThrowIfNull(currency);

            if (!Enum.IsDefined(unit))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(unit),
                    unit,
                    "Unsupported market quote unit.");
            }

            var hasExpectedShape = unit == MarketQuoteUnit.FineGram
                ? priceRawE8 is null && bidRawE8 is not null && askRawE8 is not null
                : priceRawE8 is not null && bidRawE8 is null && askRawE8 is null;

            if (!hasExpectedShape)
            {
                throw new ArgumentException(
                    "Gold is quoted as a bid/ask pair and every other unit as one price.",
                    nameof(unit));
            }

            if (priceRawE8 is <= 0 || bidRawE8 is <= 0 || askRawE8 is <= 0)
            {
                throw new ArgumentException("A market quote must be positive.");
            }

            if (bidRawE8 > askRawE8)
            {
                throw new ArgumentException(
                    "A bid cannot exceed its ask.",
                    nameof(bidRawE8));
            }

            return new MarketQuote(
                unit,
                currency,
                ToUnitPrice(priceRawE8, currency),
                ToUnitPrice(bidRawE8, currency),
                ToUnitPrice(askRawE8, currency));
        }

        // Quotes stay out of logs and diagnostics.
        public override string ToString() => nameof(MarketQuote);

        private static UnitPrice? ToUnitPrice(long? rawE8, CurrencyCode currency)
            => rawE8 is long value
                ? UnitPrice.FromRaw(value, currency)
                : null;
    }
}
