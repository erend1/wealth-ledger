using System.Net;
using WealthLedger.Api.Contracts;
using Data = WealthLedger.Api.Tests.M011ApiTestData;

namespace WealthLedger.Api.Tests;

public sealed class M011ApiLoggingTests
{
    [Fact]
    public async Task M011Routes_LogOnlyRouteTemplatesOutcomesCountsAndDurations()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var history = await M010ApiTestData.SeedAsync(factory, client);
        await Data.AddForeignMastersAsync(factory);
        var route = Data.Observations(factory);
        var fund = Data.FundNav(factory);
        var list = $"{route}?seriesKind=FUND_NAV&assetId={fund.AssetId}";

        var first = await Data.CreateAsync(
            client,
            route,
            Data.Record(fund, 21_012_345_678) with
            {
                Source = new("SYN-SOURCE_1", "Synthetic bulletin", "SYNTH-SOURCE-REF")
            },
            "m011-log-record-key");
        var second = await Data.CreateAsync(
            client, $"{route}/{first}/revisions", Data.Replacement(fund, 22_012_345_678), "m011-log-revise-key");
        await Data.GetTextAsync(client, $"{route}/{second}");
        await Data.GetTextAsync(client, list);
        var valuation = await Data.GetAsync<DatedValuationResponse>(client, Data.Valuations(factory, Data.Date));
        Assert.Equal(27_515L, valuation.Lines[1].AmountMinorUnits);

        await Data.AssertRefusedAsync(
            client,
            route,
            HttpStatusCode.Conflict,
            "IDEMPOTENCY_KEY_CONFLICT",
            Data.Record(fund, 33_012_345_678),
            "m011-log-record-key");
        await Data.AssertRefusedAsync(
            client,
            $"{route}/{first}/revisions",
            HttpStatusCode.Conflict,
            "MARKET_OBSERVATION_REVISION_NOT_CURRENT",
            Data.Withdrawal,
            "m011-log-stale-key");
        var unknown = Guid.NewGuid();
        await Data.AssertRefusedAsync(
            client, $"{route}/{unknown}", HttpStatusCode.NotFound, "MARKET_OBSERVATION_NOT_FOUND");
        await Data.AssertRefusedAsync(
            client, $"{list}&cursor=PRIVATE-CURSOR", HttpStatusCode.BadRequest, "MARKET_OBSERVATION_CURSOR_INVALID");
        await Data.AssertRefusedAsync(
            client,
            $"{Data.Valuations(factory, Data.Date)}&portfolioId={history.OtherPortfolioId}",
            HttpStatusCode.NotFound,
            "VALUATION_SCOPE_NOT_FOUND");

        var logs = string.Join(Environment.NewLine, factory.Logs.Messages);

        foreach (var expected in new[]
                 {
                     "/market-observations with outcome SUCCESS, status 201, code NONE, item count 1,",
                     "/market-observations with outcome SUCCESS, status 200, code NONE, item count 2,",
                     "/market-observations with outcome REJECTED, status 409, code IDEMPOTENCY_KEY_CONFLICT,",
                     "/market-observations with outcome REJECTED, status 400, code MARKET_OBSERVATION_CURSOR_INVALID,",
                     "/market-observations/{observationId:guid} with outcome SUCCESS, status 200, code NONE, item count 1,",
                     "/market-observations/{observationId:guid} with outcome REJECTED, status 404, code MARKET_OBSERVATION_NOT_FOUND,",
                     "/market-observations/{observationId:guid}/revisions with outcome SUCCESS, status 201, code NONE, item count 1,",
                     "/market-observations/{observationId:guid}/revisions with outcome REJECTED, status 409, code MARKET_OBSERVATION_REVISION_NOT_CURRENT,",
                     "/valuations with outcome SUCCESS, status 200, code NONE, item count 2,",
                     "/valuations with outcome REJECTED, status 404, code VALUATION_SCOPE_NOT_FOUND,"
                 })
        {
            Assert.Contains(
                $"M011 request completed for route /api/households/{{householdId:guid}}{expected}",
                logs,
                StringComparison.Ordinal);
        }

        foreach (var marker in new[]
                 {
                     // Identities, request secrets and query text.
                     history.Setup.HouseholdId.ToString("D"),
                     history.OtherPortfolioId.ToString("D"),
                     fund.AssetId!.Value.ToString("D"),
                     first.ToString("D"),
                     second.ToString("D"),
                     unknown.ToString("D"),
                     "m011-log-",
                     "PRIVATE-CURSOR",
                     "seriesKind",
                     "FUND_NAV",
                     "2026-09-18",

                     // Quotes, provenance, reasons and derived values.
                     "21012345678",
                     "22012345678",
                     "33012345678",
                     "SYN-SOURCE_1",
                     "SYNTH-SOURCE-REF",
                     "Synthetic bulletin",
                     "Synthetic correct",
                     "Synthetic withdrawal",
                     "27515",
                     "125000000",
                     "SYNTHETIC_FUND",
                     "Synthetic Fund",

                     // Storage internals.
                     factory.DatabasePath,
                     "SELECT ",
                     "INSERT ",
                     "SqliteException",
                     "EntityFrameworkCore",
                     " at WealthLedger"
                 })
        {
            Assert.DoesNotContain(marker, logs, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task DatabaseThatCannotBeOpened_LogsNoPathOrException()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = factory.CreateClient();
        var routes = new[]
        {
            (Route: $"{Data.Observations(factory)}?seriesKind=PHYSICAL_GOLD_BID_ASK", Code: "MARKET_OBSERVATION_DATA_UNAVAILABLE"),
            (Route: Data.Valuations(factory, Data.Date), Code: "VALUATION_DATA_UNAVAILABLE")
        };

        // The host opens an existing file only, so this fails on connect.
        File.Delete(factory.DatabasePath);

        foreach (var (route, code) in routes)
        {
            await Data.AssertRefusedAsync(
                client, route, HttpStatusCode.Conflict, code, null, null, factory.DatabasePath);
            Assert.Contains(
                factory.Logs.Messages,
                line => line.Contains($"with outcome FAILED, status 409, code {code}", StringComparison.Ordinal));
        }

        Data.AssertNoStorageInternalsLogged(factory);
    }
}
