using Microsoft.Data.Sqlite;
using static WealthLedger.Infrastructure.Tests.Persistence.MarketObservationTestData;

namespace WealthLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Proves the migration 011 guards without the Application layer.
/// </summary>
public sealed class MarketObservationDirectSqlGuardTests
{
    private const string RecordedAtUtc = "2026-11-02T09:00:00.0000000Z";

    private static readonly string FundId = CoreLedgerTestData.FundAssetId.ToString("D");

    [Fact]
    public async Task DirectSql_ValidShapesAreAccepted()
    {
        await using var database = await CreateAsync();

        await InsertAsync(database, FundRow());
        await InsertAsync(database, FxRow());
        await InsertAsync(database, GoldRow());
        await InsertAsync(
            database,
            FundRow(
                ("SeriesKindCode", "EQUITY_CLOSE"),
                ("AssetId", EquityAssetId.ToString("D")),
                ("SeriesKey", $"EQUITY_CLOSE:{EquityAssetId:D}"),
                ("QuoteUnitCode", "SHARE"),
                ("QuoteCurrencyCode", "USD")));

        Assert.Equal(4L, await CountAsync(database, "MarketObservation"));
    }

    [Fact]
    public async Task DirectSql_SeriesUnitAndCurrencyMustMatchTheConvention()
    {
        await using var database = await CreateAsync();
        var goldAsset = CoreLedgerTestData.GoldAssetId.ToString("D");

        const string series = "WL_M011_OBSERVATION_SERIES_INVALID";
        await RefuseAsync(database, series, FundRow(("AssetId", goldAsset), ("SeriesKey", $"FUND_NAV:{goldAsset}")));
        await RefuseAsync(database, series, FundRow(("SeriesKindCode", "EQUITY_CLOSE"), ("SeriesKey", $"EQUITY_CLOSE:{FundId}")));
        await RefuseAsync(database, series, FundRow(("AssetId", null)));
        await RefuseAsync(database, series, FxRow(("ForeignCurrencyCode", "TRY"), ("SeriesKey", "FX_RATE:TRY")));

        const string quote = "WL_M011_OBSERVATION_QUOTE_INVALID";
        await RefuseAsync(database, quote, FundRow(("QuoteCurrencyCode", "USD")));
        await RefuseAsync(database, quote, FundRow(("QuoteCurrencyCode", null)));
        await RefuseAsync(database, quote, FxRow(("QuoteCurrencyCode", "USD")));
        await RefuseAsync(database, quote, GoldRow(("QuoteCurrencyCode", "USD")));

        const string shape = "CK_MarketObservation_Series";
        await RefuseAsync(database, shape, FundRow(("SeriesKey", "FUND_NAV:other")));
        await RefuseAsync(database, shape, FundRow(("ForeignCurrencyCode", "USD")));
        await RefuseAsync(database, shape, FxRow(("AssetId", FundId)));
        await RefuseAsync(database, shape, FxRow(("ForeignCurrencyCode", null)));
        await RefuseAsync(database, shape, GoldRow(("AssetId", goldAsset)));
        await RefuseAsync(database, shape, FxRow(("SeriesKindCode", "SILVER"), ("SeriesKey", "SILVER")));

        await RefuseAsync(
            database,
            "FOREIGN KEY constraint failed",
            FxRow(("ForeignCurrencyCode", "ZZZ"), ("SeriesKey", "FX_RATE:ZZZ")));
    }

    [Fact]
    public async Task DirectSql_QuoteShapeIsEnforced()
    {
        await using var database = await CreateAsync();

        foreach (var row in new[]
                 {
                     FundRow(("PriceE8", 0L)),
                     FundRow(("PriceE8", -1L)),
                     FundRow(("PriceE8", null)),
                     FundRow(("PriceE8", 1.5d)),
                     FundRow(("PriceE8", "one")),
                     FundRow(("BidE8", 1L)),
                     FundRow(("QuoteUnitCode", "SHARE")),
                     FundRow(("QuoteUnitCode", null)),
                     FxRow(("QuoteUnitCode", "FUND_UNIT")),
                     GoldRow(("PriceE8", 1L)),
                     GoldRow(("BidE8", 0L)),
                     GoldRow(("BidE8", 3L)),
                     GoldRow(("BidE8", null)),
                     GoldRow(("AskE8", null)),
                     GoldRow(("AskE8", 2.5d)),
                     GoldRow(("QuoteUnitCode", "GROSS_GRAM"))
                 })
        {
            await RefuseAsync(database, "CK_MarketObservation_Quote", row);
        }
    }

    [Fact]
    public async Task DirectSql_SourceDateAndInstantTextIsEnforced()
    {
        await using var database = await CreateAsync();

        foreach (var row in new[]
                 {
                     FundRow(("SourceCode", null)),
                     FundRow(("SourceCode", "")),
                     FundRow(("SourceCode", "lower")),
                     FundRow(("SourceCode", "A B")),
                     FundRow(("SourceCode", new string('A', 65))),
                     FundRow(("SourceLabel", null)),
                     FundRow(("SourceLabel", "")),
                     FundRow(("SourceLabel", new string('a', 121))),
                     FundRow(("SourceReference", "")),
                     FundRow(("SourceReference", new string('a', 129))),
                     FundRow(("CaptureMethodCode", null)),
                     FundRow(("CaptureMethodCode", "PROVIDER"))
                 })
        {
            await RefuseAsync(database, "CK_MarketObservation_Source", row);
        }

        foreach (var date in new[] { "2026-02-30", "2026-1-01", "30.10.2026", "2026-10-30T00:00:00", "" })
        {
            await RefuseAsync(database, "CK_MarketObservation_EffectiveDate", FundRow(("EffectiveDate", date)));
        }

        // SQLite refuses a clock-relative date before it compares the text.
        await RefuseAsync(database, "non-deterministic use of date()", FundRow(("EffectiveDate", "now")));

        foreach (var row in new[]
                 {
                     FundRow(("RecordedAtUtc", "2026-11-02T09:00:00Z")),
                     FundRow(("RecordedAtUtc", "2026-11-02T09:00:00.0000000+03:00")),
                     FundRow(("SourceObservedAtUtc", "2026-11-02")),
                     FundRow(("SourceObservedAtUtc", "2026-11-02T09:00:00.0000001Z"))
                 })
        {
            await RefuseAsync(database, "CK_MarketObservation_Instants", row);
        }
    }

    [Fact]
    public async Task DirectSql_ChainsStayInsideOneSlotAndNeverBranch()
    {
        await using var database = await CreateAsync();
        var root = FundRow();
        await InsertAsync(database, root);

        await RefuseAsync(database, "WL_M011_OBSERVATION_SLOT_OCCUPIED", FundRow());

        const string invalid = "WL_M011_OBSERVATION_REVISION_INVALID";
        var otherFund = CoreLedgerTestData.OtherFundAssetId.ToString("D");
        await RefuseAsync(database, invalid, Next(root, ("EffectiveDate", "2026-10-29")));
        await RefuseAsync(database, invalid, Next(root, ("HouseholdId", CoreLedgerTestData.OtherHouseholdId.ToString("D"))));
        await RefuseAsync(database, invalid, Next(root, ("AssetId", otherFund), ("SeriesKey", $"FUND_NAV:{otherFund}")));
        await RefuseAsync(database, invalid, Next(root, ("PredecessorId", Guid.NewGuid().ToString("D"))));
        var self = Guid.NewGuid().ToString("D");
        await RefuseAsync(database, invalid, Next(root, ("Id", self), ("PredecessorId", self)));

        const string shape = "CK_MarketObservation_Revision";
        await RefuseAsync(database, shape, Next(root, ("Reason", null)));
        await RefuseAsync(database, shape, Next(root, ("Reason", "")));
        await RefuseAsync(database, shape, Next(root, ("Reason", new string('a', 257))));
        await RefuseAsync(database, shape, Next(root, ("RevisionKindCode", "INITIAL")));
        await RefuseAsync(database, shape, FundRow(("EffectiveDate", "2026-10-28"), ("Reason", "Synthetic.")));
        await RefuseAsync(
            database,
            shape,
            FundRow(("EffectiveDate", "2026-10-28"), ("RevisionKindCode", "REPLACEMENT"), ("Reason", "Synthetic.")));

        await RefuseAsync(
            database, "CK_MarketObservation_Quote", Withdrawal(root, ("PriceE8", 1L)));
        await RefuseAsync(
            database, "CK_MarketObservation_Source", Withdrawal(root, ("SourceCode", "SYN")));

        var withdrawal = Withdrawal(root);
        await InsertAsync(database, withdrawal);
        await RefuseAsync(database, "WL_M011_OBSERVATION_NOT_CURRENT", Next(root));
        await RefuseAsync(database, invalid, Withdrawal(withdrawal));
        await RefuseAsync(database, "WL_M011_OBSERVATION_SLOT_OCCUPIED", FundRow());
        await InsertAsync(database, Next(withdrawal));

        Assert.Equal(3L, await CountAsync(database, "MarketObservation"));
    }

    [Fact]
    public async Task DirectSql_RowsAreInsertOnlyAndCannotBeReplaced()
    {
        await using var database = await CreateAsync();
        var root = FundRow();
        var next = Next(root);
        await InsertAsync(database, root);
        await InsertAsync(database, next);
        await InsertReceiptAsync(database, root["Id"]!);

        const string immutable = "WL_M011_OBSERVATION_IMMUTABLE";

        foreach (var sql in new[]
                 {
                     "UPDATE MarketObservation SET PriceE8 = 5;",
                     "UPDATE MarketObservation SET Reason = Reason;",
                     "DELETE FROM MarketObservation;",
                     "UPDATE MarketObservationCommandReceipt SET IdempotencyKey = 'changed';",
                     "DELETE FROM MarketObservationCommandReceipt;"
                 })
        {
            await AssertRefusedAsync(immutable, () => database.ExecuteNonQueryAsync(sql));
        }

        // REPLACE would drop the old row without firing a delete trigger.
        var before = await ReadAllAsync(database);
        await AssertRefusedAsync(
            immutable,
            () => InsertAsync(database, With(root, ("PriceE8", 9L)), "INSERT OR REPLACE"));
        await AssertRefusedAsync(
            "WL_M011_OBSERVATION_SLOT_OCCUPIED",
            () => InsertAsync(database, FundRow(("PriceE8", 9L)), "INSERT OR REPLACE"));
        await AssertRefusedAsync(
            "WL_M011_OBSERVATION_NOT_CURRENT",
            () => InsertAsync(database, Next(root, ("PriceE8", 9L)), "INSERT OR REPLACE"));
        await AssertRefusedAsync(
            immutable,
            () => InsertReceiptAsync(database, next["Id"]!, verb: "INSERT OR REPLACE"));
        await AssertRefusedAsync(
            immutable,
            () => InsertReceiptAsync(database, root["Id"]!, key: "second", verb: "INSERT OR REPLACE"));
        Assert.Equal(before, await ReadAllAsync(database));
    }

    [Fact]
    public async Task DirectSql_ReceiptDescribesItsOwnRevision()
    {
        await using var database = await CreateAsync();
        var root = FundRow();
        var next = Next(root);
        await InsertAsync(database, root);
        await InsertAsync(database, next);

        const string invalid = "WL_M011_OBSERVATION_RECEIPT_INVALID";
        await AssertRefusedAsync(invalid, () => InsertReceiptAsync(database, Guid.NewGuid().ToString("D")));
        await AssertRefusedAsync(
            invalid,
            () => InsertReceiptAsync(database, root["Id"]!, household: CoreLedgerTestData.OtherHouseholdId));
        await AssertRefusedAsync(
            invalid,
            () => InsertReceiptAsync(database, root["Id"]!, createdAt: "2026-11-02T09:00:00.0000001Z"));
        await AssertRefusedAsync(
            invalid,
            () => InsertReceiptAsync(database, root["Id"]!, operation: "REVISE_MARKET_OBSERVATION"));
        await AssertRefusedAsync(invalid, () => InsertReceiptAsync(database, next["Id"]!));
        await AssertRefusedAsync(
            "CK_MarketObservationCommandReceipt_IdempotencyKey_Length",
            () => InsertReceiptAsync(database, root["Id"]!, key: string.Empty));

        await InsertReceiptAsync(database, root["Id"]!);
        await InsertReceiptAsync(database, next["Id"]!, operation: "REVISE_MARKET_OBSERVATION");
    }

    [Fact]
    public async Task DirectSql_ReferencedMastersCannotBeDeleted()
    {
        await using var database = await CreateAsync();
        await InsertAsync(database, FundRow());

        await AssertRefusedAsync(
            "FOREIGN KEY constraint failed",
            () => database.ExecuteNonQueryAsync(
                "DELETE FROM Asset WHERE Id = $id;",
                new SqliteParameter("$id", FundId)));
    }

    /// <summary>
    /// A row that the database admits but the Domain does not.
    /// </summary>
    internal static Task InsertBlankLabelAsync(SqliteTestDatabase database, Guid id)
        => InsertAsync(database, FundRow(("Id", id.ToString("D")), ("SourceLabel", " ")));

    private static async Task<SqliteTestDatabase> CreateAsync()
    {
        var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database.CreateContext);
        return database;
    }

    private static Dictionary<string, object?> FundRow(
        params (string Column, object? Value)[] changes)
        => With(
            new Dictionary<string, object?>
            {
                ["Id"] = Guid.NewGuid().ToString("D"),
                ["HouseholdId"] = CoreLedgerTestData.HouseholdId.ToString("D"),
                ["SeriesKey"] = $"FUND_NAV:{FundId}",
                ["SeriesKindCode"] = "FUND_NAV",
                ["AssetId"] = FundId,
                ["ForeignCurrencyCode"] = null,
                ["EffectiveDate"] = "2026-10-30",
                ["RevisionKindCode"] = "INITIAL",
                ["PredecessorId"] = null,
                ["Reason"] = null,
                ["QuoteUnitCode"] = "FUND_UNIT",
                ["QuoteCurrencyCode"] = "TRY",
                ["PriceE8"] = 100L,
                ["BidE8"] = null,
                ["AskE8"] = null,
                ["CaptureMethodCode"] = "MANUAL",
                ["SourceCode"] = "SYN",
                ["SourceLabel"] = "Synthetic",
                ["SourceReference"] = null,
                ["SourceObservedAtUtc"] = null,
                ["RecordedAtUtc"] = RecordedAtUtc
            },
            changes);

    private static Dictionary<string, object?> FxRow(
        params (string Column, object? Value)[] changes)
        => With(
            FundRow(
                ("SeriesKey", "FX_RATE:USD"),
                ("SeriesKindCode", "FX_RATE"),
                ("AssetId", null),
                ("ForeignCurrencyCode", "USD"),
                ("QuoteUnitCode", "FOREIGN_CURRENCY_UNIT")),
            changes);

    private static Dictionary<string, object?> GoldRow(
        params (string Column, object? Value)[] changes)
        => With(
            FundRow(
                ("SeriesKey", "PHYSICAL_GOLD_BID_ASK"),
                ("SeriesKindCode", "PHYSICAL_GOLD_BID_ASK"),
                ("AssetId", null),
                ("QuoteUnitCode", "FINE_GRAM"),
                ("PriceE8", null),
                ("BidE8", 1L),
                ("AskE8", 2L)),
            changes);

    private static Dictionary<string, object?> Next(
        Dictionary<string, object?> predecessor,
        params (string Column, object? Value)[] changes)
        => With(
            FundRow(
                ("RevisionKindCode", "REPLACEMENT"),
                ("PredecessorId", predecessor["Id"]),
                ("Reason", "Synthetic.")),
            changes);

    private static Dictionary<string, object?> Withdrawal(
        Dictionary<string, object?> predecessor,
        params (string Column, object? Value)[] changes)
        => With(
            Next(
                predecessor,
                ("RevisionKindCode", "WITHDRAWAL"),
                ("QuoteUnitCode", null),
                ("QuoteCurrencyCode", null),
                ("PriceE8", null),
                ("CaptureMethodCode", null),
                ("SourceCode", null),
                ("SourceLabel", null)),
            changes);

    private static Dictionary<string, object?> With(
        Dictionary<string, object?> row,
        params (string Column, object? Value)[] changes)
    {
        var copy = new Dictionary<string, object?>(row);

        foreach (var (column, value) in changes)
        {
            copy[column] = value;
        }

        return copy;
    }

    private static Task InsertAsync(
        SqliteTestDatabase database,
        Dictionary<string, object?> row,
        string verb = "INSERT")
        => database.ExecuteNonQueryAsync(
            $"{verb} INTO MarketObservation ({string.Join(", ", row.Keys)}) "
            + $"VALUES ({string.Join(", ", row.Keys.Select(key => "$" + key))});",
            row.Select(pair => new SqliteParameter("$" + pair.Key, pair.Value ?? DBNull.Value)).ToArray());

    private static async Task InsertReceiptAsync(
        SqliteTestDatabase database,
        object observationId,
        Guid? household = null,
        string operation = "RECORD_MARKET_OBSERVATION",
        string key = "synthetic",
        string createdAt = RecordedAtUtc,
        string verb = "INSERT")
        => await database.ExecuteNonQueryAsync(
            $"""
            {verb} INTO MarketObservationCommandReceipt (
                HouseholdId, OperationCode, IdempotencyKey, FingerprintAlgorithmCode,
                FingerprintVersion, FingerprintValue, ResultObservationId, CreatedAtUtc)
            VALUES ($household, $operation, $key, 'SHA256', 1, $fingerprint, $id, $createdAt);
            """,
            new SqliteParameter("$household", (household ?? CoreLedgerTestData.HouseholdId).ToString("D")),
            new SqliteParameter("$operation", operation),
            new SqliteParameter("$key", key),
            new SqliteParameter("$fingerprint", new string('a', 64)),
            new SqliteParameter("$id", observationId),
            new SqliteParameter("$createdAt", createdAt));

    private static async Task<string> ReadAllAsync(SqliteTestDatabase database)
        => Convert.ToString(await database.ExecuteScalarAsync(
            """
            SELECT (SELECT group_concat(Id || ':' || PriceE8) FROM (SELECT * FROM MarketObservation ORDER BY Id))
                || '/' || (SELECT group_concat(IdempotencyKey || ':' || ResultObservationId)
                           FROM MarketObservationCommandReceipt);
            """))!;

    private static Task RefuseAsync(
        SqliteTestDatabase database,
        string expectedFragment,
        Dictionary<string, object?> row)
        => AssertRefusedAsync(expectedFragment, () => InsertAsync(database, row));

    private static async Task AssertRefusedAsync(string expectedFragment, Func<Task> action)
    {
        var exception = await Assert.ThrowsAsync<SqliteException>(action);
        Assert.Contains(expectedFragment, exception.Message, StringComparison.Ordinal);
    }
}
