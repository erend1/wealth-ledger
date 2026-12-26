using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WealthLedger.Application.Common;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.Evidence;
using WealthLedger.Application.FundTrades;
using WealthLedger.Application.Inventory;
using WealthLedger.Application.LedgerSearch;
using WealthLedger.Application.LocalData;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Navigation;
using WealthLedger.Application.OpeningBalances;
using WealthLedger.Application.Positions;
using WealthLedger.Application.PhysicalGold;
using WealthLedger.Application.Reconciliation;
using WealthLedger.Application.Setup;
using WealthLedger.Application.Valuation;
using WealthLedger.Infrastructure.LocalData;
using WealthLedger.Infrastructure.Persistence;

namespace WealthLedger.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddWealthLedgerInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        LocalDataRuntimeContext runtimeContext)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(runtimeContext);

        services.AddSingleton(runtimeContext);
        var pathEnvironment = LocalDataPathEnvironment.Create(runtimeContext);
        services.AddSingleton(pathEnvironment);
        services.AddSingleton(
            _ => new LocalDataPathResolver(configuration, pathEnvironment));
        services.AddSingleton(
            serviceProvider => new LocalDatabaseOwnershipGuard(
                serviceProvider.GetRequiredService<LocalDataPathResolver>()));
        services.AddSingleton(_ => new SqliteDatabaseVerifier());
        services.AddSingleton(
            serviceProvider => new LocalBackupPackageReader(
                serviceProvider.GetRequiredService<SqliteDatabaseVerifier>()));
        services.AddSingleton<ILocalDataOperationHooks>(
            NoOpLocalDataOperationHooks.Instance);
        services.AddSingleton(
            serviceProvider => new SqliteBackupService(
                serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                serviceProvider.GetRequiredService<SqliteDatabaseVerifier>(),
                serviceProvider.GetRequiredService<LocalBackupPackageReader>(),
                serviceProvider.GetRequiredService<TimeProvider>(),
                serviceProvider.GetRequiredService<ILocalDataOperationHooks>()));
        services.AddSingleton(
            serviceProvider => new SqliteRestoreService(
                serviceProvider.GetRequiredService<LocalBackupPackageReader>(),
                serviceProvider.GetRequiredService<SqliteDatabaseVerifier>(),
                serviceProvider.GetRequiredService<TimeProvider>(),
                serviceProvider.GetRequiredService<ILocalDataOperationHooks>()));
        services.AddSingleton<ILocalDataStatusReader>(
            serviceProvider => new SqliteLocalDataStatusReader(
                serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                serviceProvider.GetRequiredService<LocalDatabaseOwnershipGuard>(),
                serviceProvider.GetRequiredService<SqliteDatabaseVerifier>(),
                serviceProvider.GetRequiredService<LocalBackupPackageReader>()));
        services.AddSingleton<ILocalDatabaseInitializer>(
            serviceProvider => new SqliteLocalDatabaseInitializer(
                serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                serviceProvider.GetRequiredService<LocalDatabaseOwnershipGuard>(),
                serviceProvider.GetRequiredService<SqliteDatabaseVerifier>(),
                serviceProvider.GetRequiredService<TimeProvider>(),
                serviceProvider.GetRequiredService<ILocalDataOperationHooks>()));
        services.AddSingleton<ILocalBackupCreator>(
            serviceProvider => new SqliteLocalBackupCreator(
                serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                serviceProvider.GetRequiredService<LocalDatabaseOwnershipGuard>(),
                serviceProvider.GetRequiredService<SqliteBackupService>()));
        services.AddSingleton<ILocalBackupVerifier>(
            serviceProvider => new SqliteLocalBackupVerifier(
                serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                serviceProvider.GetRequiredService<LocalBackupPackageReader>()));
        services.AddSingleton<ILocalRestoreStager>(
            serviceProvider => new SqliteLocalRestoreStager(
                serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                serviceProvider.GetRequiredService<SqliteRestoreService>()));
        services.AddSingleton<ILocalDatabaseReplacementSessionFactory>(
            serviceProvider =>
                new SqliteLocalDatabaseReplacementSessionFactory(
                    serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                    serviceProvider.GetRequiredService<LocalDatabaseOwnershipGuard>(),
                    serviceProvider.GetRequiredService<SqliteRestoreService>(),
                    serviceProvider.GetRequiredService<SqliteBackupService>(),
                    serviceProvider.GetRequiredService<LocalBackupPackageReader>(),
                    serviceProvider.GetRequiredService<SqliteDatabaseVerifier>(),
                    serviceProvider.GetRequiredService<TimeProvider>(),
                    serviceProvider.GetRequiredService<ILocalDataOperationHooks>()));
        services.AddSingleton<ILocalDatabaseMigrationSessionFactory>(
            serviceProvider => new SqliteLocalDatabaseMigrationSessionFactory(
                serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                serviceProvider.GetRequiredService<LocalDatabaseOwnershipGuard>(),
                serviceProvider.GetRequiredService<SqliteBackupService>(),
                serviceProvider.GetRequiredService<LocalBackupPackageReader>(),
                serviceProvider.GetRequiredService<SqliteDatabaseVerifier>(),
                serviceProvider.GetRequiredService<TimeProvider>(),
                serviceProvider.GetRequiredService<ILocalDataOperationHooks>()));
        services.AddScoped<ICoreLedgerSetupStateReader, EfCoreLedgerSetupStateReader>();
        services.AddSingleton<ICoreLedgerSetupSessionFactory>(
            serviceProvider =>
                new SqliteCoreLedgerSetupSessionFactory(
                    serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                    serviceProvider.GetRequiredService<LocalDatabaseOwnershipGuard>(),
                    serviceProvider.GetRequiredService<SqliteDatabaseVerifier>()));
        services.AddSingleton<ILocalApiDatabaseStartup>(
            serviceProvider => new LocalApiDatabaseStartup(
                serviceProvider.GetRequiredService<LocalDataPathResolver>(),
                serviceProvider.GetRequiredService<LocalDatabaseOwnershipGuard>(),
                serviceProvider.GetRequiredService<SqliteDatabaseVerifier>()));

        services.AddDbContext<WealthLedgerDbContext>(
            (serviceProvider, options) =>
            {
                var pathResult = serviceProvider
                    .GetRequiredService<LocalDataPathResolver>()
                    .ResolveDatabasePath();

                if (!pathResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        pathResult.Failure!.Message);
                }

                options.UseSqlite(
                    SqliteLocalDataConnectionFactory.BuildConnectionString(
                        pathResult.Value!.FullPath));
            });

        services.AddScoped<ILedgerReferenceData, EfCoreLedgerReferenceData>();
        services.AddScoped<IPostedEntrySource, EfCorePostedEntrySource>();
        services.AddScoped<
            IMasterNavigationReadStore,
            EfCoreMasterNavigationReadStore>();
        services.AddScoped<
            INavigationScopeReadStore,
            EfCoreNavigationScopeReadStore>();
        services.AddScoped<
            ILedgerNavigationReadStore,
            EfCoreLedgerNavigationReadStore>();
        services.AddScoped<
            ILedgerSearchReadStore,
            EfCoreLedgerSearchReadStore>();
        services.AddScoped<IInventoryReadStore, EfCoreInventoryReadStore>();
        services.AddScoped<IReadSnapshot, EfCoreReadSnapshot>();
        services.AddScoped<IValuationReadStore, EfCoreValuationReadStore>();
        services.AddScoped<IEvidenceStore, EfCoreEvidenceStore>();
        services.AddScoped<IEvidenceReadStore, EfCoreEvidenceReadStore>();
        services.AddScoped<IReconciliationStore, EfCoreReconciliationStore>();
        services.AddScoped<
            IReconciliationReadStore,
            EfCoreReconciliationReadStore>();
        services.AddScoped<IMarketObservationStore, EfCoreMarketObservationStore>();
        services.AddScoped<
            IMarketObservationReadStore,
            EfCoreMarketObservationReadStore>();

        services.AddScoped<EfCoreOpeningBalanceReferenceStore>();
        services.AddScoped<IOpeningBalanceReferenceReadStore>(
            serviceProvider =>
                serviceProvider.GetRequiredService<
                    EfCoreOpeningBalanceReferenceStore>());
        services.AddScoped<IOpeningBalanceReferenceWriteStore>(
            serviceProvider =>
                serviceProvider.GetRequiredService<
                    EfCoreOpeningBalanceReferenceStore>());
        services.AddScoped<
            IOpeningBalanceEffectiveHistoryReadStore,
            EfCoreOpeningBalanceEffectiveHistoryReadStore>();

        services.AddScoped<EfCoreLedgerPostingStore>();
        services.AddScoped<ILedgerPostingStore>(
            serviceProvider =>
                serviceProvider.GetRequiredService<EfCoreLedgerPostingStore>());
        services.AddScoped<ILedgerSubmissionStore>(
            serviceProvider =>
                serviceProvider.GetRequiredService<EfCoreLedgerPostingStore>());
        services.AddScoped<IFundTradePostingStore>(
            serviceProvider =>
                serviceProvider.GetRequiredService<EfCoreLedgerPostingStore>());
        services.AddScoped<IPhysicalGoldPostingStore>(
            serviceProvider =>
                serviceProvider.GetRequiredService<EfCoreLedgerPostingStore>());

        services.AddScoped<
            IFundLotCustodyReadStore,
            EfCoreFundLotCustodyReadStore>();
        services.AddScoped<
            IFundRealizedCostReadStore,
            EfCoreFundRealizedCostReadStore>();
        services.AddScoped<
            IFundTradeVerificationReadStore,
            EfCoreFundTradeVerificationReadStore>();
        services.AddScoped<
            IPhysicalGoldCustodyReadStore,
            EfCorePhysicalGoldCustodyReadStore>();
        services.AddScoped<
            IPhysicalGoldRealizedCostReadStore,
            EfCorePhysicalGoldRealizedCostReadStore>();
        services.AddScoped<
            IPhysicalGoldVerificationReadStore,
            EfCorePhysicalGoldVerificationReadStore>();

        services.AddScoped<ILedgerTransactionReadStore, EfCoreLedgerTransactionReadStore>();
        services.AddScoped<
            ILedgerTransactionCurrentContextReadStore,
            EfCoreLedgerTransactionCurrentContextReadStore>();

        services.AddScoped<ILedgerReversalStore, EfCoreLedgerReversalStore>();

        return services;
    }
}
