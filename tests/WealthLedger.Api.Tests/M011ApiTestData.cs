using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Api.Contracts;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.Portfolios;
using WealthLedger.Infrastructure.Persistence.Rows;

namespace WealthLedger.Api.Tests;

/// <summary>
/// Synthetic foreign-currency masters, observation requests, and a transport
/// that proves every M011 response is kept out of caches.
/// </summary>
internal static class M011ApiTestData
{
    internal const long Unit = M010ApiTestData.Unit;

    internal static readonly DateOnly Date = new(2026, 9, 18);

    internal static readonly Guid EquityAssetId =
        Guid.Parse("62000000-0000-0000-0000-0000000000b1");

    internal static readonly Guid DollarAssetId =
        Guid.Parse("62000000-0000-0000-0000-0000000000b2");

    internal static readonly Guid SidePortfolioId =
        Guid.Parse("41000000-0000-0000-0000-0000000000b1");

    internal static readonly MarketSeriesContract Gold = new("PHYSICAL_GOLD_BID_ASK");

    internal static readonly MarketSeriesContract DollarRate =
        new("FX_RATE", ForeignCurrencyCode: "USD");

    internal static readonly MarketSeriesContract EquityClose =
        new("EQUITY_CLOSE", EquityAssetId);

    internal static MarketSeriesContract FundNav(WealthLedgerApiFactory factory)
        => new("FUND_NAV", factory.ReadySetup.FundAssetId);

    internal static async Task AddForeignMastersAsync(WealthLedgerApiFactory factory)
    {
        await using var context = factory.CreateDbContext();
        context.Currencies.Add(new CurrencyRow
        {
            Code = "USD",
            Name = "Synthetic Dollar",
            MinorUnitDigits = 2
        });
        context.Assets.AddRange(
            Asset(EquityAssetId, "SYNTH_EQUITY", AssetType.Equity, AssetUnit.Share, LotTrackingMode.Required),
            Asset(DollarAssetId, "SYNTH_USD", AssetType.Currency, AssetUnit.CurrencyUnit, LotTrackingMode.None));
        context.Portfolios.Add(new PortfolioRow
        {
            Id = SidePortfolioId,
            HouseholdId = factory.ReadySetup.HouseholdId,
            Code = "SIDE",
            Name = "Side Synthetic Portfolio",
            Status = PortfolioStatus.Active,
            CreatedAtUtc = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        static AssetRow Asset(
            Guid id,
            string code,
            AssetType type,
            AssetUnit unit,
            LotTrackingMode lots)
            => new()
            {
                Id = id,
                Code = code,
                Name = $"Synthetic {code}",
                Type = type,
                BaseUnit = unit,
                BaseCurrencyCode = "USD",
                LotTrackingMode = lots,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };
    }

    internal static MarketQuoteContract Quote(
        MarketSeriesContract series,
        long price)
        => series.KindCode switch
        {
            "FUND_NAV" => new("FUND_UNIT", "TRY", price),
            "EQUITY_CLOSE" => new("SHARE", "USD", price),
            "FX_RATE" => new("FOREIGN_CURRENCY_UNIT", "TRY", price),
            _ => new("FINE_GRAM", "TRY", BidRawE8: price, AskRawE8: price + 1)
        };

    internal static MarketQuoteSourceRequest Source(string label = "Synthetic bulletin")
        => new("SYN-SOURCE_1", label);

    internal static RecordMarketObservationRequest Record(
        MarketSeriesContract series,
        long price = 12_345_678_901,
        DateOnly? effectiveDate = null)
        => new(series, effectiveDate ?? Date, Quote(series, price), Source());

    internal static ReviseMarketObservationRequest Replacement(
        MarketSeriesContract series,
        long price)
        => new(
            "REPLACEMENT",
            "Synthetic correction.",
            Quote(series, price),
            Source("Synthetic corrected bulletin"));

    internal static readonly ReviseMarketObservationRequest Withdrawal =
        new("WITHDRAWAL", "Synthetic withdrawal.");

    internal static string Observations(WealthLedgerApiFactory factory)
        => $"/api/households/{factory.ReadySetup.HouseholdId}/market-observations";

    internal static string Valuations(WealthLedgerApiFactory factory, DateOnly asOf)
        => $"/api/households/{factory.ReadySetup.HouseholdId}/valuations?asOf={asOf:yyyy-MM-dd}";

    internal static async Task<Guid> ObserveAsync(
        WealthLedgerApiFactory factory,
        HttpClient client,
        MarketSeriesContract series,
        long price,
        DateOnly? effectiveDate = null)
        => await CreateAsync(
            client,
            Observations(factory),
            Record(series, price, effectiveDate));

    internal static async Task<Guid> CreateAsync(
        HttpClient client,
        string route,
        object body,
        string? idempotencyKey = null)
    {
        using var response = await SendAsync(
            client,
            route,
            JsonContent.Create(body, body.GetType()),
            idempotencyKey ?? Key());
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"Expected 201 but got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var created = await response.Content
            .ReadFromJsonAsync<MarketObservationCommandResponse>();
        Assert.Equal(created!.ObservationLocation, response.Headers.Location?.ToString());
        Assert.EndsWith(
            $"/market-observations/{created.ObservationId}",
            created.ObservationLocation,
            StringComparison.Ordinal);

        return created.ObservationId;
    }

    /// <summary>
    /// Posts content, or gets the route when there is none.
    /// </summary>
    internal static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string route,
        HttpContent? content = null,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(
            content is null ? HttpMethod.Get : HttpMethod.Post,
            route)
        {
            Content = content
        };

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        var response = await client.SendAsync(request);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());

        return response;
    }

    internal static async Task<T> GetAsync<T>(HttpClient client, string route)
        => JsonSerializer.Deserialize<T>(
            await GetTextAsync(client, route),
            JsonSerializerOptions.Web)!;

    internal static async Task<string> GetTextAsync(HttpClient client, string route)
    {
        using var response = await SendAsync(client, route);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Expected 200 but got {(int)response.StatusCode}: {text}");

        return text;
    }

    internal static async Task<string> AssertRefusedAsync(
        HttpClient client,
        string route,
        HttpStatusCode status,
        string code,
        object? body = null,
        string? idempotencyKey = null,
        params string[] privateMarkers)
    {
        using HttpContent? content = body switch
        {
            null => null,
            string text => new StringContent(text, Encoding.UTF8, "application/json"),
            _ => JsonContent.Create(body, body.GetType())
        };
        using var response = await SendAsync(
            client,
            route,
            content,
            body is null ? null : idempotencyKey ?? Key());

        return await M010ApiTestData.AssertProblemAsync(
            response,
            status,
            code,
            [.. privateMarkers, "SYN-SOURCE_1", "Synthetic bulletin", "Synthetic correct"]);
    }

    internal static async Task<(int Observations, int Receipts)> CountAsync(
        WealthLedgerApiFactory factory)
    {
        await using var context = factory.CreateDbContext();

        return (
            await context.MarketObservations.CountAsync(),
            await context.MarketObservationCommandReceipts.CountAsync());
    }

    internal static async Task DamageAsync(WealthLedgerApiFactory factory, string sql)
    {
        await using var context = factory.CreateDbContext();
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync(
            "PRAGMA ignore_check_constraints = ON; PRAGMA foreign_keys = OFF;");
        await context.Database.ExecuteSqlRawAsync(sql);
    }

    /// <summary>
    /// A stored-data failure leaves its one operational line and none of the
    /// exception, SQL or stored values behind it.
    /// </summary>
    internal static void AssertNoStorageInternalsLogged(WealthLedgerApiFactory factory)
    {
        var logs = string.Join(Environment.NewLine, factory.Logs.Messages);

        foreach (var marker in new[]
                 {
                     factory.DatabasePath,
                     "PRIVATE_CODE",
                     "T1Y",
                     "no such table",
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

    internal static string Key() => $"m011-{Guid.NewGuid():N}";
}
