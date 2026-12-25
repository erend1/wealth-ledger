using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WealthLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class _011_MarketObservationPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MarketObservation",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    HouseholdId = table.Column<string>(type: "TEXT", nullable: false),
                    SeriesKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SeriesKindCode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    AssetId = table.Column<string>(type: "TEXT", nullable: true),
                    ForeignCurrencyCode = table.Column<string>(type: "TEXT", maxLength: 3, nullable: true),
                    EffectiveDate = table.Column<string>(type: "TEXT", nullable: false),
                    RevisionKindCode = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    PredecessorId = table.Column<string>(type: "TEXT", nullable: true),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    QuoteUnitCode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    QuoteCurrencyCode = table.Column<string>(type: "TEXT", maxLength: 3, nullable: true),
                    PriceE8 = table.Column<long>(type: "INTEGER", nullable: true),
                    BidE8 = table.Column<long>(type: "INTEGER", nullable: true),
                    AskE8 = table.Column<long>(type: "INTEGER", nullable: true),
                    CaptureMethodCode = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    SourceCode = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    SourceLabel = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    SourceReference = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    SourceObservedAtUtc = table.Column<string>(type: "TEXT", nullable: true),
                    RecordedAtUtc = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MarketObservation", x => x.Id);
                    table.CheckConstraint("CK_MarketObservation_EffectiveDate", "\"EffectiveDate\" IS date(\"EffectiveDate\")");
                    table.CheckConstraint("CK_MarketObservation_Instants", "\"RecordedAtUtc\" GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9].[0-9][0-9][0-9][0-9][0-9][0-9][0-9]Z' AND (\"SourceObservedAtUtc\" IS NULL OR (\"SourceObservedAtUtc\" GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9].[0-9][0-9][0-9][0-9][0-9][0-9][0-9]Z' AND \"SourceObservedAtUtc\" <= \"RecordedAtUtc\"))");
                    table.CheckConstraint("CK_MarketObservation_Quote", "(\"RevisionKindCode\" = 'WITHDRAWAL' AND \"QuoteUnitCode\" IS NULL AND \"QuoteCurrencyCode\" IS NULL AND \"PriceE8\" IS NULL AND \"BidE8\" IS NULL AND \"AskE8\" IS NULL) OR (\"RevisionKindCode\" <> 'WITHDRAWAL' AND \"QuoteCurrencyCode\" IS NOT NULL AND ((\"SeriesKindCode\" = 'PHYSICAL_GOLD_BID_ASK' AND \"QuoteUnitCode\" IS 'FINE_GRAM' AND \"PriceE8\" IS NULL AND typeof(\"BidE8\") = 'integer' AND typeof(\"AskE8\") = 'integer' AND \"BidE8\" > 0 AND \"BidE8\" <= \"AskE8\") OR (\"SeriesKindCode\" <> 'PHYSICAL_GOLD_BID_ASK' AND \"QuoteUnitCode\" IS (CASE \"SeriesKindCode\" WHEN 'FUND_NAV' THEN 'FUND_UNIT' WHEN 'EQUITY_CLOSE' THEN 'SHARE' ELSE 'FOREIGN_CURRENCY_UNIT' END) AND typeof(\"PriceE8\") = 'integer' AND \"PriceE8\" > 0 AND \"BidE8\" IS NULL AND \"AskE8\" IS NULL)))");
                    table.CheckConstraint("CK_MarketObservation_Revision", "(\"RevisionKindCode\" = 'INITIAL' AND \"PredecessorId\" IS NULL AND \"Reason\" IS NULL) OR (\"RevisionKindCode\" IN ('REPLACEMENT', 'WITHDRAWAL') AND \"PredecessorId\" IS NOT NULL AND \"PredecessorId\" <> \"Id\" AND \"Reason\" IS NOT NULL AND length(\"Reason\") BETWEEN 1 AND 256)");
                    table.CheckConstraint("CK_MarketObservation_Series", "(\"SeriesKindCode\" IN ('FUND_NAV', 'EQUITY_CLOSE') AND \"AssetId\" IS NOT NULL AND \"ForeignCurrencyCode\" IS NULL AND \"SeriesKey\" = \"SeriesKindCode\" || ':' || \"AssetId\") OR (\"SeriesKindCode\" = 'FX_RATE' AND \"AssetId\" IS NULL AND \"ForeignCurrencyCode\" IS NOT NULL AND \"SeriesKey\" = 'FX_RATE:' || \"ForeignCurrencyCode\") OR (\"SeriesKindCode\" = 'PHYSICAL_GOLD_BID_ASK' AND \"AssetId\" IS NULL AND \"ForeignCurrencyCode\" IS NULL AND \"SeriesKey\" = 'PHYSICAL_GOLD_BID_ASK')");
                    table.CheckConstraint("CK_MarketObservation_Source", "(\"RevisionKindCode\" = 'WITHDRAWAL' AND \"CaptureMethodCode\" IS NULL AND \"SourceCode\" IS NULL AND \"SourceLabel\" IS NULL AND \"SourceReference\" IS NULL AND \"SourceObservedAtUtc\" IS NULL) OR (\"RevisionKindCode\" <> 'WITHDRAWAL' AND \"CaptureMethodCode\" IS 'MANUAL' AND \"SourceCode\" IS NOT NULL AND length(\"SourceCode\") BETWEEN 1 AND 64 AND \"SourceCode\" NOT GLOB '*[^A-Z0-9_-]*' AND \"SourceLabel\" IS NOT NULL AND length(\"SourceLabel\") BETWEEN 1 AND 120 AND (\"SourceReference\" IS NULL OR length(\"SourceReference\") BETWEEN 1 AND 128))");
                    table.ForeignKey(
                        name: "FK_MarketObservation_Asset_AssetId",
                        column: x => x.AssetId,
                        principalTable: "Asset",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MarketObservation_Currency_ForeignCurrencyCode",
                        column: x => x.ForeignCurrencyCode,
                        principalTable: "Currency",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MarketObservation_Currency_QuoteCurrencyCode",
                        column: x => x.QuoteCurrencyCode,
                        principalTable: "Currency",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MarketObservation_Household_HouseholdId",
                        column: x => x.HouseholdId,
                        principalTable: "Household",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MarketObservation_MarketObservation_PredecessorId",
                        column: x => x.PredecessorId,
                        principalTable: "MarketObservation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MarketObservationCommandReceipt",
                columns: table => new
                {
                    HouseholdId = table.Column<string>(type: "TEXT", nullable: false),
                    OperationCode = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    FingerprintAlgorithmCode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    FingerprintVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    FingerprintValue = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ResultObservationId = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MarketObservationCommandReceipt", x => new { x.HouseholdId, x.OperationCode, x.IdempotencyKey });
                    table.CheckConstraint("CK_MarketObservationCommandReceipt_Fingerprint", "length(\"FingerprintAlgorithmCode\") BETWEEN 1 AND 32 AND \"FingerprintVersion\" >= 1 AND length(\"FingerprintValue\") BETWEEN 1 AND 256");
                    table.CheckConstraint("CK_MarketObservationCommandReceipt_IdempotencyKey_Length", "length(\"IdempotencyKey\") BETWEEN 1 AND 256");
                    table.CheckConstraint("CK_MarketObservationCommandReceipt_OperationCode", "\"OperationCode\" IN ('RECORD_MARKET_OBSERVATION', 'REVISE_MARKET_OBSERVATION')");
                    table.ForeignKey(
                        name: "FK_MarketObservationCommandReceipt_Household_HouseholdId",
                        column: x => x.HouseholdId,
                        principalTable: "Household",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MarketObservationCommandReceipt_MarketObservation_ResultObservationId",
                        column: x => x.ResultObservationId,
                        principalTable: "MarketObservation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MarketObservation_Asset",
                table: "MarketObservation",
                column: "AssetId");

            migrationBuilder.CreateIndex(
                name: "IX_MarketObservation_ForeignCurrency",
                table: "MarketObservation",
                column: "ForeignCurrencyCode");

            migrationBuilder.CreateIndex(
                name: "IX_MarketObservation_QuoteCurrency",
                table: "MarketObservation",
                column: "QuoteCurrencyCode");

            migrationBuilder.CreateIndex(
                name: "IX_MarketObservation_Series_Effective_Recorded_Id",
                table: "MarketObservation",
                columns: new[] { "HouseholdId", "SeriesKey", "EffectiveDate", "RecordedAtUtc", "Id" },
                descending: new[] { false, false, true, true, true });

            migrationBuilder.CreateIndex(
                name: "UX_MarketObservation_Predecessor",
                table: "MarketObservation",
                column: "PredecessorId",
                unique: true,
                filter: "\"PredecessorId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_MarketObservation_Root",
                table: "MarketObservation",
                columns: new[] { "HouseholdId", "SeriesKey", "EffectiveDate" },
                unique: true,
                filter: "\"PredecessorId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_MarketObservationCommandReceipt_ResultObservation",
                table: "MarketObservationCommandReceipt",
                column: "ResultObservationId",
                unique: true);

            AddMarketObservationGuards(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            DropMarketObservationGuards(migrationBuilder);

            migrationBuilder.DropTable(
                name: "MarketObservationCommandReceipt");

            migrationBuilder.DropTable(
                name: "MarketObservation");
        }
    }
}
