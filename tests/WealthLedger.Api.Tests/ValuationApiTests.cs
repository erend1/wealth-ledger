using System.Net;
using System.Text.Json;
using WealthLedger.Api.Contracts;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.Ledger;
using WealthLedger.Domain.ValueObjects;
using WealthLedger.Infrastructure.Persistence;
using WealthLedger.Infrastructure.Persistence.Rows;
using Data = WealthLedger.Api.Tests.M011ApiTestData;

namespace WealthLedger.Api.Tests;

public sealed class ValuationApiTests
{
    private const long Unit = Data.Unit;
    private const string RequestInvalid = "VALUATION_REQUEST_INVALID";

    // One day after the observations, so an age is never zero by accident.
    private static readonly DateOnly AsOf = Data.Date.AddDays(1);

    [Fact]
    public async Task CompleteValuation_MapsEveryLineAndItsObservations()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var history = await SeedAsync(factory, client);
        var fundQuote = await Data.ObserveAsync(factory, client, Data.FundNav(factory), 210 * Unit);
        var goldQuote = await Data.ObserveAsync(factory, client, Data.Gold, 4_000 * Unit);
        var rate = await Data.ObserveAsync(factory, client, Data.DollarRate, 34_50000000);
        var ledger = await M010ApiTestData.ReadLedgerCountsAsync(factory);
        var before = await Data.CountAsync(factory);

        var text = await Data.GetTextAsync(client, Data.Valuations(factory, AsOf));
        var result = JsonSerializer.Deserialize<DatedValuationResponse>(text, JsonSerializerOptions.Web)!;

        Assert.Equal(
            (history.Setup.HouseholdId, null, AsOf, "TRY", 2),
            (result.HouseholdId, result.PortfolioId, result.AsOf, result.BaseCurrencyCode, result.BaseCurrencyMinorUnitDigits));
        Assert.Equal(
            ("SIGNED_REFERENCE_MARK_V1", "CALENDAR_DAYS_7_V1", 7, TimeSpan.Zero),
            (result.MethodCode, result.FreshnessPolicyCode, result.MaximumFreshAgeDays, result.DerivedAtUtc.Offset));
        Assert.Equal(
            ("COMPLETE", 7_724_250L, null),
            (result.CompletenessCode, result.TotalMinorUnits, result.KnownSubtotalMinorUnits));
        Assert.Equal(
            new (string, string, string, long, string?, long?, Guid?, Guid?)[]
            {
                ("SYNTHETIC_CASH", "CASH", "CURRENCY_UNIT", 250 * Unit, null, 25_000, null, null),
                ("SYNTHETIC_FUND", "FUND", "FUND_UNIT", 125_000_000, null, 26_250, fundQuote, null),
                ("SYNTH_GOLD", "PHYSICAL_GOLD", "GROSS_GRAM", 20 * Unit, "18.32", 7_328_000, goldQuote, null),
                ("SYNTH_USD", "CURRENCY", "CURRENCY_UNIT", 100 * Unit, null, 345_000, null, rate)
            },
            result.Lines.Select(line => (
                line.AssetCode,
                line.AssetTypeCode,
                line.AssetBaseUnitCode,
                line.QuantityRawE8,
                line.FineWeightGramsExact,
                line.AmountMinorUnits,
                line.Price?.ObservationId,
                line.Fx?.ObservationId)));
        Assert.All(result.Lines, line => Assert.Empty(line.IssueCodes.Concat(line.WarningCodes)));

        // The retained ask, the provenance and the age come with the quote.
        var gold = result.Lines[2].Price!;
        Assert.Equal(
            new ValuationObservationResponse(
                goldQuote,
                Data.Gold,
                Data.Date,
                AgeDays: 1,
                "FRESH",
                Data.Quote(Data.Gold, 4_000 * Unit),
                new MarketQuoteSourceResponse("SYN-SOURCE_1", "Synthetic bulletin", null, null)),
            gold);

        using var document = JsonDocument.Parse(text);
        Assert.Equal(
            [
                "householdId", "portfolioId", "asOf", "baseCurrencyCode",
                "baseCurrencyMinorUnitDigits", "derivedAtUtc", "methodCode",
                "freshnessPolicyCode", "maximumFreshAgeDays", "completenessCode",
                "totalMinorUnits", "knownSubtotalMinorUnits", "lines"
            ],
            document.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal(
            [
                "assetId", "assetCode", "assetName", "assetTypeCode",
                "assetBaseUnitCode", "assetBaseCurrencyCode", "assetIsActive",
                "quantityRawE8", "fineWeightGramsExact", "amountMinorUnits",
                "price", "fx", "issueCodes", "warningCodes"
            ],
            document.RootElement.GetProperty("lines")[0].EnumerateObject().Select(property => property.Name));

        // One portfolio of the household, and a read that wrote nothing.
        var side = await ValueAsync(factory, client, AsOf, Data.SidePortfolioId);
        Assert.Equal(
            (Data.SidePortfolioId, "COMPLETE", 345_000L),
            (side.PortfolioId, side.CompletenessCode, side.TotalMinorUnits));
        Assert.Equal(ledger, await M010ApiTestData.ReadLedgerCountsAsync(factory));
        Assert.Equal(before, await Data.CountAsync(factory));
    }

    [Fact]
    public async Task IncompleteValuations_NameEachReasonAndNeverShowATotal()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        await SeedAsync(factory, client);
        var stale = await Data.ObserveAsync(
            factory, client, Data.Gold, 4_000 * Unit, AsOf.AddDays(-8));
        await Data.ObserveAsync(
            factory, client, Data.FundNav(factory), 210 * Unit, AsOf.AddDays(-7));

        var partial = await ValueAsync(factory, client, AsOf);
        Assert.Equal(
            ("PARTIAL", null, 51_250L),
            (partial.CompletenessCode, partial.TotalMinorUnits, partial.KnownSubtotalMinorUnits));
        Assert.Equal(
            new (string, long?, string, int?, string?)[]
            {
                ("SYNTHETIC_CASH", 25_000, "", null, null),
                ("SYNTHETIC_FUND", 26_250, "", 7, "FRESH"),
                ("SYNTH_GOLD", null, "PRICE_STALE", 8, "STALE"),
                ("SYNTH_USD", null, "FX_MISSING", null, null)
            },
            partial.Lines.Select(line => (
                line.AssetCode,
                line.AmountMinorUnits,
                string.Join(',', line.IssueCodes),
                line.Price?.AgeDays,
                line.Price?.FreshnessCode)));
        Assert.Equal(stale, partial.Lines[2].Price?.ObservationId);

        var unavailable = await ValueAsync(factory, client, AsOf, Data.SidePortfolioId);
        Assert.Equal(
            ("UNAVAILABLE", null, null),
            (unavailable.CompletenessCode, unavailable.TotalMinorUnits, unavailable.KnownSubtotalMinorUnits));
        Assert.Equal(100 * Unit, Assert.Single(unavailable.Lines).QuantityRawE8);

        // Before the first posting the scope is valid and worth a genuine zero.
        var empty = await ValueAsync(factory, client, new DateOnly(2025, 12, 31));
        Assert.Equal(
            ("COMPLETE", 0L, null, 0),
            (empty.CompletenessCode, empty.TotalMinorUnits, empty.KnownSubtotalMinorUnits, empty.Lines.Count));
    }

    [Fact]
    public async Task NegativeHolding_KeepsItsSignAndWarning()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var setup = factory.ReadySetup;

        // The purchase spends 250.00 TRY that no recorded contribution funded.
        await M010ApiTestData.PostAsync<RecordFundPurchaseResponse>(
            client,
            "/api/ledger/fund-purchases",
            new RecordFundPurchaseRequest(
                setup.HouseholdId,
                setup.PortfolioId,
                setup.AccountId,
                setup.FundAssetId,
                setup.CashAssetId,
                FundQuantityRawE8: 125_000_000,
                ExecutedUnitPriceRawE8: 200 * Unit,
                PriceCurrencyCode: "TRY",
                CashConsiderationMinorUnits: 25_000,
                CashConsiderationCurrencyCode: "TRY",
                M010ApiTestData.FundDate,
                ExternalReference: "SYNTH-FUND-001",
                Note: "Synthetic unfunded purchase."));
        await Data.ObserveAsync(factory, client, Data.FundNav(factory), 210 * Unit);

        var result = await ValueAsync(factory, client, AsOf);

        Assert.Equal(("COMPLETE", 1_250L), (result.CompletenessCode, result.TotalMinorUnits));
        Assert.Equal(
            new (string, long, long?, string)[]
            {
                ("SYNTHETIC_CASH", -250 * Unit, -25_000, "NEGATIVE_QUANTITY"),
                ("SYNTHETIC_FUND", 125_000_000, 26_250, "")
            },
            result.Lines.Select(line => (
                line.AssetCode,
                line.QuantityRawE8,
                line.AmountMinorUnits,
                string.Join(',', line.WarningCodes))));
    }

    [Fact]
    public async Task InvalidRequestsAndUnknownScopes_AreSanitizedRefusals()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var history = await M010ApiTestData.SeedAsync(factory, client);
        var route = $"{history.HouseholdRoute}/valuations";

        foreach (var query in new[]
                 {
                     "",
                     "?asOf=",
                     "?asOf=PRIVATE",
                     "?asOf=2026-9-18",
                     "?asOf=2026-09-18T00:00:00Z",
                     "?asOf=2026-09-18&asOf=2026-09-18",
                     "?asOf=2026-09-18&portfolioId=PRIVATE",
                     $"?asOf=2026-09-18&portfolioId={Guid.Empty}",
                     "?asOf=2026-09-18&cursor=PRIVATE",
                     "?asOf=2026-09-18&pageSize=50",
                     "?asOf=2026-09-18&currency=USD"
                 })
        {
            await Data.AssertRefusedAsync(
                client, route + query, HttpStatusCode.BadRequest, RequestInvalid, null, null, "PRIVATE");
        }

        await Data.AssertRefusedAsync(
            client,
            $"/api/households/{Guid.Empty}/valuations?asOf=2026-09-18",
            HttpStatusCode.BadRequest,
            RequestInvalid);
        await Data.AssertRefusedAsync(
            client, $"{route}?asOf=2999-01-01", HttpStatusCode.UnprocessableEntity, "VALUATION_DATE_IN_FUTURE");

        foreach (var scope in new[]
                 {
                     $"{route}?asOf=2026-09-18&portfolioId={history.OtherPortfolioId}",
                     $"{route}?asOf=2026-09-18&portfolioId={Guid.NewGuid()}",
                     $"/api/households/{Guid.NewGuid()}/valuations?asOf=2026-09-18"
                 })
        {
            var body = await Data.AssertRefusedAsync(
                client, scope, HttpStatusCode.NotFound, "VALUATION_SCOPE_NOT_FOUND");
            Assert.Contains("The requested valuation scope does not exist.", body);
        }
    }

    [Fact]
    public async Task FiveHundredLines_AreReturnedAndOneMoreIsRefusedWithoutATotal()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        await ContributeNewAssetsAsync(factory, count: 500);

        var largest = await ValueAsync(factory, client, AsOf);
        Assert.Equal((500, "COMPLETE", 50_000L), (largest.Lines.Count, largest.CompletenessCode, largest.TotalMinorUnits));

        await ContributeNewAssetsAsync(factory, count: 1);
        var body = await Data.AssertRefusedAsync(
            client,
            Data.Valuations(factory, AsOf),
            HttpStatusCode.UnprocessableEntity,
            "VALUATION_SCOPE_TOO_LARGE");
        AssertNoResult(body);
    }

    [Theory]
    [InlineData("UPDATE Asset SET BaseUnitCode = 'PRIVATE_CODE';", "VALUATION_DATA_UNAVAILABLE")]
    [InlineData("DROP TABLE MarketObservationCommandReceipt; DROP TABLE MarketObservation;", "VALUATION_DATA_UNAVAILABLE")]
    [InlineData(
        "DROP TRIGGER TR_MarketObservation_PreventUpdate; UPDATE MarketObservation SET PriceE8 = -1;",
        "VALUATION_INPUT_INCONSISTENT")]
    [InlineData(
        "UPDATE Currency SET Code = 'T1Y'; UPDATE Household SET BaseCurrencyCode = 'T1Y';",
        "VALUATION_INPUT_INCONSISTENT")]
    [InlineData("UPDATE Asset SET BaseCurrencyCode = 'T1Y';", "VALUATION_INPUT_INCONSISTENT")]
    public async Task UntrustworthyInputs_GiveAnOperationalCodeAndNoResult(
        string damage,
        string code)
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        await M010ApiTestData.SeedAsync(factory, client);
        await Data.ObserveAsync(factory, client, Data.FundNav(factory), Unit);
        await Data.DamageAsync(factory, damage);

        AssertNoResult(
            await Data.AssertRefusedAsync(
                client,
                Data.Valuations(factory, AsOf),
                HttpStatusCode.Conflict,
                code,
                null,
                null,
                "PRIVATE_CODE", "T1Y", "no such table", "MarketObservation"));
        AssertLoggedAsFailed(factory, code);
        Data.AssertNoStorageInternalsLogged(factory);
    }

    [Fact]
    public async Task Overflow_GivesAnOperationalCodeAndNoResult()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        await Data.AddForeignMastersAsync(factory);
        await OpenDollarsAsync(factory, client, 1_000_000_000 * Unit);
        await Data.ObserveAsync(factory, client, Data.DollarRate, long.MaxValue);

        AssertNoResult(
            await Data.AssertRefusedAsync(
                client,
                Data.Valuations(factory, AsOf),
                HttpStatusCode.Conflict,
                "VALUATION_ARITHMETIC_OVERFLOW"));
        AssertLoggedAsFailed(factory, "VALUATION_ARITHMETIC_OVERFLOW");
    }

    // Cash 250.00 TRY, 1.25 fund units and 20 g of 916 gold in the core
    // portfolio, and 100 USD in the side portfolio.
    private static async Task<M010ApiHistory> SeedAsync(
        WealthLedgerApiFactory factory,
        HttpClient client)
    {
        var history = await M010ApiTestData.SeedAsync(factory, client);
        await M010ApiTestData.SeedGoldAsync(factory, client);
        await Data.AddForeignMastersAsync(factory);
        await OpenDollarsAsync(factory, client, 100 * Unit);

        return history;
    }

    internal static Task OpenDollarsAsync(
        WealthLedgerApiFactory factory,
        HttpClient client,
        long quantityRawE8)
        => M010ApiTestData.PostAsync<JsonElement>(
            client,
            "/api/ledger/opening-balances",
            new OpeningBalanceRequest(
                factory.ReadySetup.HouseholdId,
                Data.SidePortfolioId,
                factory.ReadySetup.AccountId,
                Data.DollarAssetId,
                new DateOnly(2026, 1, 5),
                quantityRawE8,
                "SYNTH-USD-OPENING",
                "Synthetic dollar opening.",
                Lots: []));

    private static Task<DatedValuationResponse> ValueAsync(
        WealthLedgerApiFactory factory,
        HttpClient client,
        DateOnly asOf,
        Guid? portfolioId = null)
        => Data.GetAsync<DatedValuationResponse>(
            client,
            Data.Valuations(factory, asOf)
            + (portfolioId is null ? "" : $"&portfolioId={portfolioId}"));

    // One lira of each new asset, contributed in one transaction.
    internal static async Task ContributeNewAssetsAsync(
        WealthLedgerApiFactory factory,
        int count)
    {
        var setup = factory.ReadySetup;
        var now = DateTimeOffset.UtcNow;
        var transaction = LedgerTransaction.CreateDraft(
            Guid.NewGuid(),
            setup.HouseholdId,
            TransactionType.Contribution,
            now,
            executionDate: Data.Date);
        await using var context = factory.CreateDbContext();

        for (var index = 0; index < count; index++)
        {
            var assetId = Guid.NewGuid();
            context.Assets.Add(new AssetRow
            {
                Id = assetId,
                Code = $"SYNTH_{assetId:N}",
                Name = "Synthetic currency",
                Type = AssetType.Currency,
                BaseUnit = AssetUnit.CurrencyUnit,
                BaseCurrencyCode = "TRY",
                LotTrackingMode = LotTrackingMode.None,
                IsActive = true,
                CreatedAtUtc = now.UtcDateTime
            });
            transaction.AddEntry(
                setup.PortfolioId,
                setup.AccountId,
                assetId,
                QuantityDelta.FromRaw(Unit),
                EntryRole.Principal);
        }

        await context.SaveChangesAsync();
        transaction.AttachCashFlowDetail(CashFlowCategory.Other, setup.HouseholdMemberId);
        transaction.Post(now);
        await new EfCoreLedgerPostingStore(context)
            .SavePostedTransactionAsync(transaction, []);
    }

    // Only the problem itself: no total, subtotal, line or other result.
    private static void AssertNoResult(string body)
    {
        using var problem = JsonDocument.Parse(body);

        Assert.Equal(
            ["code", "detail", "status", "title", "traceId", "type"],
            problem.RootElement.EnumerateObject()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));
    }

    private static void AssertLoggedAsFailed(WealthLedgerApiFactory factory, string code)
        => Assert.Contains(
            factory.Logs.Messages,
            line => line.Contains(
                $"M011 request completed for route /api/households/{{householdId:guid}}/valuations with outcome FAILED, status 409, code {code}",
                StringComparison.Ordinal));
}
