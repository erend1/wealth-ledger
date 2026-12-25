using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Infrastructure.Persistence.Rows;

internal sealed class MarketObservationRow
{
    public Guid Id { get; set; }

    public Guid HouseholdId { get; set; }

    /// <summary>
    /// The normalized, never-null identity of the series, so that one unique
    /// index covers every series shape. A check ties it to the columns below.
    /// </summary>
    public string SeriesKey { get; set; } = null!;

    public MarketSeriesKind SeriesKind { get; set; }

    public Guid? AssetId { get; set; }

    public string? ForeignCurrencyCode { get; set; }

    public DateOnly EffectiveDate { get; set; }

    public MarketRevisionKind RevisionKind { get; set; }

    public Guid? PredecessorId { get; set; }

    public string? Reason { get; set; }

    public MarketQuoteUnit? QuoteUnit { get; set; }

    public string? QuoteCurrencyCode { get; set; }

    public long? PriceE8 { get; set; }

    public long? BidE8 { get; set; }

    public long? AskE8 { get; set; }

    public MarketCaptureMethod? CaptureMethod { get; set; }

    public string? SourceCode { get; set; }

    public string? SourceLabel { get; set; }

    public string? SourceReference { get; set; }

    public DateTime? SourceObservedAtUtc { get; set; }

    public DateTime RecordedAtUtc { get; set; }
}

internal sealed class MarketObservationCommandReceiptRow
{
    public Guid HouseholdId { get; set; }

    public string OperationCode { get; set; } = null!;

    public string IdempotencyKey { get; set; } = null!;

    public string FingerprintAlgorithmCode { get; set; } = null!;

    public int FingerprintVersion { get; set; }

    public string FingerprintValue { get; set; } = null!;

    public Guid ResultObservationId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
