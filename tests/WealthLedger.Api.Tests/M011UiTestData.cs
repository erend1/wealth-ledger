using System.Net;
using System.Text.RegularExpressions;
using WealthLedger.Api.Contracts;
using Data = WealthLedger.Api.Tests.M011ApiTestData;

namespace WealthLedger.Api.Tests;

/// <summary>One rendered page: its status and its raw and decoded text.</summary>
internal sealed record M011Page(HttpStatusCode Status, string Raw)
{
    internal string Html { get; } = WebUtility.HtmlDecode(Raw);

    /// <summary>The value of one named hidden input.</summary>
    internal string Hidden(string name)
        => M010UiTestData.HiddenValue(
            new Regex(
                $"name=\"{Regex.Escape(name)}\"[^>]*value=\"([^\"]*)\"",
                RegexOptions.CultureInvariant),
            Raw,
            name);

    /// <summary>Asserts one label and its value in a fact list.</summary>
    internal void HasFact(string label, string value)
        => Assert.Matches(
            $"<dt>{Regex.Escape(label)}</dt>\\s*<dd[^>]*>\\s*{Regex.Escape(value)}\\s*<",
            Html);

    internal bool HasState(string code) => Raw.Contains($"data-state=\"{code}\"", StringComparison.Ordinal);

    /// <summary>One valuation line, by its asset code.</summary>
    internal M011Page Line(string assetCode)
    {
        var parts = Raw.Split("<li class=\"entry-card flow\" data-asset=\"");

        return new M011Page(
            Status,
            Assert.Single(parts, part => part.StartsWith(assetCode + "\"", StringComparison.Ordinal)));
    }
}

/// <summary>
/// Drives the M011 pages as a browser without JavaScript does: it reads a
/// form, keeps its hidden values and submits it.
/// </summary>
internal static class M011UiTestData
{
    internal const string New = "/assets/observations/new";
    internal const string SourceText = "Synthetic bulletin";
    internal const string DollarRate = "FX_RATE:USD";
    internal const string Gold = "PHYSICAL_GOLD_BID_ASK";

    internal static string FundNav(WealthLedgerApiFactory factory)
        => $"FUND_NAV:{factory.ReadySetup.FundAssetId:D}";

    internal static string EquityClose => $"EQUITY_CLOSE:{Data.EquityAssetId:D}";

    internal static string History(string series) => $"/assets/observations?series={series}";

    internal static string Detail(Guid observationId) => $"/assets/observations/{observationId:D}";

    /// <summary>Asserts the cache policy of every response it reads.</summary>
    internal static async Task<M011Page> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());

        return new M011Page(response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    internal static async Task<M011Page> GetAsync(
        HttpClient client,
        string path,
        HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.GetAsync(path);
        var page = await ReadAsync(response);
        Assert.Equal(expected, page.Status);
        M010UiTestData.AssertNoInternals(page.Html);

        return page;
    }

    /// <summary>
    /// The fields a browser would submit for a new record, with valid values.
    /// </summary>
    internal static Dictionary<string, string> RecordFields(
        M011Page form,
        string price,
        DateOnly? date = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = M010UiTestData.TokenFrom(form.Raw),
            ["Input.IdempotencyKey"] = form.Hidden("Input.IdempotencyKey"),
            ["Input.Series"] = form.Hidden("Input.Series"),
            ["Input.EffectiveDate"] = (date ?? Data.Date).ToString("yyyy-MM-dd"),
            ["Input.SourceCode"] = "SYN-SOURCE_1",
            ["Input.SourceLabel"] = SourceText
        };

        // The form carries this one only in the second step of a correction.
        if (form.Raw.Contains("name=\"Input.Corrects\"", StringComparison.Ordinal))
        {
            fields["Input.Corrects"] = form.Hidden("Input.Corrects");
        }

        if (fields["Input.Series"] == Gold)
        {
            fields["Input.Bid"] = price;
            fields["Input.Ask"] = price;
        }
        else
        {
            fields["Input.Price"] = price;
        }

        return fields;
    }

    internal static Dictionary<string, string> ReplaceFields(M011Page form, string price)
        => new()
        {
            ["__RequestVerificationToken"] = M010UiTestData.TokenFrom(form.Raw),
            ["Replace.IdempotencyKey"] = form.Hidden("Replace.IdempotencyKey"),
            ["Replace.Price"] = price,
            ["Replace.SourceCode"] = "SYN-SOURCE_1",
            ["Replace.SourceLabel"] = SourceText,
            ["Replace.Reason"] = "Synthetic correction."
        };

    internal static Dictionary<string, string> WithdrawFields(M011Page form)
        => new()
        {
            ["__RequestVerificationToken"] = M010UiTestData.TokenFrom(form.Raw),
            ["Withdraw.IdempotencyKey"] = form.Hidden("Withdraw.IdempotencyKey"),
            ["Withdraw.Reason"] = "Synthetic withdrawal."
        };

    /// <summary>Submits a form that must succeed and returns its redirect.</summary>
    internal static async Task<string> SubmitAsync(
        HttpClient client,
        string path,
        IReadOnlyDictionary<string, string> fields)
    {
        using var response = await M010UiTestData.PostFormAsync(client, path, fields);
        var page = await ReadAsync(response);
        Assert.True(
            page.Status == HttpStatusCode.Redirect,
            $"Expected a redirect but got {(int)page.Status}: {page.Html}");

        return Assert.IsType<Uri>(response.Headers.Location).OriginalString;
    }

    internal static async Task<M011Page> RefuseAsync(
        HttpClient client,
        string path,
        IReadOnlyDictionary<string, string> fields,
        HttpStatusCode expected)
    {
        using var response = await M010UiTestData.PostFormAsync(client, path, fields);
        var page = await ReadAsync(response);
        Assert.Equal(expected, page.Status);
        M010UiTestData.AssertNoInternals(page.Html);

        return page;
    }

    internal static async Task<string> RecordAsync(
        HttpClient client,
        string series,
        string price,
        DateOnly? date = null)
        => await SubmitAsync(
            client,
            New,
            RecordFields(await GetAsync(client, $"{New}?series={series}"), price, date));

    internal static async Task<string> ReplaceAsync(HttpClient client, string detail, string price)
        => await SubmitAsync(
            client,
            detail + "?handler=Replace",
            ReplaceFields(await GetAsync(client, detail), price));

    internal static async Task<string> WithdrawAsync(HttpClient client, string detail)
        => await SubmitAsync(
            client,
            detail + "?handler=Withdraw",
            WithdrawFields(await GetAsync(client, detail)));

    /// <summary>Ten foreign shares in the otherwise empty side portfolio.</summary>
    internal static Task OpenEquityAsync(WealthLedgerApiFactory factory, HttpClient client)
        => M010ApiTestData.PostAsync<System.Text.Json.JsonElement>(
            client,
            "/api/ledger/opening-balances",
            new OpeningBalanceRequest(
                factory.ReadySetup.HouseholdId,
                Data.SidePortfolioId,
                factory.ReadySetup.AccountId,
                Data.EquityAssetId,
                new DateOnly(2026, 1, 5),
                10 * Data.Unit,
                "SYNTH-EQUITY-OPENING",
                "Synthetic equity opening.",
                [
                    new OpeningBalanceLotRequest(
                        10 * Data.Unit,
                        AcquiredOn: null,
                        "UNKNOWN",
                        OriginalCostBasisMinorUnits: null,
                        CostBasisCurrencyCode: null,
                        PhysicalGoldDetail: null)
                ]));
}
