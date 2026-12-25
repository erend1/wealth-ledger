namespace WealthLedger.Domain.MarketReference
{
    public enum MarketSeriesKind
    {
        FundNav,
        EquityClose,
        FxRate,
        PhysicalGoldBidAsk
    }

    /// <summary>
    /// What one quoted amount buys. Every series kind has exactly one unit.
    /// </summary>
    public enum MarketQuoteUnit
    {
        FundUnit,
        Share,
        ForeignCurrencyUnit,
        FineGram
    }

    public enum MarketRevisionKind
    {
        Initial,
        Replacement,
        Withdrawal
    }

    public enum MarketCaptureMethod
    {
        Manual
    }
}
