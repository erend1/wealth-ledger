using System.Net;
using WealthLedger.Api.Contracts;
using Data = WealthLedger.Api.Tests.M011ApiTestData;
using Ui = WealthLedger.Api.Tests.M011UiTestData;

namespace WealthLedger.Api.Tests;

/// <summary>
/// Reads dated valuations of the synthetic M010 history through the Ready UI.
/// </summary>
/// <remarks>
/// The history holds nothing before 2026-01-10, then cash; 1.250,00 TRY and
/// 1,25 fund units from 2026-02-20; and 250,00 TRY, the fund and 20 g of 916
/// gold from 2026-09-14.
/// </remarks>
public sealed class ValuationUiTests
{
    private const string Cash = "SYNTHETIC_CASH";
    private const string Fund = "SYNTHETIC_FUND";
    private const string BaseCashNote = "Ana para biriminde nakit; fiyat veya kur gerekmez.";
    private const string TotalLabel = "<dt>Toplam değer</dt>";

    private static readonly DateOnly FundDate = new(2026, 2, 20);

    [Fact]
    public async Task Valuation_FirstVisitAsksForADateAndDerivesNothing()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);

        var page = await Ui.GetAsync(client, "/assets/valuation");

        Assert.Contains("id=\"asOf\"", page.Raw);
        Assert.Contains("Tüm hane", page.Html);
        AssertNoResult(page);
    }

    [Fact]
    public async Task Valuation_AMissingPriceGivesAKnownSubtotalAndNoTotal()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await M010UiTestData.SeedAsync(factory, client);
        var ledger = await M010ApiTestData.ReadLedgerCountsAsync(factory);
        var audit = await M010ApiTestData.ReadAuditCountsAsync(factory);

        // Before the first posting, zero is the real and complete result.
        var empty = await ValueAsync(client, new DateOnly(2026, 1, 9));
        Assert.True(empty.HasState("COMPLETE"));
        empty.HasFact("Toplam değer", "0,00 TRY");
        Assert.Contains("açık pozisyon yok; sıfır gerçek sonuçtur.", empty.Html);

        var partial = await ValueAsync(client, FundDate);
        Assert.True(partial.HasState("PARTIAL"));
        Assert.DoesNotContain(TotalLabel, partial.Html);
        partial.HasFact("Bilinen ara toplam", "1.250,00 TRY");
        Assert.Contains("2 satırın yalnızca 1 tanesi değerlenebildi.", partial.Html);
        Assert.Contains("işlem maliyetleri ve lot primleri dahil değildir", partial.Html);

        var cash = partial.Line(Cash);
        cash.HasFact("Değer", "1.250,00 TRY");
        Assert.Contains(BaseCashNote, cash.Html);

        var fund = partial.Line(Fund);
        fund.HasFact("Miktar", "1,25 fon birimi");
        fund.HasFact("Değer", "Değerlenemedi");
        Assert.Contains("data-issue=\"PRICE_MISSING\"", fund.Raw);
        Assert.DoesNotContain(BaseCashNote, fund.Html);
        var record = $"/assets/observations/new?series=FUND_NAV:{factory.ReadySetup.FundAssetId:D}&date=2026-02-20";
        Assert.Contains($"href=\"{record}\"", Uri.UnescapeDataString(fund.Html));

        var form = await Ui.GetAsync(client, record);
        Assert.Contains("value=\"2026-02-20\"", form.Raw);

        Assert.Equal(ledger, await M010ApiTestData.ReadLedgerCountsAsync(factory));
        Assert.Equal(audit, await M010ApiTestData.ReadAuditCountsAsync(factory));
        Assert.Equal((0, 0), await Data.CountAsync(factory));
    }

    [Fact]
    public async Task Valuation_FollowsAnObservationThroughFreshnessReplacementAndWithdrawal()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await M010UiTestData.SeedAsync(factory, client);
        var observation = await Ui.RecordAsync(client, Ui.FundNav(factory), "210", new DateOnly(2026, 2, 19));

        var complete = await ValueAsync(client, FundDate);
        Assert.True(complete.HasState("COMPLETE"));
        complete.HasFact("Toplam değer", "1.512,50 TRY");
        Assert.DoesNotContain("Bilinen ara toplam", complete.Html);
        var fund = complete.Line(Fund);
        fund.HasFact("Değer", "262,50 TRY");
        fund.HasFact("Fiyat", "210 TRY / fon birimi");
        fund.HasFact("Geçerlilik tarihi", "19.02.2026");
        fund.HasFact("Geçen süre", "1 gün");
        Assert.True(fund.HasState("FRESH"));
        Assert.Contains($"href=\"{observation}\"", fund.Raw);

        // Day 7 is still fresh. Day 8 shows the quote but no amount from it.
        Assert.True((await ValueAsync(client, new DateOnly(2026, 2, 26))).HasState("COMPLETE"));
        var staleResult = await ValueAsync(client, new DateOnly(2026, 2, 27));
        staleResult.HasFact("Bilinen ara toplam", "1.250,00 TRY");
        var stale = staleResult.Line(Fund);
        Assert.True(stale.HasState("STALE"));
        Assert.Contains("data-issue=\"PRICE_STALE\"", stale.Raw);
        stale.HasFact("Değer", "Değerlenemedi");
        stale.HasFact("Fiyat", "210 TRY / fon birimi");
        stale.HasFact("Geçen süre", "8 gün");
        Assert.Contains("Kullanılan fiyat", fund.Html);
        Assert.Contains("Bulunan fiyat", stale.Html);
        Assert.DoesNotContain("Kullanılan", stale.Html);
        Assert.Contains($"href=\"{observation}\"", stale.Raw);

        var replacement = await Ui.ReplaceAsync(client, observation, "0,00000001");
        var zero = await ValueAsync(client, FundDate);
        Assert.True(zero.HasState("COMPLETE"));
        zero.HasFact("Toplam değer", "1.250,00 TRY");
        zero.Line(Fund).HasFact("Değer", "0,00 TRY");
        Assert.Contains("Hesaplanan değer gerçekten sıfır; eksik değil.", zero.Line(Fund).Html);

        await Ui.WithdrawAsync(client, replacement);
        Assert.Contains("data-issue=\"PRICE_MISSING\"", (await ValueAsync(client, FundDate)).Line(Fund).Raw);
    }

    [Fact]
    public async Task Valuation_GoldUsesTheBidAndShowsTheAsk()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await M010UiTestData.SeedAsync(factory, client);
        var fields = Ui.RecordFields(await Ui.GetAsync(client, $"{Ui.New}?series={Ui.Gold}"), "5000", M010ApiTestData.GoldDate);
        fields["Input.Ask"] = "5100";
        await Ui.SubmitAsync(client, Ui.New, fields);

        var gold = (await ValueAsync(client, M010ApiTestData.GoldDate)).Line("SYNTH_GOLD");

        gold.HasFact("Miktar", "20 gram");
        gold.HasFact("Saf altın ağırlığı", "18,32 gram saf altın");
        gold.HasFact("Değer", "91.600,00 TRY");
        gold.HasFact("Alış (değerlemede kullanıldı)", "5.000 TRY / gram saf altın");
        gold.HasFact("Satış (yalnızca bilgi)", "5.100 TRY / gram saf altın");
        gold.HasFact("Geçen süre", "Aynı gün");
    }

    [Fact]
    public async Task Valuation_AForeignEquityNeedsBothLegsAndEscapesTheirSources()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await Data.AddForeignMastersAsync(factory);
        await Ui.OpenEquityAsync(factory, client);
        var scope = $"&portfolioId={Data.SidePortfolioId:D}";

        // Nothing nonzero could be valued, so neither sum is shown.
        var missing = await ValueAsync(client, Data.Date, scope);
        Assert.True(missing.HasState("UNAVAILABLE"));
        Assert.DoesNotContain(TotalLabel, missing.Html);
        Assert.DoesNotContain("Bilinen ara toplam", missing.Html);
        Assert.Contains("Sıfırdan farklı hiçbir varlık değerlenemedi.", missing.Html);
        missing.HasFact("Kapsam", "Side Synthetic Portfolio");
        var both = missing.Line("SYNTH_EQUITY").Raw;
        Assert.InRange(
            both.IndexOf("data-issue=\"PRICE_MISSING\"", StringComparison.Ordinal),
            0,
            both.IndexOf("data-issue=\"FX_MISSING\"", StringComparison.Ordinal));

        var price = Ui.RecordFields(
            await Ui.GetAsync(client, $"{Ui.New}?series={Ui.EquityClose}"),
            "12,5");
        price["Input.SourceLabel"] = "<b>Synthetic</b> bulletin";
        await Ui.SubmitAsync(client, Ui.New, price);
        await Ui.RecordAsync(client, Ui.DollarRate, "34,5", Data.Date.AddDays(-8));

        var stale = (await ValueAsync(client, Data.Date, scope)).Line("SYNTH_EQUITY");
        Assert.True(stale.HasState("FRESH"));
        Assert.True(stale.HasState("STALE"));
        Assert.Contains("data-issue=\"FX_STALE\"", stale.Raw);
        Assert.DoesNotContain("data-issue=\"PRICE_", stale.Raw);
        stale.HasFact("Değer", "Değerlenemedi");
        stale.HasFact("Kur", "34,5 TRY / USD");
        Assert.DoesNotContain("<b>Synthetic", stale.Raw);
        Assert.Contains("<b>Synthetic</b> bulletin", stale.Html);

        await Ui.RecordAsync(client, Ui.DollarRate, "34,5");
        var complete = await ValueAsync(client, Data.Date, scope);
        complete.HasFact("Toplam değer", "4.312,50 TRY");
        complete.Line("SYNTH_EQUITY").HasFact("Fiyat", "12,5 USD / pay");
    }

    [Fact]
    public async Task Valuation_WarnsOnANegativeHistoricalQuantity()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var setup = (await M010UiTestData.SeedAsync(factory, client)).Setup;
        var date = new DateOnly(2026, 1, 5);
        await M010ApiTestData.PostAsync<RecordFundPurchaseResponse>(
            client,
            "/api/ledger/fund-purchases",
            new RecordFundPurchaseRequest(
                setup.HouseholdId,
                setup.PortfolioId,
                setup.AccountId,
                setup.FundAssetId,
                setup.CashAssetId,
                FundQuantityRawE8: Data.Unit,
                ExecutedUnitPriceRawE8: 100 * Data.Unit,
                PriceCurrencyCode: "TRY",
                CashConsiderationMinorUnits: 10_000,
                CashConsiderationCurrencyCode: "TRY",
                date,
                ExternalReference: "SYNTH-FUND-BACKDATED"));

        var page = await ValueAsync(client, date);

        page.HasFact("Bilinen ara toplam", "-100,00 TRY");
        Assert.Contains("Bazı miktarlar bu tarihte negatif.", page.Html);
        var cash = page.Line(Cash);
        cash.HasFact("Miktar", "-100 para birimi");
        cash.HasFact("Değer", "-100,00 TRY");
        Assert.Contains("data-warning", cash.Raw);
        Assert.DoesNotContain("data-warning", page.Line(Fund).Raw);
    }

    [Theory]
    [InlineData("?asOf=", HttpStatusCode.BadRequest, "asOf", "Tarih YYYY-AA-GG")]
    [InlineData("?asOf=18.09.2026", HttpStatusCode.BadRequest, "asOf", "Tarih YYYY-AA-GG")]
    [InlineData("?portfolioId=", HttpStatusCode.BadRequest, "asOf", "Tarih YYYY-AA-GG")]
    [InlineData("?asOf=2026-09-18&portfolioId=PRIVATE", HttpStatusCode.BadRequest, "portfolioId", "Listeden bir değer seçin.")]
    [InlineData("?asOf=2999-01-01", HttpStatusCode.UnprocessableEntity, "asOf", "Değerleme tarihi bugünden sonra olamaz.")]
    public async Task Valuation_RefusesABlankMalformedOrFutureDate(
        string query,
        HttpStatusCode status,
        string controlId,
        string message)
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);

        var page = await Ui.GetAsync(client, "/assets/valuation" + query, status);

        Assert.Contains($"href=\"#{controlId}\"", page.Raw);
        Assert.Contains($"id=\"{controlId}\"", page.Raw);
        Assert.Contains(message, page.Html);
        AssertNoResult(page);
    }

    [Fact]
    public async Task Valuation_RefusalsKeepTheFormAndShowNoAmount()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await M010UiTestData.SeedAsync(factory, client);
        await Ui.RecordAsync(client, Ui.FundNav(factory), "210");

        var unknown = await ValueAsync(
            client, Data.Date, $"&portfolioId={Guid.NewGuid():D}", HttpStatusCode.NotFound);
        Assert.Contains("Seçilen portföy bu hanede yok. Sıfır gösterilmedi.", unknown.Html);

        await Data.DamageAsync(
            factory,
            "DROP TRIGGER TR_MarketObservation_PreventUpdate; UPDATE MarketObservation SET PriceE8 = -1;");
        var contradictory = await ValueAsync(client, Data.Date, "", HttpStatusCode.Conflict);
        Assert.Contains("güvenilir bir değer hesaplanamadı", contradictory.Html);

        await ValuationApiTests.ContributeNewAssetsAsync(factory, count: 501);
        var tooLarge = await ValueAsync(client, Data.Date, "", HttpStatusCode.UnprocessableEntity);
        Assert.Contains("Bir portföy seçin; kısmi toplam gösterilmez.", tooLarge.Html);

        foreach (var page in new[] { unknown, contradictory, tooLarge })
        {
            Assert.Contains("id=\"asOf\"", page.Raw);
            Assert.Contains("value=\"2026-09-18\"", page.Raw);
            Assert.DoesNotContain("<dd class=\"quantity-figure\"", page.Raw);
            AssertNoResult(page);
        }
    }

    private static Task<M011Page> ValueAsync(
        HttpClient client,
        DateOnly asOf,
        string scope = "",
        HttpStatusCode expected = HttpStatusCode.OK)
        => Ui.GetAsync(client, $"/assets/valuation?asOf={asOf:yyyy-MM-dd}{scope}", expected);

    private static void AssertNoResult(M011Page page)
    {
        Assert.DoesNotContain("valuation-result-heading", page.Raw);
        Assert.DoesNotContain("data-asset=", page.Raw);
        Assert.DoesNotContain(TotalLabel, page.Html);
        Assert.DoesNotContain("PRIVATE<", page.Html);
    }
}
