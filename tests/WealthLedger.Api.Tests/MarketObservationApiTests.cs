using System.Net;
using System.Text;
using System.Text.Json;
using WealthLedger.Api.Contracts;
using WealthLedger.Infrastructure.Persistence.Rows;
using Data = WealthLedger.Api.Tests.M011ApiTestData;

namespace WealthLedger.Api.Tests;

public sealed class MarketObservationApiTests
{
    private const string RequestInvalid = "MARKET_OBSERVATION_REQUEST_INVALID";

    [Fact]
    public async Task Record_ReadsBackEveryQuoteShapeExactly()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        await Data.AddForeignMastersAsync(factory);
        var route = Data.Observations(factory);
        var ledger = await M010ApiTestData.ReadLedgerCountsAsync(factory);

        foreach (var series in new[]
                 {
                     Data.FundNav(factory),
                     Data.EquityClose,
                     Data.DollarRate,
                     Data.Gold
                 })
        {
            // Beyond 2^53, where a binary double would lose the last digits.
            var quote = Data.Quote(series, 9_007_199_254_740_993);
            var id = await Data.CreateAsync(
                client,
                route,
                Data.Record(series) with
                {
                    Quote = quote,
                    Source = new(
                        "SYN-SOURCE_1",
                        "  Synthetic <b>bulletin</b>  ",
                        "SYNTH-REF-1",
                        new DateTimeOffset(2026, 9, 18, 18, 30, 0, TimeSpan.FromHours(3)))
                });
            var item = await Data.GetAsync<MarketObservationResponse>(client, $"{route}/{id}");

            Assert.Equal(
                new MarketObservationResponse(
                    id,
                    factory.ReadySetup.HouseholdId,
                    series,
                    Data.Date,
                    "INITIAL",
                    IsCurrent: true,
                    PredecessorId: null,
                    SuccessorId: null,
                    Reason: null,
                    quote,
                    new MarketQuoteSourceResponse(
                        "SYN-SOURCE_1",
                        "Synthetic <b>bulletin</b>",
                        "SYNTH-REF-1",
                        new DateTimeOffset(2026, 9, 18, 15, 30, 0, TimeSpan.Zero)),
                    "MANUAL",
                    item.RecordedAtUtc),
                item);
            Assert.Equal(TimeSpan.Zero, item.RecordedAtUtc.Offset);
        }

        Assert.Equal((4, 4), await Data.CountAsync(factory));
        Assert.Equal(ledger, await M010ApiTestData.ReadLedgerCountsAsync(factory));
    }

    [Fact]
    public async Task Detail_HasOneStableJsonShape()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var id = await Data.ObserveAsync(factory, client, Data.Gold, 400_000_000_000);

        using var document = JsonDocument.Parse(
            await Data.GetTextAsync(client, $"{Data.Observations(factory)}/{id}"));
        var root = document.RootElement;

        Assert.Equal(
            [
                "observationId", "householdId", "series", "effectiveDate",
                "revisionKindCode", "isCurrent", "predecessorId", "successorId",
                "reason", "quote", "source", "captureMethodCode", "recordedAtUtc"
            ],
            root.EnumerateObject().Select(property => property.Name));
        Assert.Equal("2026-09-18", root.GetProperty("effectiveDate").GetString());
        Assert.Equal(
            """{"kindCode":"PHYSICAL_GOLD_BID_ASK","assetId":null,"foreignCurrencyCode":null}""",
            root.GetProperty("series").GetRawText());
        Assert.Equal(
            """{"unitCode":"FINE_GRAM","currencyCode":"TRY","priceRawE8":null,"bidRawE8":400000000000,"askRawE8":400000000001}""",
            root.GetProperty("quote").GetRawText());
        Assert.Equal(
            """{"code":"SYN-SOURCE_1","label":"Synthetic bulletin","reference":null,"observedAtUtc":null}""",
            root.GetProperty("source").GetRawText());
    }

    [Fact]
    public async Task Revisions_KeepOneChainAndReplayTheirOriginalResult()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var route = Data.Observations(factory);
        var series = Data.FundNav(factory);
        var record = Data.Record(series, 100);
        var replacement = Data.Replacement(series, 200);

        var first = await Data.CreateAsync(client, route, record, "key-record");
        var second = await Data.CreateAsync(client, Revisions(first), replacement, "key-replace");
        var third = await Data.CreateAsync(client, Revisions(second), Data.Withdrawal, "key-withdraw");
        var fourth = await Data.CreateAsync(client, Revisions(third), Data.Replacement(series, 300));

        // Every retry returns the revision it created, after later revisions.
        Assert.Equal(first, await Data.CreateAsync(client, route, record, "key-record"));
        Assert.Equal(second, await Data.CreateAsync(client, Revisions(first), replacement, "key-replace"));
        Assert.Equal(third, await Data.CreateAsync(client, Revisions(second), Data.Withdrawal, "key-withdraw"));

        var history = await Data.GetAsync<NavigationPageResponse<MarketObservationResponse>>(
            client,
            $"{route}?seriesKind=FUND_NAV&assetId={series.AssetId}");
        Assert.Null(history.NextCursor);
        Assert.Equal(
            new (Guid, string, bool, Guid?, Guid?, long?)[]
            {
                (fourth, "REPLACEMENT", true, third, null, 300),
                (third, "WITHDRAWAL", false, second, fourth, null),
                (second, "REPLACEMENT", false, first, third, 200),
                (first, "INITIAL", false, null, second, 100)
            },
            history.Items.Select(item => (
                item.ObservationId,
                item.RevisionKindCode,
                item.IsCurrent,
                item.PredecessorId,
                item.SuccessorId,
                item.Quote?.PriceRawE8)));
        Assert.Equal(
            ("Synthetic withdrawal.", null, null),
            (history.Items[1].Reason, history.Items[1].Source, history.Items[1].CaptureMethodCode));

        // A changed payload, a stale revision and an occupied slot conflict.
        foreach (var (target, body, key, code) in new (string, object, string, string)[]
                 {
                     (route, Data.Record(series, 101), "key-record", "IDEMPOTENCY_KEY_CONFLICT"),
                     (Revisions(first), Data.Withdrawal, "key-replace", "IDEMPOTENCY_KEY_CONFLICT"),
                     (Revisions(second), Data.Replacement(series, 400), "key-stale", "MARKET_OBSERVATION_REVISION_NOT_CURRENT"),
                     (Revisions(third), Data.Withdrawal, "key-stale-withdraw", "MARKET_OBSERVATION_REVISION_NOT_CURRENT"),
                     (route, record, "key-second-root", "MARKET_OBSERVATION_SLOT_OCCUPIED")
                 })
        {
            await Data.AssertRefusedAsync(
                client, target, HttpStatusCode.Conflict, code, body, key, key);
        }

        Assert.Equal((4, 4), await Data.CountAsync(factory));

        var withdrawn = await Data.CreateAsync(client, Revisions(fourth), Data.Withdrawal);
        await Data.AssertRefusedAsync(
            client,
            Revisions(withdrawn),
            HttpStatusCode.Conflict,
            "MARKET_OBSERVATION_ALREADY_WITHDRAWN",
            Data.Withdrawal);

        string Revisions(Guid id) => $"{route}/{id}/revisions";
    }

    [Fact]
    public async Task Writes_RefuseMalformedInputBeforeAnyWrite()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var route = Data.Observations(factory);
        var revisions = $"{route}/{Guid.NewGuid()}/revisions";
        const string Quote = """{"unitCode":"FINE_GRAM","currencyCode":"TRY","bidRawE8":1,"askRawE8":2}""";
        const string Source = """{"code":"SYN","label":"PRIVATE-LABEL"}""";
        string Body(
            string series = """{"kindCode":"PHYSICAL_GOLD_BID_ASK"}""",
            string date = "\"2026-09-18\"",
            string quote = Quote,
            string source = Source,
            string extra = "")
            => $$"""{"series":{{series}},"effectiveDate":{{date}},"quote":{{quote}},"source":{{source}}{{extra}}}""";

        // The template itself is well formed, so each refusal below has one cause.
        _ = await Data.CreateAsync(client, route, JsonDocument.Parse(Body()).RootElement);
        var before = await Data.CountAsync(factory);

        foreach (var body in new[]
                 {
                     "",
                     "null",
                     "[]",
                     "{}",
                     Body(extra: ""","providerSymbol":"X" """),
                     Body(series: "null"),
                     Body(series: """{"kindCode":"CRYPTO"}"""),
                     Body(series: """{"kindCode":"physical_gold_bid_ask"}"""),
                     Body(date: "\"18.09.2026\""),
                     Body(date: "\"2026-09-18T00:00:00Z\""),
                     Body(quote: "null"),
                     Body(quote: """{"unitCode":"OUNCE","currencyCode":"TRY","bidRawE8":1,"askRawE8":2}"""),
                     Body(quote: """{"unitCode":"FINE_GRAM","currencyCode":"TRY","bidRawE8":1.5,"askRawE8":2}"""),
                     Body(quote: """{"unitCode":"FINE_GRAM","currencyCode":"TRY","bidRawE8":"1","askRawE8":2}"""),
                     Body(quote: """{"unitCode":"FINE_GRAM","currencyCode":"TRY","bidRawE8":1,"askRawE8":9223372036854775808}"""),
                     Body(source: "null"),
                     Body(source: """{"code":"SYN"}"""),
                     Body(source: """{"code":"SYN","label":"PRIVATE-LABEL","observedAt":"2026-09-18"}"""),
                     Body(source: """{"code":"SYN","label":"PRIVATE-LABEL","observedAt":"2026-09-18T10:00:00"}"""),
                     Body(source: """{"code":"SYN","label":"PRIVATE-LABEL","observedAt":1789000000}""")
                 })
        {
            await Data.AssertRefusedAsync(
                client, route, HttpStatusCode.BadRequest, RequestInvalid, body, null, "PRIVATE-LABEL");
        }

        foreach (var body in new[]
                 {
                     """{"revisionKindCode":"WITHDRAWAL"}""",
                     """{"revisionKindCode":"INITIAL","reason":"PRIVATE-REASON"}""",
                     """{"revisionKindCode":"REPLACEMENT","reason":"PRIVATE-REASON"}""",
                     $$"""{"revisionKindCode":"REPLACEMENT","reason":"PRIVATE-REASON","quote":{{Quote}}}""",
                     $$"""{"revisionKindCode":"REPLACEMENT","reason":"PRIVATE-REASON","source":{{Source}}}""",
                     $$"""{"revisionKindCode":"WITHDRAWAL","reason":"PRIVATE-REASON","quote":{{Quote}}}""",
                     $$"""{"revisionKindCode":"WITHDRAWAL","reason":"PRIVATE-REASON","source":{{Source}}}"""
                 })
        {
            await Data.AssertRefusedAsync(
                client, revisions, HttpStatusCode.BadRequest, RequestInvalid, body, null, "PRIVATE");
        }

        foreach (var target in new[] { route, revisions })
        {
            await Data.AssertRefusedAsync(
                client, $"{target}?dryRun=true", HttpStatusCode.BadRequest, RequestInvalid, Body());
            await Data.AssertRefusedAsync(
                client,
                target,
                HttpStatusCode.RequestEntityTooLarge,
                RequestInvalid,
                Body(extra: new string(' ', 64 * 1024)));
            await Data.AssertRefusedAsync(
                client, target, HttpStatusCode.BadRequest, "IDEMPOTENCY_KEY_INVALID", Body(), new string('k', 257));

            using var form = new StringContent(Body(), Encoding.UTF8, "text/plain");
            using var notJson = await Data.SendAsync(client, target, form, Data.Key());
            await M010ApiTestData.AssertProblemAsync(
                notJson, HttpStatusCode.UnsupportedMediaType, RequestInvalid);

            using var json = new StringContent(Body(), Encoding.UTF8, "application/json");
            using var noKey = await Data.SendAsync(client, target, json);
            await M010ApiTestData.AssertProblemAsync(
                noKey, HttpStatusCode.BadRequest, "IDEMPOTENCY_KEY_REQUIRED");
        }

        Assert.Equal(before, await Data.CountAsync(factory));
    }

    [Fact]
    public async Task Writes_ReportEachObservationRuleUnderItsOwnCode()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        await Data.AddForeignMastersAsync(factory);
        var route = Data.Observations(factory);
        var fund = Data.FundNav(factory);
        var id = await Data.ObserveAsync(factory, client, fund, 100, Data.Date.AddDays(-1));
        var valid = Data.Record(fund);
        var before = await Data.CountAsync(factory);

        foreach (var (body, status, code) in new (RecordMarketObservationRequest, HttpStatusCode, string)[]
                 {
                     (valid with { Series = new("FUND_NAV") }, HttpStatusCode.UnprocessableEntity, "SERIES_INVALID"),
                     (valid with { Series = new("FUND_NAV", Guid.Empty) }, HttpStatusCode.UnprocessableEntity, "SERIES_INVALID"),
                     (valid with { Series = new("FX_RATE", ForeignCurrencyCode: "DOLLAR") }, HttpStatusCode.UnprocessableEntity, "SERIES_INVALID"),
                     (valid with { Series = new("FUND_NAV", Guid.NewGuid()) }, HttpStatusCode.NotFound, "SERIES_NOT_FOUND"),
                     (valid with { Series = new("FUND_NAV", Data.EquityAssetId) }, HttpStatusCode.UnprocessableEntity, "SERIES_UNSUPPORTED"),
                     (Data.Record(new("FX_RATE", ForeignCurrencyCode: "TRY")), HttpStatusCode.UnprocessableEntity, "SERIES_UNSUPPORTED"),
                     (Data.Record(new("FX_RATE", ForeignCurrencyCode: "EUR")), HttpStatusCode.NotFound, "SERIES_NOT_FOUND"),
                     (valid with { Quote = new("SHARE", "TRY", 1) }, HttpStatusCode.UnprocessableEntity, "QUOTE_INVALID"),
                     (valid with { Quote = new("FUND_UNIT", "USD", 1) }, HttpStatusCode.UnprocessableEntity, "QUOTE_INVALID"),
                     (valid with { Quote = new("FUND_UNIT", "TRY", 0) }, HttpStatusCode.UnprocessableEntity, "QUOTE_INVALID"),
                     (Data.Record(Data.Gold) with { Quote = new("FINE_GRAM", "TRY", BidRawE8: 2, AskRawE8: 1) }, HttpStatusCode.UnprocessableEntity, "QUOTE_INVALID"),
                     (Data.Record(Data.DollarRate) with { Quote = new("FOREIGN_CURRENCY_UNIT", "USD", 1) }, HttpStatusCode.UnprocessableEntity, "QUOTE_INVALID"),
                     (valid with { Source = new("lowercase", "Synthetic") }, HttpStatusCode.UnprocessableEntity, "SOURCE_INVALID"),
                     (valid with { Source = new("SYN", new string('x', 121)) }, HttpStatusCode.UnprocessableEntity, "SOURCE_INVALID"),
                     (valid with { EffectiveDate = new(2999, 1, 1) }, HttpStatusCode.UnprocessableEntity, "EFFECTIVE_DATE_IN_FUTURE"),
                     (valid with { Source = Data.Source() with { ObservedAt = DateTimeOffset.UtcNow.AddHours(1) } }, HttpStatusCode.UnprocessableEntity, "SOURCE_INSTANT_IN_FUTURE")
                 })
        {
            await Data.AssertRefusedAsync(
                client, route, status, $"MARKET_OBSERVATION_{code}", body);
        }

        await Data.AssertRefusedAsync(
            client,
            $"{route}/{id}/revisions",
            HttpStatusCode.UnprocessableEntity,
            "MARKET_OBSERVATION_REASON_INVALID",
            Data.Withdrawal with { Reason = " " });

        Assert.Equal(before, await Data.CountAsync(factory));
    }

    [Fact]
    public async Task History_PagesByFiftyWithACursorBoundToItsSeries()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        await Data.AddForeignMastersAsync(factory);
        var fund = $"{Data.Observations(factory)}?seriesKind=FUND_NAV&assetId={factory.ReadySetup.FundAssetId}";

        for (var day = 0; day < 52; day++)
        {
            await Data.ObserveAsync(
                factory, client, Data.FundNav(factory), day + 1, Data.Date.AddDays(-day));
        }

        await Data.ObserveAsync(factory, client, Data.DollarRate, 1);

        var first = await PageAsync(fund);
        var cursor = Uri.EscapeDataString(Assert.IsType<string>(first.NextCursor));
        var second = await PageAsync($"{fund}&cursor={cursor}");

        Assert.Equal((50, 2), (first.Items.Count, second.Items.Count));
        Assert.Null(second.NextCursor);
        Assert.Equal(
            Enumerable.Range(0, 52).Select(day => Data.Date.AddDays(-day)),
            first.Items.Concat(second.Items).Select(item => item.EffectiveDate));

        var rate = $"{Data.Observations(factory)}?seriesKind=FX_RATE&foreignCurrencyCode=USD";
        Assert.Single((await PageAsync(rate)).Items);

        foreach (var (route, code) in new[]
                 {
                     ($"{rate}&cursor={cursor}", "MARKET_OBSERVATION_CURSOR_SCOPE_MISMATCH"),
                     ($"{fund}&cursor=PRIVATE-CURSOR", "MARKET_OBSERVATION_CURSOR_INVALID"),
                     ($"{fund}&cursor=", "MARKET_OBSERVATION_CURSOR_INVALID"),
                     ($"{fund}&cursor={cursor}&cursor={cursor}", "MARKET_OBSERVATION_CURSOR_INVALID"),
                     ($"{fund}&pageSize=50", RequestInvalid),
                     ($"{fund}&asOf=2026-09-18", RequestInvalid),
                     ($"{fund}&seriesKind=FUND_NAV", RequestInvalid),
                     (Data.Observations(factory), RequestInvalid),
                     ($"{Data.Observations(factory)}?seriesKind=fund_nav", RequestInvalid),
                     ($"{Data.Observations(factory)}?seriesKind=FUND_NAV&assetId=PRIVATE", RequestInvalid)
                 })
        {
            await Data.AssertRefusedAsync(
                client, route, HttpStatusCode.BadRequest, code, null, null, "PRIVATE");
        }

        // A well-formed filter must still name one exact series.
        foreach (var (filter, status, code) in new[]
                 {
                     ("seriesKind=FUND_NAV", HttpStatusCode.UnprocessableEntity, "MARKET_OBSERVATION_SERIES_INVALID"),
                     ("seriesKind=PHYSICAL_GOLD_BID_ASK&foreignCurrencyCode=USD", HttpStatusCode.UnprocessableEntity, "MARKET_OBSERVATION_SERIES_INVALID"),
                     ($"seriesKind=FUND_NAV&assetId={Guid.NewGuid()}", HttpStatusCode.NotFound, "MARKET_OBSERVATION_SERIES_NOT_FOUND")
                 })
        {
            await Data.AssertRefusedAsync(
                client, $"{Data.Observations(factory)}?{filter}", status, code);
        }

        Task<NavigationPageResponse<MarketObservationResponse>> PageAsync(string route)
            => Data.GetAsync<NavigationPageResponse<MarketObservationResponse>>(client, route);
    }

    [Fact]
    public async Task AnotherHousehold_SeesAnUnknownObservation()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        await using (var context = factory.CreateDbContext())
        {
            context.Households.Add(new HouseholdRow
            {
                Id = M010ApiTestData.OtherHouseholdId,
                Name = "Other Synthetic Household",
                BaseCurrencyCode = "TRY",
                CreatedAtUtc = DateTime.UtcNow
            });
            await context.SaveChangesAsync();
        }

        var id = await Data.ObserveAsync(factory, client, Data.Gold, 100);
        var other = $"/api/households/{M010ApiTestData.OtherHouseholdId}/market-observations";
        var empty = await Data.GetAsync<NavigationPageResponse<MarketObservationResponse>>(
            client, $"{other}?seriesKind=PHYSICAL_GOLD_BID_ASK");
        Assert.Empty(empty.Items);

        foreach (var body in new object?[] { null, Data.Withdrawal, Data.Replacement(Data.Gold, 1) })
        {
            var suffix = body is null ? "" : "/revisions";
            var foreign = await RefuseAsync($"{other}/{id}{suffix}", body);
            var unknown = await RefuseAsync($"{Data.Observations(factory)}/{Guid.NewGuid()}{suffix}", body);
            Assert.Equal(unknown, foreign);
        }

        var missing = $"/api/households/{Guid.NewGuid()}/market-observations";
        await Data.AssertRefusedAsync(
            client, $"{missing}?seriesKind=PHYSICAL_GOLD_BID_ASK", HttpStatusCode.NotFound, "MARKET_OBSERVATION_HOUSEHOLD_NOT_FOUND");
        await Data.AssertRefusedAsync(
            client, missing, HttpStatusCode.NotFound, "MARKET_OBSERVATION_HOUSEHOLD_NOT_FOUND", Data.Record(Data.Gold));
        await Data.AssertRefusedAsync(
            client, $"{Data.Observations(factory)}/{Guid.Empty}", HttpStatusCode.BadRequest, RequestInvalid);
        Assert.Equal((1, 1), await Data.CountAsync(factory));

        // The trace identity differs per request; everything else must not.
        async Task<(string?, string?, string?)> RefuseAsync(string route, object? body)
        {
            using var problem = JsonDocument.Parse(
                await Data.AssertRefusedAsync(
                    client, route, HttpStatusCode.NotFound, "MARKET_OBSERVATION_NOT_FOUND", body, null, id.ToString()));
            var root = problem.RootElement;

            return (
                root.GetProperty("title").GetString(),
                root.GetProperty("detail").GetString(),
                root.GetProperty("code").GetString());
        }
    }

    [Theory]
    [InlineData("DROP TABLE MarketObservationCommandReceipt; DROP TABLE MarketObservation;")]
    [InlineData(
        """
        DROP TRIGGER TR_MarketObservation_PreventUpdate;
        UPDATE MarketObservation SET RevisionKindCode = 'PRIVATE_CODE';
        DROP TRIGGER TR_MarketObservationCommandReceipt_PreventUpdate;
        UPDATE MarketObservationCommandReceipt SET FingerprintVersion = 99;
        """)]
    [InlineData(
        """
        DROP TRIGGER TR_MarketObservation_PreventUpdate;
        UPDATE MarketObservation SET BidE8 = -1;
        DROP TABLE MarketObservationCommandReceipt;
        """)]
    public async Task UnreadableStorage_IsOneSanitizedOperationalCode(string damage)
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var route = Data.Observations(factory);
        var record = Data.Record(Data.Gold);
        var id = await Data.CreateAsync(client, route, record, "key-before-damage");
        await Data.DamageAsync(factory, damage);

        foreach (var (target, body) in new (string, object?)[]
                 {
                     ($"{route}/{id}", null),
                     ($"{route}?seriesKind=PHYSICAL_GOLD_BID_ASK", null),
                     (route, record),
                     ($"{route}/{id}/revisions", Data.Withdrawal)
                 })
        {
            await Data.AssertRefusedAsync(
                client,
                target,
                HttpStatusCode.Conflict,
                "MARKET_OBSERVATION_DATA_UNAVAILABLE",
                body,
                "key-before-damage",
                "PRIVATE_CODE", "no such table", "MarketObservation");
        }

        Data.AssertNoStorageInternalsLogged(factory);

        Assert.Contains(
            factory.Logs.Messages,
            line => line.Contains(
                "M011 request completed for route /api/households/{householdId:guid}/market-observations with outcome FAILED, status 409, code MARKET_OBSERVATION_DATA_UNAVAILABLE",
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task MalformedStoredCurrency_IsNotBlamedOnTheRequest()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var route = Data.Observations(factory);
        await Data.DamageAsync(
            factory,
            "UPDATE Currency SET Code = 'T1Y'; UPDATE Household SET BaseCurrencyCode = 'T1Y';");

        foreach (var (target, body) in new (string, object?)[]
                 {
                     ($"{route}?seriesKind=PHYSICAL_GOLD_BID_ASK", null),
                     (route, Data.Record(Data.Gold))
                 })
        {
            await Data.AssertRefusedAsync(
                client,
                target,
                HttpStatusCode.Conflict,
                "MARKET_OBSERVATION_DATA_UNAVAILABLE",
                body,
                null,
                "T1Y");
        }

        Assert.Equal((0, 0), await Data.CountAsync(factory));
        Assert.Equal(
            2,
            factory.Logs.Messages.Count(
                line => line.Contains(
                    "/market-observations with outcome FAILED, status 409, code MARKET_OBSERVATION_DATA_UNAVAILABLE",
                    StringComparison.Ordinal)));
        Data.AssertNoStorageInternalsLogged(factory);
    }

    [Theory]
    [InlineData((int)ApiTestStartupMode.StorageUninitialized)]
    [InlineData((int)ApiTestStartupMode.WorkspaceUninitialized)]
    [InlineData((int)ApiTestStartupMode.InitialBackupRequired)]
    [InlineData((int)ApiTestStartupMode.Blocked)]
    public async Task M011Routes_AreMappedOnlyInReadyMode(int modeValue)
    {
        using var factory = new WealthLedgerApiFactory((ApiTestStartupMode)modeValue);
        using var client = factory.CreateClient();
        var household = $"/api/households/{Guid.NewGuid()}";

        foreach (var route in new[]
                 {
                     $"{household}/market-observations?seriesKind=PHYSICAL_GOLD_BID_ASK",
                     $"{household}/market-observations/{Guid.NewGuid()}",
                     $"{household}/valuations?asOf=2026-09-18"
                 })
        {
            using var response = await client.GetAsync(route);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.NotEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        foreach (var (route, body) in new (string, object)[]
                 {
                     ($"{household}/market-observations", Data.Record(Data.Gold)),
                     ($"{household}/market-observations/{Guid.NewGuid()}/revisions", Data.Withdrawal)
                 })
        {
            using var response = await M010ApiTestData.SendJsonAsync(client, route, body, Data.Key());
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.NotEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }
}
