namespace WealthLedger.Domain.MarketReference
{
    /// <summary>
    /// One immutable revision of a household's market observation for one
    /// series and effective date.
    /// </summary>
    /// <remarks>
    /// An observation is reference evidence, never a ledger fact. The first
    /// revision opens the slot. Every later one names the revision it follows
    /// and a reason, so a slot is one unbranched chain. A withdrawal carries
    /// no quote or source, and a later replacement can restore the slot.
    /// </remarks>
    public sealed class MarketObservation
    {
        private MarketObservation(
            Guid id,
            Guid householdId,
            MarketSeries series,
            DateOnly effectiveDate,
            MarketRevisionKind revisionKind,
            Guid? predecessorId,
            string? reason,
            MarketQuote? quote,
            MarketQuoteSource? source,
            MarketCaptureMethod? captureMethod,
            DateTimeOffset recordedAtUtc)
        {
            ArgumentNullException.ThrowIfNull(series);

            if (id == Guid.Empty || householdId == Guid.Empty || predecessorId == Guid.Empty)
            {
                throw new ArgumentException(
                    "Market observation identities cannot be empty.");
            }

            if (!Enum.IsDefined(revisionKind))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(revisionKind),
                    revisionKind,
                    "Unsupported market observation revision kind.");
            }

            if (!MarketObservationText.TryNormalize(
                    reason,
                    MarketObservationText.MaximumReasonLength,
                    out var normalizedReason))
            {
                throw new ArgumentException(
                    "A revision reason is single-line and limited to 256 characters.",
                    nameof(reason));
            }

            var isInitial = revisionKind == MarketRevisionKind.Initial;

            if (isInitial != (predecessorId is null)
                || isInitial != (normalizedReason is null)
                || predecessorId == id)
            {
                throw new ArgumentException(
                    "Every revision after the first names another revision and a reason.",
                    nameof(predecessorId));
            }

            var isWithdrawal = revisionKind == MarketRevisionKind.Withdrawal;

            if (isWithdrawal != (quote is null)
                || isWithdrawal != (source is null)
                || isWithdrawal != (captureMethod is null))
            {
                throw new ArgumentException(
                    "A withdrawal has no quote or source, and every other revision has both.",
                    nameof(quote));
            }

            if (captureMethod is { } method && !Enum.IsDefined(method))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(captureMethod),
                    captureMethod,
                    "Unsupported market observation capture method.");
            }

            if (quote is not null
                && (quote.Unit != series.QuoteUnit
                    || quote.Currency == series.ForeignCurrency))
            {
                throw new ArgumentException(
                    "The quote unit or currency does not match the series convention.",
                    nameof(quote));
            }

            if (source?.ObservedAtUtc > recordedAtUtc)
            {
                throw new ArgumentException(
                    "A source instant cannot be later than the recording time.",
                    nameof(source));
            }

            Id = id;
            HouseholdId = householdId;
            Series = series;
            EffectiveDate = effectiveDate;
            RevisionKind = revisionKind;
            PredecessorId = predecessorId;
            Reason = normalizedReason;
            Quote = quote;
            Source = source;
            CaptureMethod = captureMethod;
            RecordedAtUtc = recordedAtUtc.ToUniversalTime();
        }

        public Guid Id { get; }

        public Guid HouseholdId { get; }

        public MarketSeries Series { get; }

        public DateOnly EffectiveDate { get; }

        public MarketRevisionKind RevisionKind { get; }

        public Guid? PredecessorId { get; }

        public string? Reason { get; }

        public MarketQuote? Quote { get; }

        public MarketQuoteSource? Source { get; }

        public MarketCaptureMethod? CaptureMethod { get; }

        public DateTimeOffset RecordedAtUtc { get; }

        public static MarketObservation Record(
            Guid id,
            Guid householdId,
            MarketSeries series,
            DateOnly effectiveDate,
            MarketQuote quote,
            MarketQuoteSource source,
            DateTimeOffset recordedAtUtc)
            => new(
                id,
                householdId,
                series,
                effectiveDate,
                MarketRevisionKind.Initial,
                predecessorId: null,
                reason: null,
                quote,
                source,
                MarketCaptureMethod.Manual,
                recordedAtUtc);

        /// <summary>
        /// Follows this revision with a new quote, which also restores a
        /// withdrawn slot.
        /// </summary>
        public MarketObservation Replace(
            Guid id,
            MarketQuote quote,
            MarketQuoteSource source,
            string reason,
            DateTimeOffset recordedAtUtc)
            => new(
                id,
                HouseholdId,
                Series,
                EffectiveDate,
                MarketRevisionKind.Replacement,
                Id,
                reason,
                quote,
                source,
                MarketCaptureMethod.Manual,
                recordedAtUtc);

        public MarketObservation Withdraw(
            Guid id,
            string reason,
            DateTimeOffset recordedAtUtc)
        {
            if (RevisionKind == MarketRevisionKind.Withdrawal)
            {
                throw new InvalidOperationException(
                    "A withdrawn market observation cannot be withdrawn again.");
            }

            return new MarketObservation(
                id,
                HouseholdId,
                Series,
                EffectiveDate,
                MarketRevisionKind.Withdrawal,
                Id,
                reason,
                quote: null,
                source: null,
                captureMethod: null,
                recordedAtUtc);
        }

        /// <summary>
        /// Rebuilds a stored revision and refuses one that breaks any rule a
        /// newly recorded revision must satisfy.
        /// </summary>
        public static MarketObservation Restore(
            Guid id,
            Guid householdId,
            MarketSeries series,
            DateOnly effectiveDate,
            MarketRevisionKind revisionKind,
            Guid? predecessorId,
            string? reason,
            MarketQuote? quote,
            MarketQuoteSource? source,
            MarketCaptureMethod? captureMethod,
            DateTimeOffset recordedAtUtc)
            => new(
                id,
                householdId,
                series,
                effectiveDate,
                revisionKind,
                predecessorId,
                reason,
                quote,
                source,
                captureMethod,
                recordedAtUtc);
    }
}
