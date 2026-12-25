using WealthLedger.Domain.Evidence;

namespace WealthLedger.Domain.MarketReference
{
    /// <summary>
    /// Operator-attributed provenance of one quote.
    /// </summary>
    /// <remarks>
    /// The reference is provenance only and never a retry or uniqueness
    /// identity. A source that supplies only a date has no
    /// <see cref="ObservedAtUtc"/>.
    /// </remarks>
    public sealed record MarketQuoteSource
    {
        public const int MaximumCodeLength = 64;

        public const int MaximumLabelLength = 120;

        public const int MaximumReferenceLength = 128;

        private MarketQuoteSource(
            string code,
            string label,
            string? reference,
            DateTimeOffset? observedAtUtc)
        {
            Code = code;
            Label = label;
            Reference = reference;
            ObservedAtUtc = observedAtUtc;
        }

        public string Code { get; }

        public string Label { get; }

        public string? Reference { get; }

        public DateTimeOffset? ObservedAtUtc { get; }

        public static MarketQuoteSource Create(
            string? code,
            string? label,
            string? reference = null,
            DateTimeOffset? observedAt = null)
        {
            var normalizedCode = code?.Trim() ?? string.Empty;

            if (normalizedCode.Length is 0 or > MaximumCodeLength
                || !normalizedCode.All(IsCodeCharacter))
            {
                throw new ArgumentException(
                    "A source code has 1 to 64 uppercase ASCII letters, digits, dashes or underscores.",
                    nameof(code));
            }

            if (!MarketObservationText.TryNormalize(
                    label,
                    MaximumLabelLength,
                    out var normalizedLabel)
                || normalizedLabel is null)
            {
                throw new ArgumentException(
                    "A source label is required, single-line, and limited to 120 characters.",
                    nameof(label));
            }

            if (!MarketObservationText.TryNormalize(
                    reference,
                    MaximumReferenceLength,
                    out var normalizedReference))
            {
                throw new ArgumentException(
                    "A source reference is single-line and limited to 128 characters.",
                    nameof(reference));
            }

            return new MarketQuoteSource(
                normalizedCode,
                normalizedLabel,
                normalizedReference,
                observedAt?.ToUniversalTime());
        }

        public override string ToString() => nameof(MarketQuoteSource);

        private static bool IsCodeCharacter(char value)
            => value is >= 'A' and <= 'Z'
                or >= '0' and <= '9'
                or '-'
                or '_';
    }

    public static class MarketObservationText
    {
        public const int MaximumReasonLength = 256;

        /// <summary>
        /// Trims single-line plain text. Blank input is valid and becomes
        /// null, so a caller that requires text checks for null.
        /// </summary>
        public static bool TryNormalize(
            string? value,
            int maximumLength,
            out string? normalized)
        {
            normalized = null;

            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            var trimmed = value.Trim();

            if (trimmed.Length > maximumLength
                || trimmed.Any(char.IsControl)
                || !EvidenceText.IsSafeText(trimmed))
            {
                return false;
            }

            normalized = trimmed;
            return true;
        }
    }
}
