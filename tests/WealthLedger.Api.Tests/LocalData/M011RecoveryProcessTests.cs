using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using WealthLedger.Api.Contracts;
using WealthLedger.Infrastructure.LocalData;
using Data = WealthLedger.Api.Tests.M011ApiTestData;

namespace WealthLedger.Api.Tests.LocalData;

/// <summary>
/// The operator's M011 upgrade and recovery path on synthetic data, driven
/// through the real operations program and the real host.
/// </summary>
public sealed class M011RecoveryProcessTests : IDisposable
{
    private const string MarketMigration = "20261225065940_011_MarketObservationPersistence";
    private const long Unit = Data.Unit;

    // Every observation is fresh on the first date. On the second, the rate
    // is 8 days old and the gold quote 9, but the fund price exactly 7.
    private static readonly DateOnly FreshDate = new(2026, 9, 19);
    private static readonly DateOnly StaleDate = new(2026, 9, 25);
    private static readonly DateOnly UnobservedDate = new(2026, 9, 15);

    private readonly string _testRoot = Path.Combine(
        Path.GetTempPath(),
        "WealthLedger.Api.Tests",
        nameof(M011RecoveryProcessTests),
        Guid.NewGuid().ToString("N"));
    private readonly string _databasePath;
    private readonly string _backupDirectory;
    private readonly List<string> _operationsOutput = [];

    public M011RecoveryProcessTests()
    {
        _databasePath = Path.Combine(_testRoot, "live", "wealthledger.db");
        _backupDirectory = Path.Combine(_testRoot, "backups");
    }

    [Fact]
    public async Task LocalHosting_M011MigrationBackupAndRestoreReadBackFromFreshProcess()
    {
        var database = await M010DrillDatabase.CreateAsync(_databasePath, _backupDirectory);
        var facts = await M010DrillDatabase.ReadRowsAsync(_databasePath, marketRegion: false);

        // An empty table would make its later comparisons prove nothing.
        Assert.Empty(facts.Where(table => table.Value.Length == 0).Select(table => table.Key));

        await MigrateAsync(facts);

        // The migrated workspace is Ready, because its pre-migration package
        // is a verified backup of the same workspace.
        var sent = new List<SentCommand>();
        SortedDictionary<string, string> ledger;
        SortedDictionary<string, string> market;
        var live = ApiProcess.Start(_databasePath, _backupDirectory);

        await using (live)
        {
            using var client = await ConnectAsync(live);
            ledger = await ReadLedgerAsync(client, database);
            await ObserveAsync(client, database, sent);
            market = await ReadMarketAsync(client, database, sent);

            // Neither the observations nor the valuations changed a reading.
            Assert.Equal(ledger, await ReadLedgerAsync(client, database));
        }

        AssertPrivate(live.CombinedOutput, _testRoot);
        await AssertFactsAsync(facts, _databasePath);
        var marketRows = await M010DrillDatabase.ReadRowsAsync(_databasePath, marketRegion: true);
        Assert.All(marketRows.Values, rows => Assert.Equal(sent.Count, rows.Split('\n').Length));

        var restoredPath = await BackUpAndStageAsync();
        await AssertFactsAsync(facts, restoredPath);

        var fresh = ApiProcess.Start(restoredPath, _backupDirectory);

        await using (fresh)
        {
            using var client = await ConnectAsync(fresh);

            // Every reading is exactly what the live host served.
            Assert.Equal(ledger, await ReadLedgerAsync(client, database));
            var restored = await ReadMarketAsync(client, database, sent);
            Assert.Equal(market, restored);
            AssertHistory(restored, database, sent);
            AssertValuations(restored, ledger, database);
            await AssertRetriesAsync(client, database, sent);
            Assert.Equal(market, await ReadMarketAsync(client, database, sent));
        }

        Assert.Contains("Local startup mode: Ready", fresh.CombinedOutput, StringComparison.Ordinal);
        AssertPrivate(fresh.CombinedOutput, _testRoot);
        AssertPrivate(string.Join('\n', _operationsOutput));

        // The retries wrote nothing, and the restored copy is still guarded.
        await AssertFactsAsync(facts, restoredPath);
        Assert.Equal(
            marketRows,
            await M010DrillDatabase.ReadRowsAsync(restoredPath, marketRegion: true));
        await AssertImmutableAsync(restoredPath, "MarketObservation");
        await AssertImmutableAsync(restoredPath, "TransactionEntry");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        if (Directory.Exists(_testRoot))
        {
            Directory.Delete(_testRoot, recursive: true);
        }
    }

    /// <summary>
    /// Migrates explicitly, then proves that the package taken first is a
    /// usable copy of the database as it was.
    /// </summary>
    private async Task MigrateAsync(SortedDictionary<string, string> facts)
    {
        var migrated = await OperateAsync("DATABASE_MIGRATE", "database", "migrate");
        Assert.Equal(M010DrillDatabase.Migration, OperationsProcess.ReadValue(migrated, "StartingMigration"));
        Assert.Equal(MarketMigration, OperationsProcess.ReadValue(migrated, "EndingMigration"));
        var package = OperationsProcess.ReadValue(migrated, "PreMigrationBackup");
        Assert.Equal(package, Assert.Single(Directory.GetFiles(_backupDirectory)));

        var verified = await OperateAsync("BACKUP_VERIFY", "backup", "verify", "--file", package);
        Assert.Equal(M010DrillDatabase.Migration, OperationsProcess.ReadValue(verified, "LatestMigration"));
        Assert.Equal("MigrationRequired", OperationsProcess.ReadValue(verified, "Compatibility"));

        var priorPath = Path.Combine(_testRoot, "staged-prior", "restored.db");
        await OperateAsync(
            "RESTORE_STAGE", "restore", "stage", "--file", package, "--target", priorPath);
        await AssertFactsAsync(facts, priorPath);
        Assert.Empty(await M010DrillDatabase.ReadRowsAsync(priorPath, marketRegion: true));

        // The migration changed no fact and backfilled no observation.
        await AssertFactsAsync(facts, _databasePath);
        var market = await M010DrillDatabase.ReadRowsAsync(_databasePath, marketRegion: true);
        Assert.Equal(["MarketObservation", "MarketObservationCommandReceipt"], market.Keys);
        Assert.All(market.Values, Assert.Empty);
    }

    private async Task<string> BackUpAndStageAsync()
    {
        var created = await OperateAsync("BACKUP_CREATE", "backup", "create");
        var package = OperationsProcess.ReadValue(created, "BackupFile");
        var verified = await OperateAsync("BACKUP_VERIFY", "backup", "verify", "--file", package);
        Assert.Equal(MarketMigration, OperationsProcess.ReadValue(verified, "LatestMigration"));
        Assert.Equal("Compatible", OperationsProcess.ReadValue(verified, "Compatibility"));

        var target = Path.Combine(_testRoot, "staged-current", "restored.db");
        await OperateAsync(
            "RESTORE_STAGE", "restore", "stage", "--file", package, "--target", target);
        var status = await OperationsProcess.RunAsync(target, _backupDirectory, "STATUS", "status");
        _operationsOutput.Add(status);
        Assert.Equal("true", OperationsProcess.ReadValue(status, "LocalProtectionReady"));
        Assert.Equal(package, OperationsProcess.ReadValue(status, "LatestBackupFile"));

        return target;
    }

    private async Task<string> OperateAsync(string successMarker, params string[] command)
    {
        var output = await OperationsProcess.RunAsync(
            _databasePath,
            _backupDirectory,
            successMarker,
            command);
        _operationsOutput.Add(output);

        return output;
    }

    private static async Task<HttpClient> ConnectAsync(ApiProcess host)
        => new() { BaseAddress = new Uri(await host.WaitForListeningUrlAsync()) };

    /// <summary>
    /// Records all four series, corrects the fund price, and withdraws a gold
    /// quote so that the earlier one counts again.
    /// </summary>
    private static async Task ObserveAsync(
        HttpClient client,
        M010DrillDatabase database,
        List<SentCommand> sent)
    {
        var route = $"{Household(database)}/market-observations";
        var fund = Fund(database);

        var firstFund = await SendAsync(route, Data.Record(fund, 210 * Unit));
        await SendAsync($"{route}/{firstFund}/revisions", Data.Replacement(fund, 212_50000000));
        await SendAsync(
            route,
            Data.Record(Equity(database), 15_25000000) with
            {
                Source = new(
                    "SYN-SOURCE_1",
                    "Synthetic bulletin",
                    "DRILL-BULLETIN",
                    new DateTimeOffset(2026, 9, 18, 18, 30, 0, TimeSpan.FromHours(3)))
            });
        await SendAsync(route, Data.Record(Data.DollarRate, 34_50000000, new DateOnly(2026, 9, 17)));
        await SendAsync(route, Data.Record(Data.Gold, 4_000 * Unit, new DateOnly(2026, 9, 16)));
        var mistake = await SendAsync(route, Data.Record(Data.Gold, 9_999 * Unit));
        await SendAsync($"{route}/{mistake}/revisions", Data.Withdrawal);

        async Task<Guid> SendAsync(string target, object body)
        {
            var key = $"m011-drill-{sent.Count}";
            var id = await Data.CreateAsync(client, target, body, key);
            sent.Add(new SentCommand(target, body, key, id));

            return id;
        }
    }

    private static async Task<SortedDictionary<string, string>> ReadLedgerAsync(
        HttpClient client,
        M010DrillDatabase database)
    {
        var bodies = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var route in new[]
                 {
                     "ledger/search",
                     PositionsRoute,
                     "inventory/lots",
                     "evidence",
                     $"evidence/{database.EvidenceId}",
                     $"evidence/{database.EvidenceId}/observations",
                     "reconciliations",
                     $"reconciliations/{database.ReconciliationRunId}"
                 })
        {
            bodies[route] = await client.GetStringAsync($"{Household(database)}/{route}");
        }

        return bodies;
    }

    private static async Task<SortedDictionary<string, string>> ReadMarketAsync(
        HttpClient client,
        M010DrillDatabase database,
        List<SentCommand> sent)
    {
        var bodies = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var route in sent
                     .Select(command => $"market-observations/{command.ObservationId}")
                     .Concat(
                     [
                         History(Fund(database)),
                         History(Equity(database)),
                         History(Data.DollarRate),
                         History(Data.Gold)
                     ]))
        {
            bodies[route] = await Data.GetTextAsync(client, $"{Household(database)}/{route}");
        }

        foreach (var route in new[] { FreshDate, StaleDate, UnobservedDate }.SelectMany(
                     date => new[] { Valuation(date), Valuation(date, database.SidePortfolioId) }))
        {
            // Only the time of the derivation may differ between two reads.
            var body = JsonNode.Parse(
                await Data.GetTextAsync(client, $"{Household(database)}/{route}"))!.AsObject();
            Assert.True(body.Remove("derivedAtUtc"));
            bodies[route] = body.ToJsonString();
        }

        return bodies;
    }

    private static void AssertHistory(
        SortedDictionary<string, string> market,
        M010DrillDatabase database,
        List<SentCommand> sent)
    {
        Guid Id(int index) => sent[index].ObservationId;

        Assert.Equal(
            new (Guid, string, bool, Guid?, Guid?, string?, long?)[]
            {
                (Id(1), "REPLACEMENT", true, Id(0), null, "Synthetic correction.", 212_50000000),
                (Id(0), "INITIAL", false, null, Id(1), null, 210 * Unit)
            },
            Revisions(Fund(database)));
        Assert.Equal(
            new (Guid, string, bool, Guid?, Guid?, string?, long?)[]
            {
                (Id(6), "WITHDRAWAL", true, Id(5), null, "Synthetic withdrawal.", null),
                (Id(5), "INITIAL", false, null, Id(6), null, 9_999 * Unit),
                (Id(4), "INITIAL", true, null, null, null, 4_000 * Unit)
            },
            Revisions(Data.Gold));
        Assert.Equal(
            new MarketQuoteSourceResponse(
                "SYN-SOURCE_1",
                "Synthetic bulletin",
                "DRILL-BULLETIN",
                new DateTimeOffset(2026, 9, 18, 15, 30, 0, TimeSpan.Zero)),
            Deserialize<MarketObservationResponse>(market[$"market-observations/{Id(2)}"]).Source);

        IEnumerable<(Guid, string, bool, Guid?, Guid?, string?, long?)> Revisions(
            MarketSeriesContract series)
            => Deserialize<NavigationPageResponse<MarketObservationResponse>>(market[History(series)])
                .Items
                .Select(item => (
                    item.ObservationId,
                    item.RevisionKindCode,
                    item.IsCurrent,
                    item.PredecessorId,
                    item.SuccessorId,
                    item.Reason,
                    item.Quote?.PriceRawE8 ?? item.Quote?.BidRawE8));
    }

    private static void AssertValuations(
        SortedDictionary<string, string> market,
        SortedDictionary<string, string> ledger,
        M010DrillDatabase database)
    {
        // 1,000.25 USD at 34.50 is 34,508.625 TRY, a tie that rounds to even.
        // The gold is 30 g of 916 and 20 g of 995 at the bid of 4,000.
        var complete = Read(FreshDate);
        Assert.Equal(("COMPLETE", 122_691_087L, null), Sums(complete));
        Assert.Equal(
            new (string, long?, string)[]
            {
                ("DRILL_EQUITY", 631_350, ""),
                ("DRILL_GOLD", 18_952_000, ""),
                ("DRILL_USD", 3_450_862, ""),
                ("SYNTHETIC_CASH", 96_990_000, ""),
                ("SYNTHETIC_FUND", 2_666_875, "")
            },
            Lines(complete));
        Assert.Equal(("COMPLETE", 4_082_212L, null), Sums(Read(FreshDate, database.SidePortfolioId)));

        // The valued quantities are the ones the M010 inventory reports.
        Assert.Equal(
            Deserialize<PositionInventoryResponse>(ledger[PositionsRoute]).Items
                .GroupBy(item => item.AssetCode, item => item.QuantityRawE8)
                .Select(asset => (asset.Key, asset.Sum()))
                .OrderBy(asset => asset.Key, StringComparer.Ordinal),
            complete.Lines
                .Select(line => (line.AssetCode, line.QuantityRawE8))
                .OrderBy(line => line.AssetCode, StringComparer.Ordinal));

        var partial = Read(StaleDate);
        Assert.Equal(("PARTIAL", null, 99_656_875L), Sums(partial));
        Assert.Equal(
            new (string, long?, string)[]
            {
                ("DRILL_EQUITY", null, "FX_STALE"),
                ("DRILL_GOLD", null, "PRICE_STALE"),
                ("DRILL_USD", null, "FX_STALE"),
                ("SYNTHETIC_CASH", 96_990_000, ""),
                ("SYNTHETIC_FUND", 2_666_875, "")
            },
            Lines(partial));

        var unavailable = Read(UnobservedDate, database.SidePortfolioId);
        Assert.Equal(("UNAVAILABLE", null, null), Sums(unavailable));
        Assert.Equal(
            new (string, long?, string)[]
            {
                ("DRILL_EQUITY", null, "PRICE_MISSING,FX_MISSING"),
                ("DRILL_USD", null, "FX_MISSING")
            },
            Lines(unavailable));

        DatedValuationResponse Read(DateOnly asOf, Guid? portfolioId = null)
            => Deserialize<DatedValuationResponse>(market[Valuation(asOf, portfolioId)]);

        static (string, long?, long?) Sums(DatedValuationResponse valuation)
            => (valuation.CompletenessCode, valuation.TotalMinorUnits, valuation.KnownSubtotalMinorUnits);

        static IEnumerable<(string, long?, string)> Lines(DatedValuationResponse valuation)
            => valuation.Lines
                .Select(line => (line.AssetCode, line.AmountMinorUnits, string.Join(',', line.IssueCodes)))
                .OrderBy(line => line.AssetCode, StringComparer.Ordinal);
    }

    private static async Task AssertRetriesAsync(
        HttpClient client,
        M010DrillDatabase database,
        List<SentCommand> sent)
    {
        foreach (var command in sent)
        {
            Assert.Equal(
                command.ObservationId,
                await Data.CreateAsync(client, command.Route, command.Body, command.Key));
        }

        // The restored receipts and chains also still refuse what they must.
        await Data.AssertRefusedAsync(
            client,
            sent[0].Route,
            HttpStatusCode.Conflict,
            "IDEMPOTENCY_KEY_CONFLICT",
            Data.Record(Fund(database), 211 * Unit),
            sent[0].Key);
        await Data.AssertRefusedAsync(
            client,
            sent[1].Route,
            HttpStatusCode.Conflict,
            "MARKET_OBSERVATION_REVISION_NOT_CURRENT",
            sent[1].Body,
            "m011-drill-stale");
    }

    private static async Task AssertFactsAsync(
        SortedDictionary<string, string> expected,
        string databasePath)
    {
        var actual = await M010DrillDatabase.ReadRowsAsync(databasePath, marketRegion: false);
        Assert.Equal(expected.Keys, actual.Keys);

        // A failure names the tables whose rows differ.
        Assert.Empty(expected.Where(table => table.Value != actual[table.Key]).Select(table => table.Key));
    }

    private static async Task AssertImmutableAsync(string databasePath, string table)
    {
        await using var connection = SqliteLocalDataConnectionFactory.CreateConnection(
            databasePath,
            SqliteOpenMode.ReadWrite);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"UPDATE \"{table}\" SET Id = Id;";
        var refusal = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync());

        // SQLITE_CONSTRAINT_TRIGGER: a guard refused it, not a foreign key.
        Assert.Equal(1811, refusal.SqliteExtendedErrorCode);
    }

    /// <summary>
    /// Household text, sources, reasons, retry keys, quotes and amounts must
    /// never reach a program's output.
    /// </summary>
    private static void AssertPrivate(string output, params string[] paths)
    {
        Assert.False(string.IsNullOrWhiteSpace(output));

        foreach (var marker in paths.Concat(
                 [
                     "Synthetic ",
                     "DRILL_",
                     "DRILL-",
                     "SYN-SOURCE",
                     "SYNTHETIC_",
                     "21250000000",
                     "400000000000",
                     "122691087",
                     "99656875",
                     "3450862",
                     "Data Source=",
                     "SELECT ",
                     "INSERT ",
                     " at WealthLedger"
                 ]))
        {
            Assert.DoesNotContain(marker, output, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string PositionsRoute => $"inventory/positions?asOf={Iso(FreshDate)}";

    private static string Household(M010DrillDatabase database)
        => $"/api/households/{database.HouseholdId}";

    private static MarketSeriesContract Fund(M010DrillDatabase database)
        => new("FUND_NAV", database.FundAssetId);

    private static MarketSeriesContract Equity(M010DrillDatabase database)
        => new("EQUITY_CLOSE", database.EquityAssetId);

    private static string History(MarketSeriesContract series)
        => $"market-observations?seriesKind={series.KindCode}"
           + (series.AssetId is { } assetId ? $"&assetId={assetId}" : "")
           + (series.ForeignCurrencyCode is { } currency ? $"&foreignCurrencyCode={currency}" : "");

    private static string Valuation(DateOnly asOf, Guid? portfolioId = null)
        => $"valuations?asOf={Iso(asOf)}" + (portfolioId is null ? "" : $"&portfolioId={portfolioId}");

    private static string Iso(DateOnly date)
        => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static T Deserialize<T>(string json)
        => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)!;

    private sealed record SentCommand(string Route, object Body, string Key, Guid ObservationId);
}
