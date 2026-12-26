using WealthLedger.Api.Endpoints;
using WealthLedger.Api.ErrorHandling;
using WealthLedger.Api.Startup;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.Evidence;
using WealthLedger.Application.FundTrades;
using WealthLedger.Application.Inventory;
using WealthLedger.Application.LedgerSearch;
using WealthLedger.Domain.Lots;
using WealthLedger.Application.LocalData;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Navigation;
using WealthLedger.Application.OpeningBalances;
using WealthLedger.Application.Positions;
using WealthLedger.Application.PhysicalGold;
using WealthLedger.Application.Reconciliation;
using WealthLedger.Application.Setup;
using WealthLedger.Application.Valuation;
using WealthLedger.Infrastructure;
using WealthLedger.Infrastructure.LocalData;
using WealthLedger.UI;
using WealthLedger.UI.Hosting;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseStaticWebAssets();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddWealthLedgerUi();
builder.Services.AddWealthLedgerInfrastructure(
    builder.Configuration,
    new LocalDataRuntimeContext(
        builder.Environment.EnvironmentName,
        builder.Environment.ContentRootPath));
builder.Services.AddScoped<RecordContributionUseCase>();
builder.Services.AddScoped<RecordFundPurchaseUseCase>();
builder.Services.AddScoped<GetPositionUseCase>();
builder.Services.AddScoped<InitializeCoreLedgerUseCase>();
builder.Services.AddScoped<GetCoreLedgerSetupStateUseCase>();
builder.Services.AddScoped<SelectLocalStartupModeUseCase>();
builder.Services.AddScoped<GetLocalDataStatusUseCase>();
builder.Services.AddScoped<InitializeLocalDatabaseUseCase>();
builder.Services.AddScoped<CreateLocalBackupUseCase>();
builder.Services.AddScoped<GetLedgerTransactionUseCase>();
builder.Services.AddScoped<GetLedgerTransactionExplanationUseCase>();
builder.Services.AddScoped<PreviewPostedTransactionReversalUseCase>();
builder.Services.AddScoped<ReversePostedTransactionUseCase>();
builder.Services.AddScoped<ListHouseholdsUseCase>();
builder.Services.AddScoped<GetHouseholdUseCase>();
builder.Services.AddScoped<ListHouseholdMembersUseCase>();
builder.Services.AddScoped<ListInstitutionsUseCase>();
builder.Services.AddScoped<ListPortfoliosUseCase>();
builder.Services.AddScoped<ListAccountsUseCase>();
builder.Services.AddScoped<ListCurrenciesUseCase>();
builder.Services.AddScoped<ListAssetsUseCase>();
builder.Services.AddScoped<ListRecentLedgerTransactionsUseCase>();
builder.Services.AddScoped<ListOpeningBalanceChoicesUseCase>();
builder.Services.AddScoped<CreateOpeningBalanceCurrencyUseCase>();
builder.Services.AddScoped<CreateOpeningBalanceInstitutionUseCase>();
builder.Services.AddScoped<CreateOpeningBalanceAccountUseCase>();
builder.Services.AddScoped<CreateOpeningBalanceAssetUseCase>();
builder.Services.AddScoped<PreviewOpeningBalanceUseCase>();
builder.Services.AddScoped<RecordOpeningBalanceUseCase>();
builder.Services.AddScoped<GetOpeningBalanceVerificationUseCase>();

// M008 fund trade lifecycle.
builder.Services.AddSingleton<LotAllocationService>();
builder.Services.AddScoped<ListFundTradeChoicesUseCase>();
builder.Services.AddScoped<PreviewFundPurchaseUseCase>();
builder.Services.AddScoped<PreviewFundSaleUseCase>();
builder.Services.AddScoped<RecordFundSaleUseCase>();
builder.Services.AddScoped<GetFundTradeVerificationUseCase>();

// M009 physical-gold lifecycle.
builder.Services.AddScoped<ListPhysicalGoldChoicesUseCase>();
builder.Services.AddScoped<PreviewPhysicalGoldPurchaseUseCase>();
builder.Services.AddScoped<RecordPhysicalGoldPurchaseUseCase>();
builder.Services.AddScoped<PreviewPhysicalGoldSaleUseCase>();
builder.Services.AddScoped<RecordPhysicalGoldSaleUseCase>();
builder.Services.AddScoped<PreviewPhysicalGoldTransferUseCase>();
builder.Services.AddScoped<RecordPhysicalGoldTransferUseCase>();
builder.Services.AddScoped<GetPhysicalGoldActivityVerificationUseCase>();
builder.Services.AddScoped<GetPhysicalGoldCustodyInventoryUseCase>();

// M010 search, inventory, evidence and reconciliation.
builder.Services.AddScoped<SearchLedgerTransactionsUseCase>();
builder.Services.AddScoped<ListPositionInventoryUseCase>();
builder.Services.AddScoped<ListLotInventoryUseCase>();
builder.Services.AddScoped<RecordEvidenceUseCase>();
builder.Services.AddScoped<LinkEvidenceTransactionsUseCase>();
builder.Services.AddScoped<RecordEvidenceObservationsUseCase>();
builder.Services.AddScoped<ListEvidenceUseCase>();
builder.Services.AddScoped<GetEvidenceUseCase>();
builder.Services.AddScoped<ListEvidenceObservationsUseCase>();
builder.Services.AddScoped<ListTransactionEvidenceUseCase>();
builder.Services.AddScoped<GetEvidenceAttachmentContentUseCase>();
builder.Services.AddScoped<RunReconciliationUseCase>();
builder.Services.AddScoped<ResolveReconciliationItemUseCase>();
builder.Services.AddScoped<ListReconciliationRunsUseCase>();
builder.Services.AddScoped<GetReconciliationRunUseCase>();

// M011 market observations and dated valuation.
builder.Services.AddScoped<RecordMarketObservationUseCase>();
builder.Services.AddScoped<ReplaceMarketObservationUseCase>();
builder.Services.AddScoped<WithdrawMarketObservationUseCase>();
builder.Services.AddScoped<GetMarketObservationUseCase>();
builder.Services.AddScoped<ListMarketObservationHistoryUseCase>();
builder.Services.AddScoped<DeriveDatedValuationUseCase>();

var app = builder.Build();

var hostingFailure = LocalHostingPolicy.Validate(app.Configuration);

if (hostingFailure is not null)
{
    WriteStartupFailure(hostingFailure);
    return;
}

var presentationFailure =
    LocalPresentationStartup.Validate(app.Services);

if (presentationFailure is not null)
{
    WriteStartupFailure(presentationFailure);
    return;
}

LocalStartupSelection startupSelection;

await using (var scope =
             app.Services.CreateAsyncScope())
{
    startupSelection = await scope.ServiceProvider
        .GetRequiredService<SelectLocalStartupModeUseCase>()
        .ExecuteAsync();
}

if (startupSelection.Mode == LocalStartupMode.Ready)
{
    var readyStartupResult = await app.Services
        .GetRequiredService<ILocalApiDatabaseStartup>()
        .StartAsync();

    if (!readyStartupResult.Succeeded)
    {
        startupSelection = new LocalStartupSelection(
            LocalStartupMode.Blocked,
            startupSelection.Status,
            readyStartupResult.Failure,
            startupSelection.WorkspaceState);
    }
}

app.Logger.LogInformation(
    "Local startup mode: {StartupMode}",
    startupSelection.Mode);

app.Services
    .GetRequiredService<LocalUiStartupContext>()
    .Initialize(startupSelection);

if (startupSelection.Mode == LocalStartupMode.Blocked
    && startupSelection.Failure is not null)
{
    app.Logger.LogWarning(
        "Local startup is blocked: {FailureCategory}",
        startupSelection.Failure.Category);
}

app.UseExceptionHandler();
app.UseWealthLedgerUi();

var mapRazorPages = false;

switch (startupSelection.Mode)
{
    case LocalStartupMode.Ready:
        mapRazorPages = true;
        app.MapLedgerEndpoints();
        app.MapNavigationEndpoints();
        app.MapPositionEndpoints();
        app.MapOpeningBalanceEndpoints();
        app.MapFundTradeEndpoints();
        app.MapPhysicalGoldEndpoints();
        app.MapLedgerSearchEndpoints();
        app.MapInventoryEndpoints();
        app.MapEvidenceEndpoints();
        app.MapReconciliationEndpoints();
        app.MapMarketObservationEndpoints();
        app.MapValuationEndpoints();
        break;

    case LocalStartupMode.WorkspaceUninitialized:
        mapRazorPages = true;

        if (app.Configuration.GetValue<bool>("Setup:Enabled"))
        {
            app.MapSetupEndpoints();
        }

        break;

    case LocalStartupMode.StorageUninitialized:
        mapRazorPages = true;
        break;

    case LocalStartupMode.Blocked:
        mapRazorPages = true;
        break;

    case LocalStartupMode.InitialBackupRequired:
        mapRazorPages = true;
        break;

    default:
        throw new InvalidOperationException(
            $"Unsupported local startup mode: {startupSelection.Mode}.");
}

if (mapRazorPages)
{
    app.MapRazorPages();
}

app.Run();

static void WriteStartupFailure(LocalDataFailure failure)
{
    Console.Error.WriteLine(
        $"STARTUP {failure.Category.ToString().ToUpperInvariant()}: {failure.Message}");
    Environment.ExitCode = (int)failure.Category;
}

public partial class Program;
