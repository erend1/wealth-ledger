using Microsoft.EntityFrameworkCore.Migrations;

namespace WealthLedger.Infrastructure.Persistence.Migrations;

/// <summary>
/// M011 market observation database guards.
/// </summary>
/// <remarks>
/// Observations are market data beside the ledger. These triggers keep every
/// revision insert-only, admit one root per household, series and effective
/// date, and let only the current revision be followed, inside its own slot.
/// They also require the asset type, unit and quote currency of the series.
/// Each insert guard refuses an existing identity itself, because
/// <c>INSERT OR REPLACE</c> removes the old row without firing a delete
/// trigger. The triggers touch no ledger, evidence or reconciliation table.
/// Down removes only these objects and the new tables.
/// </remarks>
public partial class _011_MarketObservationPersistence
{
    private static readonly string[] TriggerNames =
    [
        "TR_MarketObservation_ValidateInsert",
        "TR_MarketObservation_PreventUpdate",
        "TR_MarketObservation_PreventDelete",
        "TR_MarketObservationCommandReceipt_ValidateInsert",
        "TR_MarketObservationCommandReceipt_PreventUpdate",
        "TR_MarketObservationCommandReceipt_PreventDelete"
    ];

    private static void AddMarketObservationGuards(MigrationBuilder migrationBuilder)
    {
        foreach (var sql in GuardSql)
        {
            migrationBuilder.Sql(sql);
        }
    }

    private static void DropMarketObservationGuards(MigrationBuilder migrationBuilder)
    {
        foreach (var name in TriggerNames.Reverse())
        {
            migrationBuilder.Sql($"DROP TRIGGER IF EXISTS \"{name}\";");
        }
    }

    private static readonly string[] GuardSql =
    [
        ObservationInsertSql,
        PreventSql("UPDATE", "MarketObservation", "TR_MarketObservation_PreventUpdate"),
        PreventSql("DELETE", "MarketObservation", "TR_MarketObservation_PreventDelete"),
        ReceiptInsertSql,
        PreventSql("UPDATE", "MarketObservationCommandReceipt", "TR_MarketObservationCommandReceipt_PreventUpdate"),
        PreventSql("DELETE", "MarketObservationCommandReceipt", "TR_MarketObservationCommandReceipt_PreventDelete")
    ];

    private const string ObservationInsertSql =
        """
        CREATE TRIGGER "TR_MarketObservation_ValidateInsert"
        BEFORE INSERT ON "MarketObservation"
        BEGIN
            SELECT CASE WHEN EXISTS (
                SELECT 1
                FROM "MarketObservation" AS existing
                WHERE existing."Id" = NEW."Id"
            ) THEN RAISE(ABORT, 'WL_M011_OBSERVATION_IMMUTABLE') END;

            SELECT CASE WHEN NEW."SeriesKindCode" IN ('FUND_NAV', 'EQUITY_CLOSE') AND NOT EXISTS (
                SELECT 1
                FROM "Asset" AS asset
                WHERE asset."Id" = NEW."AssetId"
                  AND asset."BaseCurrencyCode" IS NOT NULL
                  AND (
                      (NEW."SeriesKindCode" = 'FUND_NAV'
                       AND asset."AssetTypeCode" = 'FUND'
                       AND asset."BaseUnitCode" = 'FUND_UNIT')
                      OR (NEW."SeriesKindCode" = 'EQUITY_CLOSE'
                          AND asset."AssetTypeCode" = 'EQUITY'
                          AND asset."BaseUnitCode" = 'SHARE')
                  )
            ) THEN RAISE(ABORT, 'WL_M011_OBSERVATION_SERIES_INVALID') END;

            SELECT CASE WHEN NEW."SeriesKindCode" = 'FX_RATE' AND EXISTS (
                SELECT 1
                FROM "Household" AS household
                WHERE household."Id" = NEW."HouseholdId"
                  AND household."BaseCurrencyCode" = NEW."ForeignCurrencyCode"
            ) THEN RAISE(ABORT, 'WL_M011_OBSERVATION_SERIES_INVALID') END;

            SELECT CASE WHEN NEW."RevisionKindCode" <> 'WITHDRAWAL'
                AND NEW."QuoteCurrencyCode" IS NOT (
                    CASE
                        WHEN NEW."SeriesKindCode" IN ('FUND_NAV', 'EQUITY_CLOSE') THEN (
                            SELECT asset."BaseCurrencyCode"
                            FROM "Asset" AS asset
                            WHERE asset."Id" = NEW."AssetId"
                        )
                        ELSE (
                            SELECT household."BaseCurrencyCode"
                            FROM "Household" AS household
                            WHERE household."Id" = NEW."HouseholdId"
                        )
                    END
                )
            THEN RAISE(ABORT, 'WL_M011_OBSERVATION_QUOTE_INVALID') END;

            SELECT CASE WHEN NEW."PredecessorId" IS NULL AND EXISTS (
                SELECT 1
                FROM "MarketObservation" AS root
                WHERE root."HouseholdId" = NEW."HouseholdId"
                  AND root."SeriesKey" = NEW."SeriesKey"
                  AND root."EffectiveDate" = NEW."EffectiveDate"
                  AND root."PredecessorId" IS NULL
            ) THEN RAISE(ABORT, 'WL_M011_OBSERVATION_SLOT_OCCUPIED') END;

            SELECT CASE WHEN NEW."PredecessorId" IS NOT NULL AND NOT EXISTS (
                SELECT 1
                FROM "MarketObservation" AS predecessor
                WHERE predecessor."Id" = NEW."PredecessorId"
                  AND predecessor."HouseholdId" = NEW."HouseholdId"
                  AND predecessor."SeriesKey" = NEW."SeriesKey"
                  AND predecessor."EffectiveDate" = NEW."EffectiveDate"
                  AND NOT (
                      predecessor."RevisionKindCode" = 'WITHDRAWAL'
                      AND NEW."RevisionKindCode" = 'WITHDRAWAL'
                  )
            ) THEN RAISE(ABORT, 'WL_M011_OBSERVATION_REVISION_INVALID') END;

            SELECT CASE WHEN EXISTS (
                SELECT 1
                FROM "MarketObservation" AS successor
                WHERE successor."PredecessorId" = NEW."PredecessorId"
            ) THEN RAISE(ABORT, 'WL_M011_OBSERVATION_NOT_CURRENT') END;
        END;
        """;

    private const string ReceiptInsertSql =
        """
        CREATE TRIGGER "TR_MarketObservationCommandReceipt_ValidateInsert"
        BEFORE INSERT ON "MarketObservationCommandReceipt"
        BEGIN
            SELECT CASE WHEN EXISTS (
                SELECT 1
                FROM "MarketObservationCommandReceipt" AS existing
                WHERE existing."ResultObservationId" = NEW."ResultObservationId"
                   OR (existing."HouseholdId" = NEW."HouseholdId"
                       AND existing."OperationCode" = NEW."OperationCode"
                       AND existing."IdempotencyKey" = NEW."IdempotencyKey")
            ) THEN RAISE(ABORT, 'WL_M011_OBSERVATION_IMMUTABLE') END;

            SELECT CASE WHEN NOT EXISTS (
                SELECT 1
                FROM "MarketObservation" AS observation
                WHERE observation."Id" = NEW."ResultObservationId"
                  AND observation."HouseholdId" = NEW."HouseholdId"
                  AND observation."RecordedAtUtc" = NEW."CreatedAtUtc"
                  AND NEW."OperationCode" = CASE observation."RevisionKindCode"
                      WHEN 'INITIAL' THEN 'RECORD_MARKET_OBSERVATION'
                      ELSE 'REVISE_MARKET_OBSERVATION'
                  END
            ) THEN RAISE(ABORT, 'WL_M011_OBSERVATION_RECEIPT_INVALID') END;
        END;
        """;

    private static string PreventSql(
        string operation,
        string table,
        string trigger)
        => $"""
            CREATE TRIGGER "{trigger}"
            BEFORE {operation} ON "{table}"
            BEGIN
                SELECT RAISE(ABORT, 'WL_M011_OBSERVATION_IMMUTABLE');
            END;
            """;
}
