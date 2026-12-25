using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WealthLedger.Infrastructure.Persistence.Rows;

namespace WealthLedger.Infrastructure.Persistence.Mapping;

internal sealed class MarketObservationConfiguration
    : IEntityTypeConfiguration<MarketObservationRow>
{
    // Keyset order and instant comparison are text comparisons, so the text
    // must have the one normalized shape.
    private const string UtcTimestampPattern =
        "'[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9].[0-9][0-9][0-9][0-9][0-9][0-9][0-9]Z'";

    public void Configure(EntityTypeBuilder<MarketObservationRow> builder)
    {
        builder.ToTable("MarketObservation", table =>
        {
            table.HasCheckConstraint(
                "CK_MarketObservation_Series",
                """
                ("SeriesKindCode" IN ('FUND_NAV', 'EQUITY_CLOSE') AND "AssetId" IS NOT NULL AND "ForeignCurrencyCode" IS NULL AND "SeriesKey" = "SeriesKindCode" || ':' || "AssetId") OR ("SeriesKindCode" = 'FX_RATE' AND "AssetId" IS NULL AND "ForeignCurrencyCode" IS NOT NULL AND "SeriesKey" = 'FX_RATE:' || "ForeignCurrencyCode") OR ("SeriesKindCode" = 'PHYSICAL_GOLD_BID_ASK' AND "AssetId" IS NULL AND "ForeignCurrencyCode" IS NULL AND "SeriesKey" = 'PHYSICAL_GOLD_BID_ASK')
                """);
            table.HasCheckConstraint(
                "CK_MarketObservation_EffectiveDate",
                "\"EffectiveDate\" IS date(\"EffectiveDate\")");
            table.HasCheckConstraint(
                "CK_MarketObservation_Revision",
                """
                ("RevisionKindCode" = 'INITIAL' AND "PredecessorId" IS NULL AND "Reason" IS NULL) OR ("RevisionKindCode" IN ('REPLACEMENT', 'WITHDRAWAL') AND "PredecessorId" IS NOT NULL AND "PredecessorId" <> "Id" AND "Reason" IS NOT NULL AND length("Reason") BETWEEN 1 AND 256)
                """);
            table.HasCheckConstraint(
                "CK_MarketObservation_Quote",
                """
                ("RevisionKindCode" = 'WITHDRAWAL' AND "QuoteUnitCode" IS NULL AND "QuoteCurrencyCode" IS NULL AND "PriceE8" IS NULL AND "BidE8" IS NULL AND "AskE8" IS NULL) OR ("RevisionKindCode" <> 'WITHDRAWAL' AND "QuoteCurrencyCode" IS NOT NULL AND (("SeriesKindCode" = 'PHYSICAL_GOLD_BID_ASK' AND "QuoteUnitCode" IS 'FINE_GRAM' AND "PriceE8" IS NULL AND typeof("BidE8") = 'integer' AND typeof("AskE8") = 'integer' AND "BidE8" > 0 AND "BidE8" <= "AskE8") OR ("SeriesKindCode" <> 'PHYSICAL_GOLD_BID_ASK' AND "QuoteUnitCode" IS (CASE "SeriesKindCode" WHEN 'FUND_NAV' THEN 'FUND_UNIT' WHEN 'EQUITY_CLOSE' THEN 'SHARE' ELSE 'FOREIGN_CURRENCY_UNIT' END) AND typeof("PriceE8") = 'integer' AND "PriceE8" > 0 AND "BidE8" IS NULL AND "AskE8" IS NULL)))
                """);
            table.HasCheckConstraint(
                "CK_MarketObservation_Source",
                """
                ("RevisionKindCode" = 'WITHDRAWAL' AND "CaptureMethodCode" IS NULL AND "SourceCode" IS NULL AND "SourceLabel" IS NULL AND "SourceReference" IS NULL AND "SourceObservedAtUtc" IS NULL) OR ("RevisionKindCode" <> 'WITHDRAWAL' AND "CaptureMethodCode" IS 'MANUAL' AND "SourceCode" IS NOT NULL AND length("SourceCode") BETWEEN 1 AND 64 AND "SourceCode" NOT GLOB '*[^A-Z0-9_-]*' AND "SourceLabel" IS NOT NULL AND length("SourceLabel") BETWEEN 1 AND 120 AND ("SourceReference" IS NULL OR length("SourceReference") BETWEEN 1 AND 128))
                """);
            table.HasCheckConstraint(
                "CK_MarketObservation_Instants",
                $"\"RecordedAtUtc\" GLOB {UtcTimestampPattern} AND (\"SourceObservedAtUtc\" IS NULL OR (\"SourceObservedAtUtc\" GLOB {UtcTimestampPattern} AND \"SourceObservedAtUtc\" <= \"RecordedAtUtc\"))");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasUuidTextConversion()
            .ValueGeneratedNever();

        builder.Property(x => x.HouseholdId)
            .HasUuidTextConversion();

        builder.Property(x => x.SeriesKey)
            .HasColumnType("TEXT")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.SeriesKind)
            .HasColumnName("SeriesKindCode")
            .HasColumnType("TEXT")
            .HasMaxLength(32)
            .HasConversion(StableCodeMappings.MarketSeriesKindConverter);

        builder.Property(x => x.AssetId)
            .HasUuidTextConversion();

        builder.Property(x => x.ForeignCurrencyCode)
            .HasColumnType("TEXT")
            .HasMaxLength(3);

        builder.Property(x => x.EffectiveDate)
            .HasDateTextConversion();

        builder.Property(x => x.RevisionKind)
            .HasColumnName("RevisionKindCode")
            .HasColumnType("TEXT")
            .HasMaxLength(16)
            .HasConversion(StableCodeMappings.MarketRevisionKindConverter);

        builder.Property(x => x.PredecessorId)
            .HasUuidTextConversion();

        builder.Property(x => x.Reason)
            .HasColumnType("TEXT")
            .HasMaxLength(256);

        builder.Property(x => x.QuoteUnit)
            .HasColumnName("QuoteUnitCode")
            .HasColumnType("TEXT")
            .HasMaxLength(32)
            .HasConversion(StableCodeMappings.MarketQuoteUnitConverter);

        builder.Property(x => x.QuoteCurrencyCode)
            .HasColumnType("TEXT")
            .HasMaxLength(3);

        builder.Property(x => x.PriceE8)
            .HasColumnType("INTEGER");

        builder.Property(x => x.BidE8)
            .HasColumnType("INTEGER");

        builder.Property(x => x.AskE8)
            .HasColumnType("INTEGER");

        builder.Property(x => x.CaptureMethod)
            .HasColumnName("CaptureMethodCode")
            .HasColumnType("TEXT")
            .HasMaxLength(16)
            .HasConversion(StableCodeMappings.MarketCaptureMethodConverter);

        builder.Property(x => x.SourceCode)
            .HasColumnType("TEXT")
            .HasMaxLength(64);

        builder.Property(x => x.SourceLabel)
            .HasColumnType("TEXT")
            .HasMaxLength(120);

        builder.Property(x => x.SourceReference)
            .HasColumnType("TEXT")
            .HasMaxLength(128);

        builder.Property(x => x.SourceObservedAtUtc)
            .HasUtcTimestampTextConversion();

        builder.Property(x => x.RecordedAtUtc)
            .HasUtcTimestampTextConversion();

        builder.HasOne<HouseholdRow>()
            .WithMany()
            .HasForeignKey(x => x.HouseholdId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<AssetRow>()
            .WithMany()
            .HasForeignKey(x => x.AssetId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CurrencyRow>()
            .WithMany()
            .HasForeignKey(x => x.ForeignCurrencyCode)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CurrencyRow>()
            .WithMany()
            .HasForeignKey(x => x.QuoteCurrencyCode)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<MarketObservationRow>()
            .WithMany()
            .HasForeignKey(x => x.PredecessorId)
            .OnDelete(DeleteBehavior.Restrict);

        // One root per household, series and date.
        builder.HasIndex(
                x => new
                {
                    x.HouseholdId,
                    x.SeriesKey,
                    x.EffectiveDate
                })
            .IsUnique()
            .HasFilter("\"PredecessorId\" IS NULL")
            .HasDatabaseName("UX_MarketObservation_Root");

        // One successor per revision, so a slot is one unbranched chain.
        builder.HasIndex(x => x.PredecessorId)
            .IsUnique()
            .HasFilter("\"PredecessorId\" IS NOT NULL")
            .HasDatabaseName("UX_MarketObservation_Predecessor");

        // Serves the series history cursor and the latest-date selection
        // through a valuation date.
        builder.HasIndex(
                x => new
                {
                    x.HouseholdId,
                    x.SeriesKey,
                    x.EffectiveDate,
                    x.RecordedAtUtc,
                    x.Id
                })
            .IsDescending(false, false, true, true, true)
            .HasDatabaseName("IX_MarketObservation_Series_Effective_Recorded_Id");

        builder.HasIndex(x => x.AssetId)
            .HasDatabaseName("IX_MarketObservation_Asset");

        builder.HasIndex(x => x.ForeignCurrencyCode)
            .HasDatabaseName("IX_MarketObservation_ForeignCurrency");

        builder.HasIndex(x => x.QuoteCurrencyCode)
            .HasDatabaseName("IX_MarketObservation_QuoteCurrency");
    }
}

internal sealed class MarketObservationCommandReceiptConfiguration
    : IEntityTypeConfiguration<MarketObservationCommandReceiptRow>
{
    public void Configure(
        EntityTypeBuilder<MarketObservationCommandReceiptRow> builder)
    {
        builder.ToTable("MarketObservationCommandReceipt", table =>
        {
            table.HasCheckConstraint(
                "CK_MarketObservationCommandReceipt_OperationCode",
                "\"OperationCode\" IN ('RECORD_MARKET_OBSERVATION', 'REVISE_MARKET_OBSERVATION')");
            table.HasCheckConstraint(
                "CK_MarketObservationCommandReceipt_IdempotencyKey_Length",
                "length(\"IdempotencyKey\") BETWEEN 1 AND 256");
            table.HasCheckConstraint(
                "CK_MarketObservationCommandReceipt_Fingerprint",
                "length(\"FingerprintAlgorithmCode\") BETWEEN 1 AND 32 AND \"FingerprintVersion\" >= 1 AND length(\"FingerprintValue\") BETWEEN 1 AND 256");
        });

        builder.HasKey(
            x => new
            {
                x.HouseholdId,
                x.OperationCode,
                x.IdempotencyKey
            });

        builder.Property(x => x.HouseholdId)
            .HasUuidTextConversion();

        builder.Property(x => x.OperationCode)
            .HasColumnType("TEXT")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.IdempotencyKey)
            .HasColumnType("TEXT")
            .HasMaxLength(256)
            .IsRequired();

        builder.Property(x => x.FingerprintAlgorithmCode)
            .HasColumnType("TEXT")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.FingerprintVersion)
            .HasColumnType("INTEGER");

        builder.Property(x => x.FingerprintValue)
            .HasColumnType("TEXT")
            .HasMaxLength(256)
            .IsRequired();

        builder.Property(x => x.ResultObservationId)
            .HasUuidTextConversion();

        builder.Property(x => x.CreatedAtUtc)
            .HasUtcTimestampTextConversion();

        builder.HasOne<HouseholdRow>()
            .WithMany()
            .HasForeignKey(x => x.HouseholdId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<MarketObservationRow>()
            .WithMany()
            .HasForeignKey(x => x.ResultObservationId)
            .OnDelete(DeleteBehavior.Restrict);

        // One receipt per successful command, and one command per revision.
        builder.HasIndex(x => x.ResultObservationId)
            .IsUnique()
            .HasDatabaseName("UX_MarketObservationCommandReceipt_ResultObservation");
    }
}
