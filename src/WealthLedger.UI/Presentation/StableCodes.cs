using WealthLedger.Domain.Assets;
using WealthLedger.Domain.Evidence;
using WealthLedger.Domain.Ledger;
using WealthLedger.Domain.Lots;
using WealthLedger.Domain.MarketReference;
using WealthLedger.Domain.Portfolios;
using WealthLedger.Domain.Reconciliation;
using WealthLedger.Application.LocalData;
using WealthLedger.Application.Reconciliation;
using WealthLedger.Application.Valuation;

namespace WealthLedger.UI.Presentation;

/// <summary>
/// Families of stable enum-like codes the UI can describe.
/// </summary>
/// <remarks>
/// The family is part of the lookup key so two families may safely share a
/// code. <c>CASH</c> means an asset type in one family and an account type in
/// another, and they carry different human descriptions.
/// </remarks>
public enum StableCodeFamily
{
    AssetType,
    AssetUnit,
    LotTrackingMode,
    InstitutionType,
    AccountType,
    PortfolioStatus,
    TransactionType,
    TransactionStatus,
    EntryRole,
    CashFlowCategory,
    CostType,
    CostTreatment,
    CostBasisStatus,
    LocalDatabaseCompatibility,
    LocalDataIntegrityStatus,
    LocalBackupWorkspaceBinding,
    BackupEncryptionMode,
    EvidenceSourceKind,
    EvidenceMediaType,
    ReconciliationMethod,
    ReconciliationComparisonStatus,
    ReconciliationResolutionState,
    MarketSeriesKind,
    MarketQuoteUnit,
    MarketRevisionKind,
    MarketCaptureMethod,
    ValuationCompleteness,
    ObservationFreshness,

    /// <summary>
    /// Application already states these reasons as stable text codes.
    /// </summary>
    ValuationIssue,

    /// <summary>
    /// Application already states these notices as stable text codes.
    /// </summary>
    ValuationWarning
}

/// <summary>
/// Maps Domain enum values to the stable text codes shown to a human.
/// </summary>
/// <remarks>
/// <para>
/// These codes are contract values, not display text. They are never
/// translated, and the UI shows them only as technical detail beside a
/// localized description.
/// </para>
/// <para>
/// Each delivery mechanism owns its own mapping in this repository:
/// persistence maps for storage and the API maps for transport. This mapping
/// exists so the UI assembly does not have to reference Infrastructure or the
/// API contracts. A test pins every value here against the API's codes so the
/// three cannot drift apart silently.
/// </para>
/// </remarks>
public static class StableCodes
{
    public static string ToCode(AssetType value)
        => value switch
        {
            AssetType.Cash => "CASH",
            AssetType.Currency => "CURRENCY",
            AssetType.Fund => "FUND",
            AssetType.Equity => "EQUITY",
            AssetType.PhysicalGold => "PHYSICAL_GOLD",
            AssetType.RealEstate => "REAL_ESTATE",
            AssetType.Land => "LAND",
            AssetType.Vehicle => "VEHICLE",
            AssetType.Other => "OTHER",
            _ => throw Unsupported(value)
        };

    public static string ToCode(AssetUnit value)
        => value switch
        {
            AssetUnit.CurrencyUnit => "CURRENCY_UNIT",
            AssetUnit.FundUnit => "FUND_UNIT",
            AssetUnit.Share => "SHARE",
            AssetUnit.GrossGram => "GROSS_GRAM",
            AssetUnit.Piece => "PIECE",
            AssetUnit.Property => "PROPERTY",
            AssetUnit.LandParcel => "LAND_PARCEL",
            AssetUnit.Vehicle => "VEHICLE",
            AssetUnit.Other => "OTHER",
            _ => throw Unsupported(value)
        };

    public static string ToCode(LotTrackingMode value)
        => value switch
        {
            LotTrackingMode.None => "NONE",
            LotTrackingMode.Optional => "OPTIONAL",
            LotTrackingMode.Required => "REQUIRED",
            _ => throw Unsupported(value)
        };

    public static string ToCode(InstitutionType value)
        => value switch
        {
            InstitutionType.Bank => "BANK",
            InstitutionType.Broker => "BROKER",
            InstitutionType.AssetManager => "ASSET_MANAGER",
            InstitutionType.Jeweler => "JEWELER",
            InstitutionType.Pension => "PENSION",
            InstitutionType.Other => "OTHER",
            _ => throw Unsupported(value)
        };

    public static string ToCode(AccountType value)
        => value switch
        {
            AccountType.Cash => "CASH",
            AccountType.Investment => "INVESTMENT",
            AccountType.PhysicalVault => "PHYSICAL_VAULT",
            AccountType.Pension => "PENSION",
            AccountType.PropertyRegistry => "PROPERTY_REGISTRY",
            AccountType.Other => "OTHER",
            _ => throw Unsupported(value)
        };

    public static string ToCode(PortfolioStatus value)
        => value switch
        {
            PortfolioStatus.Active => "ACTIVE",
            PortfolioStatus.Closed => "CLOSED",
            PortfolioStatus.Archived => "ARCHIVED",
            _ => throw Unsupported(value)
        };

    public static string ToCode(TransactionType value)
        => value switch
        {
            TransactionType.Contribution => "CONTRIBUTION",
            TransactionType.Withdrawal => "WITHDRAWAL",
            TransactionType.Buy => "BUY",
            TransactionType.Sell => "SELL",
            TransactionType.Transfer => "TRANSFER",
            TransactionType.Dividend => "DIVIDEND",
            TransactionType.Income => "INCOME",
            TransactionType.Expense => "EXPENSE",
            TransactionType.Fee => "FEE",
            TransactionType.Tax => "TAX",
            TransactionType.CorporateAction => "CORPORATE_ACTION",
            TransactionType.OpeningBalance => "OPENING_BALANCE",
            TransactionType.Adjustment => "ADJUSTMENT",
            TransactionType.Reversal => "REVERSAL",
            _ => throw Unsupported(value)
        };

    public static string ToCode(TransactionStatus value)
        => value switch
        {
            TransactionStatus.Draft => "DRAFT",
            TransactionStatus.Ordered => "ORDERED",
            TransactionStatus.Posted => "POSTED",
            TransactionStatus.Cancelled => "CANCELLED",
            _ => throw Unsupported(value)
        };

    public static string ToCode(EntryRole value)
        => value switch
        {
            EntryRole.Principal => "PRINCIPAL",
            EntryRole.Consideration => "CONSIDERATION",
            EntryRole.Transfer => "TRANSFER",
            EntryRole.Income => "INCOME",
            EntryRole.Fee => "FEE",
            EntryRole.Tax => "TAX",
            EntryRole.Adjustment => "ADJUSTMENT",
            _ => throw Unsupported(value)
        };

    public static string ToCode(CashFlowCategory value)
        => value switch
        {
            CashFlowCategory.Salary => "SALARY",
            CashFlowCategory.Bonus => "BONUS",
            CashFlowCategory.AcademicIncome => "ACADEMIC_INCOME",
            CashFlowCategory.Gift => "GIFT",
            CashFlowCategory.ExternalSale => "EXTERNAL_SALE",
            CashFlowCategory.Other => "OTHER",
            _ => throw Unsupported(value)
        };

    public static string ToCode(CostType value)
        => value switch
        {
            CostType.Commission => "COMMISSION",
            CostType.WithholdingTax => "WITHHOLDING_TAX",
            CostType.OtherTax => "OTHER_TAX",
            CostType.MakingCharge => "MAKING_CHARGE",
            CostType.Brokerage => "BROKERAGE",
            CostType.TitleDeed => "TITLE_DEED",
            CostType.Expertise => "EXPERTISE",
            CostType.Notary => "NOTARY",
            CostType.Insurance => "INSURANCE",
            CostType.Other => "OTHER",
            _ => throw Unsupported(value)
        };

    public static string ToCode(CostTreatment value)
        => value switch
        {
            CostTreatment.AdditionalCashOutflow => "ADDITIONAL_CASH_OUTFLOW",
            CostTreatment.WithheldFromProceeds => "WITHHELD_FROM_PROCEEDS",
            CostTreatment.IncludedInConsideration => "INCLUDED_IN_CONSIDERATION",
            CostTreatment.InformationalOnly => "INFORMATIONAL_ONLY",
            _ => throw Unsupported(value)
        };

    public static string ToCode(CostBasisStatus value)
        => value switch
        {
            CostBasisStatus.Known => "KNOWN",
            CostBasisStatus.Unknown => "UNKNOWN",
            CostBasisStatus.NotApplicable => "NOT_APPLICABLE",
            _ => throw Unsupported(value)
        };

    public static string ToCode(LocalDatabaseCompatibility value)
        => value switch
        {
            LocalDatabaseCompatibility.Uninitialized => "UNINITIALIZED",
            LocalDatabaseCompatibility.Compatible => "COMPATIBLE",
            LocalDatabaseCompatibility.MigrationRequired =>
                "MIGRATION_REQUIRED",
            LocalDatabaseCompatibility.Incompatible => "INCOMPATIBLE",
            _ => throw Unsupported(value)
        };

    public static string ToCode(LocalDataIntegrityStatus value)
        => value switch
        {
            LocalDataIntegrityStatus.NotChecked => "NOT_CHECKED",
            LocalDataIntegrityStatus.Passed => "PASSED",
            LocalDataIntegrityStatus.Failed => "FAILED",
            _ => throw Unsupported(value)
        };

    public static string ToCode(LocalBackupWorkspaceBinding value)
        => value switch
        {
            LocalBackupWorkspaceBinding.Unknown => "UNKNOWN",
            LocalBackupWorkspaceBinding.Matched => "MATCHED",
            LocalBackupWorkspaceBinding.Unrelated => "UNRELATED",
            _ => throw Unsupported(value)
        };

    public static string ToCode(EvidenceSourceKind value)
        => value switch
        {
            EvidenceSourceKind.Statement => "STATEMENT",
            EvidenceSourceKind.Receipt => "RECEIPT",
            EvidenceSourceKind.PhysicalCount => "PHYSICAL_COUNT",
            EvidenceSourceKind.ContractOrCertificate =>
                "CONTRACT_OR_CERTIFICATE",
            EvidenceSourceKind.Other => "OTHER",
            _ => throw Unsupported(value)
        };

    public static string ToCode(EvidenceMediaType value)
        => value switch
        {
            EvidenceMediaType.Pdf => "PDF",
            EvidenceMediaType.Png => "PNG",
            EvidenceMediaType.Jpeg => "JPEG",
            EvidenceMediaType.PlainText => "PLAIN_TEXT",
            EvidenceMediaType.Csv => "CSV",
            _ => throw Unsupported(value)
        };

    public static string ToCode(ReconciliationMethod value)
        => value switch
        {
            ReconciliationMethod.ExactScopeQuantityAsOf =>
                "EXACT_SCOPE_QUANTITY_AS_OF",
            _ => throw Unsupported(value)
        };

    public static string ToCode(ReconciliationComparisonStatus value)
        => value switch
        {
            ReconciliationComparisonStatus.Matched => "MATCHED",
            ReconciliationComparisonStatus.OutOfTolerance => "OUT_OF_TOLERANCE",
            _ => throw Unsupported(value)
        };

    public static string ToCode(ReconciliationResolutionState value)
        => value switch
        {
            ReconciliationResolutionState.Open => "OPEN",
            ReconciliationResolutionState.CorrectedByTransaction =>
                "CORRECTED_BY_TRANSACTION",
            ReconciliationResolutionState.DocumentedException =>
                "DOCUMENTED_EXCEPTION",
            _ => throw Unsupported(value)
        };

    public static string ToCode(MarketSeriesKind value)
        => value switch
        {
            MarketSeriesKind.FundNav => "FUND_NAV",
            MarketSeriesKind.EquityClose => "EQUITY_CLOSE",
            MarketSeriesKind.FxRate => "FX_RATE",
            MarketSeriesKind.PhysicalGoldBidAsk => "PHYSICAL_GOLD_BID_ASK",
            _ => throw Unsupported(value)
        };

    public static string ToCode(MarketQuoteUnit value)
        => value switch
        {
            MarketQuoteUnit.FundUnit => "FUND_UNIT",
            MarketQuoteUnit.Share => "SHARE",
            MarketQuoteUnit.ForeignCurrencyUnit => "FOREIGN_CURRENCY_UNIT",
            MarketQuoteUnit.FineGram => "FINE_GRAM",
            _ => throw Unsupported(value)
        };

    public static string ToCode(MarketRevisionKind value)
        => value switch
        {
            MarketRevisionKind.Initial => "INITIAL",
            MarketRevisionKind.Replacement => "REPLACEMENT",
            MarketRevisionKind.Withdrawal => "WITHDRAWAL",
            _ => throw Unsupported(value)
        };

    public static string ToCode(MarketCaptureMethod value)
        => value switch
        {
            MarketCaptureMethod.Manual => "MANUAL",
            _ => throw Unsupported(value)
        };

    public static string ToCode(ValuationCompleteness value)
        => value switch
        {
            ValuationCompleteness.Complete => "COMPLETE",
            ValuationCompleteness.Partial => "PARTIAL",
            ValuationCompleteness.Unavailable => "UNAVAILABLE",
            _ => throw Unsupported(value)
        };

    public static string ToCode(ObservationFreshness value)
        => value switch
        {
            ObservationFreshness.Fresh => "FRESH",
            ObservationFreshness.Stale => "STALE",
            _ => throw Unsupported(value)
        };

    private static ArgumentOutOfRangeException Unsupported<T>(T value)
        => new(
            nameof(value),
            value,
            "The value has no stable presentation code.");
}
