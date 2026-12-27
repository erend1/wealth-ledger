using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.Evidence;
using WealthLedger.Application.LocalData;
using WealthLedger.Application.OpeningBalances;
using WealthLedger.Application.PhysicalGold;
using WealthLedger.Application.Reconciliation;
using WealthLedger.Application.Setup;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.Evidence;
using WealthLedger.Domain.Ledger;
using WealthLedger.Domain.Lots;
using WealthLedger.Domain.Portfolios;
using WealthLedger.Domain.Reconciliation;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.Infrastructure;
using WealthLedger.Infrastructure.LocalData;
using WealthLedger.Infrastructure.Persistence;
using WealthLedger.Infrastructure.Persistence.Rows;

namespace WealthLedger.Api.Tests.LocalData;

/// <summary>
/// A database that never went past migration 010, with synthetic holdings of
/// every kind M011 can value and one reconciled statement.
/// </summary>
/// <remarks>
/// The core portfolio holds 969,900.00 TRY, 125.5 fund units, and 30 g of 916
/// and 20 g of 995 gold; a gold sale was posted and reversed. The side
/// portfolio holds 1,000.25 USD and 12 shares priced in USD, of unknown cost.
/// </remarks>
internal sealed record M010DrillDatabase(
    Guid HouseholdId,
    Guid SidePortfolioId,
    Guid FundAssetId,
    Guid EquityAssetId,
    Guid EvidenceId,
    Guid ReconciliationRunId)
{
    internal const string Migration = "20261028082512_010_ReconciliationPersistence";

    internal static readonly DateOnly StatementDate = new(2026, 9, 10);

    /// <summary>Every fact table that must survive, each with at least one row.</summary>
    internal static readonly string[] PopulatedTables =
    [
        "AssetLot",
        "CashFlowDetail",
        "CommandReceipt",
        "EvidenceAttachment",
        "EvidenceObservation",
        "EvidenceRecord",
        "EvidenceTransactionLink",
        "LedgerTransaction",
        "LotEntryAllocation",
        "PhysicalGoldLotDetail",
        "ReconciliationItem",
        "ReconciliationItemResolution",
        "ReconciliationRun",
        "TransactionEntry"
    ];

    internal static async Task<M010DrillDatabase> CreateAsync(
        string databasePath,
        string backupDirectory)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

        await using (var context = SqliteLocalDataConnectionFactory.CreateContext(
                         databasePath,
                         SqliteOpenMode.ReadWriteCreate))
        {
            await context.Database.MigrateAsync(Migration);
        }

        await using var provider = CreateServices(databasePath, backupDirectory);
        await using var scope = provider.CreateAsyncScope();

        return await SeedAsync(scope.ServiceProvider);
    }

    /// <summary>
    /// Every row of every table, by table name. The migration history is left
    /// out because a migration changes it by design.
    /// </summary>
    internal static async Task<SortedDictionary<string, string>> ReadRowsAsync(
        string databasePath,
        bool marketRegion)
    {
        await using var connection = SqliteLocalDataConnectionFactory.CreateConnection(
            databasePath,
            SqliteOpenMode.ReadOnly);
        await connection.OpenAsync();
        var tables = await ReadLinesAsync(
            connection,
            $"""
             SELECT name FROM sqlite_master
             WHERE type = 'table'
               AND name NOT LIKE 'sqlite~_%' ESCAPE '~'
               AND name NOT LIKE '~_~_EF%' ESCAPE '~'
               AND name {(marketRegion ? "" : "NOT ")}LIKE 'MarketObservation%';
             """);
        var rows = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var table in tables)
        {
            rows[table] = string.Join(
                '\n',
                (await ReadLinesAsync(connection, $"SELECT * FROM \"{table}\";"))
                    .Order(StringComparer.Ordinal));
        }

        return rows;
    }

    private static async Task<List<string>> ReadLinesAsync(
        SqliteConnection connection,
        string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var lines = new List<string>();

        while (await reader.ReadAsync())
        {
            lines.Add(string.Join(
                '|',
                Enumerable.Range(0, reader.FieldCount).Select(index => reader.GetValue(index) switch
                {
                    DBNull => "NULL",
                    byte[] bytes => Convert.ToHexString(bytes),
                    var value => Convert.ToString(value, CultureInfo.InvariantCulture)
                })));
        }

        return lines;
    }

    // The shipped use cases write the history, as an M010 build would have.
    private static ServiceProvider CreateServices(
        string databasePath,
        string backupDirectory)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddWealthLedgerInfrastructure(
            new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Storage:DatabasePath"] = databasePath,
                        ["Backup:Directory"] = backupDirectory
                    })
                .Build(),
            new LocalDataRuntimeContext("Testing", Directory.GetCurrentDirectory()));
        services.AddScoped<ICoreLedgerSetupSessionFactory, UncheckedSetupSession>();
        services.AddScoped<InitializeCoreLedgerUseCase>();
        services.AddScoped<CreateOpeningBalanceCurrencyUseCase>();
        services.AddScoped<CreateOpeningBalanceAccountUseCase>();
        services.AddScoped<CreateOpeningBalanceAssetUseCase>();
        services.AddScoped<RecordOpeningBalanceUseCase>();
        services.AddScoped<RecordContributionUseCase>();
        services.AddScoped<RecordFundPurchaseUseCase>();
        services.AddScoped<RecordPhysicalGoldPurchaseUseCase>();
        services.AddScoped<PreviewPhysicalGoldSaleUseCase>();
        services.AddScoped<RecordPhysicalGoldSaleUseCase>();
        services.AddScoped<ReversePostedTransactionUseCase>();
        services.AddScoped<RecordEvidenceUseCase>();
        services.AddScoped<RecordEvidenceObservationsUseCase>();
        services.AddScoped<RunReconciliationUseCase>();
        services.AddScoped<ResolveReconciliationItemUseCase>();
        services.AddScoped<GetReconciliationRunUseCase>();

        return services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static async Task<M010DrillDatabase> SeedAsync(IServiceProvider services)
    {
        T Get<T>() where T : notnull => services.GetRequiredService<T>();
        static DateOnly September(int day) => new(2026, 9, day);
        static Money Lira(long minorUnits) => Money.FromMinorUnits(minorUnits, CurrencyCode.TRY);

        var setup = await Get<InitializeCoreLedgerUseCase>()
            .ExecuteAsync(ApiTestData.CreateSetupCommand());
        var dollar = new CurrencyCode("USD");
        await Get<CreateOpeningBalanceCurrencyUseCase>().ExecuteAsync(
            new CreateOpeningBalanceCurrencyCommand(dollar, "Synthetic drill dollar", 2));
        var vaultId = (await Get<CreateOpeningBalanceAccountUseCase>().ExecuteAsync(
                new CreateOpeningBalanceAccountCommand(
                    setup.HouseholdId,
                    InstitutionId: null,
                    "DRILL_VAULT",
                    "Synthetic drill vault",
                    AccountType.PhysicalVault,
                    new DateOnly(2026, 1, 1))))
            .Reference.AccountId;
        var goldId = await CreateAssetAsync(
            "DRILL_GOLD", AssetType.PhysicalGold, CurrencyCode.TRY, LotTrackingMode.Required);
        var dollarId = await CreateAssetAsync(
            "DRILL_USD", AssetType.Currency, dollar, LotTrackingMode.None);
        var equityId = await CreateAssetAsync(
            "DRILL_EQUITY", AssetType.Equity, dollar, LotTrackingMode.Required);

        // No accepted workflow creates a second portfolio yet.
        var sidePortfolioId = Guid.NewGuid();
        var context = Get<WealthLedgerDbContext>();
        context.Portfolios.Add(new PortfolioRow
        {
            Id = sidePortfolioId,
            HouseholdId = setup.HouseholdId,
            Code = "DRILL_SIDE",
            Name = "Synthetic drill side portfolio",
            Status = PortfolioStatus.Active,
            CreatedAtUtc = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        await OpenAsync(dollarId, 1_000.25m, []);
        await OpenAsync(
            equityId,
            12m,
            [new OpeningBalanceLotCommand(Quantity.FromDecimal(12m), AcquiredOn: null, CostBasis.Unknown())]);
        await Get<RecordContributionUseCase>().ExecuteAsync(
            "m010-drill-contribution",
            new RecordContributionCommand(
                setup.HouseholdId,
                setup.PortfolioId,
                setup.AccountId,
                setup.CashAssetId,
                Lira(100_000_000),
                CashFlowCategory.Other,
                September(1),
                ExternalReference: "DRILL-CONTRIBUTION"));
        await Get<RecordFundPurchaseUseCase>().ExecuteAsync(
            "m010-drill-fund",
            new RecordFundPurchaseCommand(
                setup.HouseholdId,
                setup.PortfolioId,
                setup.AccountId,
                setup.FundAssetId,
                setup.CashAssetId,
                Quantity.FromDecimal(125.5m),
                UnitPrice.FromDecimal(200m, CurrencyCode.TRY),
                Lira(2_510_000),
                September(2),
                ExternalReference: "DRILL-FUND"));
        var purchase = await BuyGoldAsync("m010-drill-gold-916", 30m, 916_000, 3, 300_000, September(3));
        await BuyGoldAsync("m010-drill-gold-995", 20m, 995_000, 2, 200_000, September(4));
        await SellAndReverseGoldAsync(purchase.AssetLotId);

        var evidenceId = (await Get<RecordEvidenceUseCase>().ExecuteAsync(
                "m010-drill-evidence",
                new RecordEvidenceCommand(
                    setup.HouseholdId,
                    EvidenceSourceKind.Statement,
                    StatementDate,
                    "Synthetic drill statement",
                    Reference: "DRILL-STATEMENT",
                    TransactionIds: [purchase.TransactionId],
                    Attachment: new EvidenceAttachmentUpload(
                        "drill-statement.pdf",
                        EvidenceMediaType.Pdf,
                        Encoding.ASCII.GetBytes("%PDF-1.7\n%synthetic drill statement\n%%EOF\n")))))
            .EvidenceId;
        await Get<RecordEvidenceObservationsUseCase>().ExecuteAsync(
            new RecordEvidenceObservationsCommand(
                setup.HouseholdId,
                evidenceId,
                [
                    new EvidenceObservationInput(
                        setup.PortfolioId,
                        vaultId,
                        goldId,
                        Quantity.FromDecimal(50m).RawE8,
                        ObservedPieceCount: 5),
                    new EvidenceObservationInput(
                        setup.PortfolioId,
                        setup.AccountId,
                        setup.CashAssetId,
                        Quantity.FromDecimal(970_000m).RawE8)
                ]));
        var runId = (await Get<RunReconciliationUseCase>().ExecuteAsync(
                "m010-drill-run",
                new RunReconciliationCommand(setup.HouseholdId, evidenceId)))
            .ReconciliationRunId;
        var run = await Get<GetReconciliationRunUseCase>().ExecuteAsync(
            new GetReconciliationRunQuery(setup.HouseholdId, runId));
        await Get<ResolveReconciliationItemUseCase>().ExecuteAsync(
            new ResolveReconciliationItemCommand(
                setup.HouseholdId,
                runId,
                run.Items.Single(item => item.Scope.AssetId == setup.CashAssetId).ReconciliationItemId,
                ReconciliationResolutionKind.DocumentedException,
                Explanation: "Synthetic drill exception."));

        return new M010DrillDatabase(
            setup.HouseholdId,
            sidePortfolioId,
            setup.FundAssetId,
            equityId,
            evidenceId,
            runId);

        async Task<Guid> CreateAssetAsync(
            string code,
            AssetType type,
            CurrencyCode currency,
            LotTrackingMode lots)
            => (await Get<CreateOpeningBalanceAssetUseCase>().ExecuteAsync(
                    new CreateOpeningBalanceAssetCommand(code, $"Synthetic {code}", type, currency, lots)))
                .Reference.AssetId;

        Task OpenAsync(
            Guid assetId,
            decimal quantity,
            IReadOnlyList<OpeningBalanceLotCommand> lots)
            => Get<RecordOpeningBalanceUseCase>().ExecuteAsync(
                $"m010-drill-opening-{assetId:N}",
                new RecordOpeningBalanceCommand(
                    setup.HouseholdId,
                    sidePortfolioId,
                    setup.AccountId,
                    assetId,
                    September(1),
                    Quantity.FromDecimal(quantity),
                    "DRILL-OPENING",
                    "Synthetic drill opening.",
                    lots));

        Task<RecordPhysicalGoldPurchaseResult> BuyGoldAsync(
            string key,
            decimal grams,
            int fineness,
            int pieces,
            long minorUnits,
            DateOnly date)
            => Get<RecordPhysicalGoldPurchaseUseCase>().ExecuteAsync(
                key,
                new PhysicalGoldPurchaseCommand(
                    setup.HouseholdId,
                    setup.PortfolioId,
                    vaultId,
                    setup.AccountId,
                    goldId,
                    setup.CashAssetId,
                    Quantity.FromDecimal(grams),
                    new Fineness(fineness),
                    pieces,
                    Lira(minorUnits),
                    date,
                    ExternalReference: "DRILL-GOLD-PURCHASE"));

        async Task SellAndReverseGoldAsync(Guid lotId)
        {
            var command = new PhysicalGoldSaleCommand(
                setup.HouseholdId,
                setup.PortfolioId,
                vaultId,
                setup.AccountId,
                goldId,
                setup.CashAssetId,
                Quantity.FromDecimal(10m),
                PieceCount: 1,
                [new PhysicalGoldSelectedLot(lotId, Quantity.FromDecimal(10m), PieceCount: 1)],
                Lira(100_000),
                September(5),
                ExternalReference: "DRILL-GOLD-SALE");
            var preview = await Get<PreviewPhysicalGoldSaleUseCase>().ExecuteAsync(command);
            var sale = await Get<RecordPhysicalGoldSaleUseCase>().ExecuteAsync(
                "m010-drill-gold-sale",
                command with { ReviewedPlanFingerprint = preview.PlanFingerprint });
            await Get<ReversePostedTransactionUseCase>().ExecuteAsync(
                "m010-drill-reversal",
                new ReversePostedTransactionCommand(sale.TransactionId, "Synthetic drill reversal."));
        }
    }

    /// <summary>
    /// The shipped session refuses a database that is not at the newest
    /// migration, which is exactly the database this drill needs.
    /// </summary>
    private sealed class UncheckedSetupSession(WealthLedgerDbContext context)
        : ICoreLedgerSetupSessionFactory, ICoreLedgerSetupSession
    {
        public Task<LocalDataOperationResult<ICoreLedgerSetupSession>> OpenAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(
                LocalDataOperationResult<ICoreLedgerSetupSession>.Success(this));

        public Task<bool> TryInitializeAsync(
            CoreLedgerSetup setup,
            CancellationToken cancellationToken = default)
            => new EfCoreLedgerSetupStore(context).TryInitializeAsync(setup, cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
