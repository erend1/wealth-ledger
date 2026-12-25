using WealthLedger.Application.Navigation;
using WealthLedger.Application.FundTrades;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.Ledger;
using WealthLedger.Domain.Lots;
using WealthLedger.Domain.Portfolios;
using WealthLedger.UI.Pages.Record;

namespace WealthLedger.UI.Tests.Record;

public sealed class FundTradeFormMapperTests
{
    private static readonly Guid HouseholdId = Guid.Parse(
        "11111111-1111-1111-1111-111111111111");
    private static readonly Guid PortfolioId = Guid.Parse(
        "22222222-2222-2222-2222-222222222222");
    private static readonly Guid FundAccountId = Guid.Parse(
        "33333333-3333-3333-3333-333333333333");
    private static readonly Guid CashAccountId = Guid.Parse(
        "44444444-4444-4444-4444-444444444444");
    private static readonly Guid FundAssetId = Guid.Parse(
        "55555555-5555-5555-5555-555555555555");
    private static readonly Guid CashAssetId = Guid.Parse(
        "66666666-6666-6666-6666-666666666666");

    [Fact]
    public void Map_KeepsExactValuesIncludingTrailingZeros()
    {
        var form = CreateForm();
        form.Quantity = "1.0000000000";
        form.UnitPrice = "+100,12345678";
        form.CashConsideration = "100,1200";
        form.Costs = [Cost("0,25")];

        var result = Map(form);

        Assert.Empty(result.Errors);
        Assert.Equal(100_000_000, result.Purchase!.FundQuantity.RawE8);
        Assert.Equal(10_012_345_678, result.Purchase.ExecutedUnitPrice.RawE8);
        Assert.Equal(10_012, result.Purchase.CashConsideration.MinorUnits);
        Assert.Equal(25, Assert.Single(result.Purchase.Costs!).Amount.MinorUnits);
    }

    [Theory]
    [InlineData("0.99999999999999999999999999999")]
    [InlineData("1.00000000000000000000000000001")]
    [InlineData("0.000000001")]
    [InlineData("0")]
    [InlineData("-1")]
    public void Map_RefusesUnsupportedValuesOnTheirOwnField(string value)
    {
        var form = CreateForm();
        form.Quantity = value;
        form.UnitPrice = value;
        form.CashConsideration = value;
        form.Costs = [Cost(value)];

        var result = Map(form);

        Assert.False(result.Succeeded);
        Assert.Equal(
            [
                new FundTradeFormError("Quantity", "Fund_Validation_Quantity"),
                new FundTradeFormError("UnitPrice", "Fund_Validation_Price"),
                new FundTradeFormError("CashConsideration", "Fund_Validation_Amount"),
                new FundTradeFormError("Costs[0].Amount", "Fund_Validation_Amount")
            ],
            result.Errors);
    }

    private static FundTradeFormMappingResult Map(FundTradeForm form)
        => FundTradeFormMapper.Map(
            form,
            TransactionType.Buy,
            HouseholdId,
            Choices());

    private static FundTradeForm CreateForm()
        => new()
        {
            PortfolioId = PortfolioId.ToString("D"),
            FundAccountId = FundAccountId.ToString("D"),
            CashAccountId = CashAccountId.ToString("D"),
            FundAssetId = FundAssetId.ToString("D"),
            CashAssetId = CashAssetId.ToString("D"),
            ExecutionDate = "2026-09-15",
            Quantity = "1",
            UnitPrice = "100",
            CashConsideration = "100"
        };

    private static FundTradeCostForm Cost(string amount)
        => new()
        {
            TypeCode = "COMMISSION",
            TreatmentCode = "INCLUDED_IN_CONSIDERATION",
            Amount = amount
        };

    private static FundTradeChoices Choices()
    {
        var now = new DateTimeOffset(2026, 9, 15, 8, 0, 0, TimeSpan.Zero);
        var currency = new CurrencyNavigationItem("TRY", "Synthetic Lira", 2);

        return new FundTradeChoices(
            new HouseholdNavigationItem(
                HouseholdId,
                "Synthetic Household",
                currency,
                now),
            Page(new PortfolioNavigationItem(
                PortfolioId,
                HouseholdId,
                "SYNTHETIC_PORTFOLIO",
                "Synthetic Portfolio",
                PortfolioStatus.Active,
                now,
                null)),
            Page(Account(FundAccountId, "FUND", AccountType.Investment)),
            Page(Account(CashAccountId, "CASH", AccountType.Cash)),
            Page<InstitutionNavigationItem>(),
            Page(currency),
            Page(Asset(
                FundAssetId,
                "SYNTHETIC_FUND",
                AssetType.Fund,
                AssetUnit.FundUnit,
                LotTrackingMode.Required)),
            Page(Asset(
                CashAssetId,
                "TRY",
                AssetType.Cash,
                AssetUnit.CurrencyUnit,
                LotTrackingMode.None)));

        AssetNavigationItem Asset(
            Guid id,
            string code,
            AssetType type,
            AssetUnit unit,
            LotTrackingMode lotTracking)
            => new(
                id,
                code,
                $"Synthetic {type}",
                type,
                unit,
                "TRY",
                lotTracking,
                true,
                now);
    }

    private static AccountNavigationItem Account(
        Guid id,
        string code,
        AccountType type)
        => new(
            id,
            HouseholdId,
            null,
            code,
            $"Synthetic {code}",
            type,
            true,
            null,
            null);

    private static NavigationPage<T> Page<T>(params T[] items)
        => new(items, null);
}
