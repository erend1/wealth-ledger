using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using WealthLedger.Domain.Assets;
using WealthLedger.Infrastructure.Persistence.Rows;
using Data = WealthLedger.Api.Tests.M011ApiTestData;
using Ui = WealthLedger.Api.Tests.M011UiTestData;

namespace WealthLedger.Api.Tests;

/// <summary>
/// Drives the M011 observation pages through the Ready UI without JavaScript.
/// </summary>
public sealed partial class MarketObservationUiTests
{
    private const string DropMarketTables =
        "DROP TABLE MarketObservationCommandReceipt; DROP TABLE MarketObservation;";

    [Fact]
    public async Task Observations_ListSeriesChoicesWithForeignCurrenciesAndWithoutTheBaseCurrency()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await Data.AddForeignMastersAsync(factory);

        foreach (var path in new[] { "/assets/observations", Ui.New })
        {
            var page = await Ui.GetAsync(client, path);

            foreach (var token in new[] { Ui.FundNav(factory), Ui.EquityClose, Ui.DollarRate, Ui.Gold })
            {
                Assert.Contains($"<option value=\"{token}\"", page.Raw);
            }

            Assert.Contains("Synthetic Dollar · 1 USD = ? TRY", page.Html);
            Assert.DoesNotContain("FX_RATE:TRY", page.Raw);
            Assert.DoesNotContain("Kayıt geçmişi</h2>", page.Html);
        }

        var history = await Ui.GetAsync(client, Ui.History(Ui.DollarRate));
        Assert.Contains($"<option value=\"{Ui.DollarRate}\" selected=\"selected\"", history.Raw);
        Assert.Contains("Bu seride kayıt yok", history.Html);
        Assert.Contains("Eksik bir fiyat sıfır sayılmaz", history.Html);
        Assert.Contains($"href=\"{Ui.New}?series=FX_RATE%3AUSD\"", history.Raw);
    }

    [Fact]
    public async Task Observations_SayWhenChoicesAreTruncatedAndKeepAnUnlistedSeries()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var assetIds = Enumerable.Range(0, 101)
            .Select(index => Guid.Parse($"63000000-0000-0000-0000-{index:D12}"))
            .ToArray();

        await using (var context = factory.CreateDbContext())
        {
            context.Assets.AddRange(assetIds.Select((id, index) => new AssetRow
            {
                Id = id,
                Code = $"SYNTH_EXTRA_{index:D3}",
                Name = $"Synthetic extra fund {index:D3}",
                Type = AssetType.Fund,
                BaseUnit = AssetUnit.FundUnit,
                BaseCurrencyCode = "TRY",
                LotTrackingMode = LotTrackingMode.Required,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            }));
            await context.SaveChangesAsync();
        }

        var list = await Ui.GetAsync(client, "/assets/observations");
        Assert.Contains("Seçim listesi kısaltıldı", list.Html);
        var unlisted = Array.FindIndex(
            assetIds,
            id => !list.Raw.Contains(id.ToString("D"), StringComparison.Ordinal));
        var token = $"FUND_NAV:{assetIds[unlisted]:D}";

        var history = await Ui.GetAsync(client, Ui.History(token));
        Assert.Contains(
            $"<option value=\"{token}\" selected=\"selected\">Seçili kapsam (listede gösterilmiyor)</option>",
            history.Html);
        Assert.Contains($"<strong>Synthetic extra fund {unlisted:D3}</strong>", history.Html);

        // The series beyond the list can still be recorded and names itself.
        var detail = await Ui.GetAsync(client, await Ui.RecordAsync(client, token, "210"));
        Assert.Contains($"Synthetic extra fund {unlisted:D3}", detail.Html);
        detail.HasFact("Fiyat", "210 TRY / fon birimi");
    }

    [Fact]
    public async Task Observations_RefuseAnInvalidSeriesOrCursorWithoutEchoingIt()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await Data.AddForeignMastersAsync(factory);

        foreach (var (path, status, text) in new[]
                 {
                     ("/assets/observations?series=PRIVATE-SERIES", HttpStatusCode.BadRequest, "Listeden geçerli bir seri seçin."),
                     (Ui.New + "?series=PRIVATE-SERIES", HttpStatusCode.BadRequest, "Listeden geçerli bir seri seçin."),
                     (Ui.History(Ui.Gold) + "&cursor=PRIVATE-CURSOR", HttpStatusCode.BadRequest, "Bu sayfa açılamadı"),
                     (Ui.History("FX_RATE:TRY"), HttpStatusCode.UnprocessableEntity, "Bu varlık veya para birimi için gözlem kaydedilemez."),
                     (Ui.New + "?series=FX_RATE:TRY", HttpStatusCode.UnprocessableEntity, "Bu varlık veya para birimi için gözlem kaydedilemez."),
                     (Ui.New + $"?series=FUND_NAV:{Data.EquityAssetId:D}", HttpStatusCode.UnprocessableEntity, "Bu varlık veya para birimi için gözlem kaydedilemez."),
                     (Ui.History($"FUND_NAV:{Guid.NewGuid():D}"), HttpStatusCode.NotFound, "Seçilen varlık veya para birimi bulunamadı."),
                     (Ui.New + $"?series=FUND_NAV:{Guid.NewGuid():D}", HttpStatusCode.NotFound, "Seçilen varlık veya para birimi bulunamadı."),
                     (Ui.New + "?series=FX_RATE:ZZZ", HttpStatusCode.NotFound, "Seçilen varlık veya para birimi bulunamadı.")
                 })
        {
            var page = await Ui.GetAsync(client, path, status);

            Assert.Contains(text, page.Html);
            Assert.DoesNotContain("PRIVATE", page.Html);
            Assert.DoesNotContain("name=\"Input.IdempotencyKey\"", page.Raw);
        }
    }

    [Fact]
    public async Task Observations_PageHistoryWithACursorBoundToTheSeries()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await Data.AddForeignMastersAsync(factory);

        for (var day = 0; day < 51; day++)
        {
            await Data.ObserveAsync(factory, client, Data.DollarRate, 34_50000000, Data.Date.AddDays(-day));
        }

        var first = await Ui.GetAsync(client, Ui.History(Ui.DollarRate));
        Assert.Equal(50, StateBadgePattern().Count(first.Raw));
        var next = WebUtility.HtmlDecode(NextLinkPattern().Match(first.Raw).Groups[1].Value);

        var last = await Ui.GetAsync(client, next);
        Assert.Equal(1, StateBadgePattern().Count(last.Raw));
        Assert.Contains("30.07.2026", last.Html);
        Assert.DoesNotContain("Daha eski kayıtlar", last.Html);

        var refused = await Ui.GetAsync(
            client,
            next.Replace("FX_RATE%3AUSD", Ui.Gold, StringComparison.Ordinal),
            HttpStatusCode.BadRequest);
        Assert.Contains("Bu sayfa açılamadı", refused.Html);
    }

    [Fact]
    public async Task NewObservation_RecordsOnceAndReplaysTheSameForm()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var form = await Ui.GetAsync(client, $"{Ui.New}?series={Ui.FundNav(factory)}&date=2026-09-17");
        Assert.Contains("Fiyat (1 fon birimi = ? TRY)", form.Html);
        Assert.Contains("value=\"2026-09-17\"", form.Raw);
        Assert.DoesNotContain("Input.Bid", form.Raw);

        var fields = Ui.RecordFields(form, "210,12345678");
        fields["Input.SourceReference"] = "SYNTH-REF-1";
        fields["Input.SourceObservedAt"] = "2026-09-18T18:30";
        var location = await Ui.SubmitAsync(client, Ui.New, fields);

        Assert.Matches("^/assets/observations/[0-9a-f-]{36}$", location);
        Assert.Equal(location, await Ui.SubmitAsync(client, Ui.New, fields));
        Assert.Equal((1, 1), await Data.CountAsync(factory));

        var detail = await Ui.GetAsync(client, location);
        detail.HasFact("Fiyat", "210,12345678 TRY / fon birimi");
        detail.HasFact("Geçerlilik tarihi", "18.09.2026");
        detail.HasFact("Kaynak adı", Ui.SourceText);
        detail.HasFact("Kaynak referansı", "SYNTH-REF-1");
        detail.HasFact("Kaynaktaki yayın zamanı", "18.09.2026 18:30:00 Europe/Istanbul (15:30:00Z)");
        Assert.Contains("Elle girildi; kaynağa göre doğrulanmış sayılmaz.", detail.Html);
        Assert.Contains("<code>21012345678</code>", detail.Raw);
        Assert.True(detail.HasState("CURRENT"));

        // The same key with another payload is not a retry.
        fields["Input.Price"] = "211";
        var conflict = await Ui.RefuseAsync(client, Ui.New, fields, HttpStatusCode.Conflict);
        Assert.Equal(fields["Input.IdempotencyKey"], conflict.Hidden("Input.IdempotencyKey"));
        Assert.Equal((1, 1), await Data.CountAsync(factory));
    }

    [Fact]
    public async Task NewObservation_RecordsAGoldPairAndAnExchangeRate()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await Data.AddForeignMastersAsync(factory);

        var goldForm = await Ui.GetAsync(client, $"{Ui.New}?series={Ui.Gold}");
        Assert.Contains("Alış (1 gram saf altın = ? TRY)", goldForm.Html);
        Assert.DoesNotContain("name=\"Input.Price\"", goldForm.Raw);
        var gold = Ui.RecordFields(goldForm, "5000");
        gold["Input.Ask"] = "5100.5";
        var goldDetail = await Ui.GetAsync(client, await Ui.SubmitAsync(client, Ui.New, gold));
        goldDetail.HasFact("Alış", "5.000 TRY / gram saf altın");
        goldDetail.HasFact("Satış", "5.100,5 TRY / gram saf altın");
        goldDetail.HasFact("Kaynak referansı", "Kaydedilmedi");
        goldDetail.HasFact("Kaynaktaki yayın zamanı", "Kaydedilmedi");

        var rate = await Ui.GetAsync(client, $"{Ui.New}?series={Ui.DollarRate}");
        Assert.Contains("Kur (1 USD = ? TRY)", rate.Html);
        var rateDetail = await Ui.GetAsync(
            client,
            await Ui.SubmitAsync(client, Ui.New, Ui.RecordFields(rate, "34,5")));
        rateDetail.HasFact("Kur", "34,5 TRY / USD");

        // An equity is quoted in its own currency, not the household's.
        var equity = await Ui.GetAsync(client, await Ui.RecordAsync(client, Ui.EquityClose, "10"));
        equity.HasFact("Fiyat", "10 USD / pay");
    }

    [Theory]
    [InlineData("Input.Price", "1.234,56", "Input_Price")]
    [InlineData("Input.Price", "0,000000001", "Input_Price")]
    [InlineData("Input.Price", "0", "Input_Price")]
    [InlineData("Input.Price", "-1", "Input_Price")]
    [InlineData("Input.EffectiveDate", "2999-01-01", "Input_EffectiveDate")]
    [InlineData("Input.SourceCode", "syn-source", "Input_SourceCode")]
    [InlineData("Input.SourceLabel", " ", "Input_SourceLabel")]
    [InlineData("Input.SourceObservedAt", "2999-01-01T10:00", "Input_SourceObservedAt")]
    public async Task NewObservation_InvalidInputKeepsTheFormAndRecordsNothing(
        string name,
        string value,
        string controlId)
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var fields = Ui.RecordFields(
            await Ui.GetAsync(client, $"{Ui.New}?series={Ui.FundNav(factory)}"),
            "210");
        fields[name] = value;

        var page = await Ui.RefuseAsync(client, Ui.New, fields, HttpStatusCode.UnprocessableEntity);

        Assert.Contains("data-validation-summary", page.Raw);
        Assert.Contains($"href=\"#{controlId}\"", page.Raw);
        Assert.Contains($"id=\"{controlId}\"", page.Raw);
        Assert.True(string.IsNullOrWhiteSpace(value) || page.Html.Contains($"value=\"{value}\""));
        Assert.Contains(
            name == "Input.SourceLabel" ? "value=\"SYN-SOURCE_1\"" : $"value=\"{Ui.SourceText}\"",
            page.Raw);
        Assert.Equal(fields["Input.IdempotencyKey"], page.Hidden("Input.IdempotencyKey"));
        Assert.Equal((0, 0), await Data.CountAsync(factory));

        // A corrected form may reuse the key, because a refusal stores nothing.
        fields[name] = name switch
        {
            "Input.Price" => "210",
            "Input.EffectiveDate" => "2026-09-18",
            "Input.SourceCode" => "SYN-SOURCE_1",
            "Input.SourceLabel" => Ui.SourceText,
            _ => ""
        };
        await Ui.SubmitAsync(client, Ui.New, fields);
        Assert.Equal((1, 1), await Data.CountAsync(factory));
    }

    [Fact]
    public async Task NewObservation_AForgedSeriesReturnsToThePicker()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var fields = Ui.RecordFields(await Ui.GetAsync(client, $"{Ui.New}?series={Ui.Gold}"), "5000");
        fields["Input.Series"] = "PRIVATE-SERIES";

        var page = await Ui.RefuseAsync(client, Ui.New, fields, HttpStatusCode.UnprocessableEntity);

        Assert.Contains("href=\"#series\"", page.Raw);
        Assert.Contains("<select id=\"series\"", page.Raw);
        Assert.DoesNotContain("PRIVATE-SERIES", page.Raw);
        Assert.Equal((0, 0), await Data.CountAsync(factory));
    }

    [Fact]
    public async Task NewObservation_AnOccupiedDateIsAConflictThatLinksToTheExistingRecord()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var series = Ui.FundNav(factory);
        var replaced = await Ui.RecordAsync(client, series, "210");
        var current = await Ui.ReplaceAsync(client, replaced, "211");
        var fields = Ui.RecordFields(await Ui.GetAsync(client, $"{Ui.New}?series={series}"), "212");

        var page = await Ui.RefuseAsync(client, Ui.New, fields, HttpStatusCode.Conflict);

        Assert.Contains("Bu seride bu tarih için zaten kayıt var.", page.Html);
        Assert.Contains($"href=\"{current}\"", page.Raw);
        Assert.DoesNotContain($"href=\"{replaced}\"", page.Raw);
        Assert.Contains("Bu serinin geçmişini aç", page.Html);
        Assert.Contains("value=\"212\"", page.Raw);
        Assert.Equal((2, 2), await Data.CountAsync(factory));
    }

    [Fact]
    public async Task Observation_ReplaceCreatesANewCurrentRevisionAndReplaysAfterALaterOne()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var first = await Ui.RecordAsync(client, Ui.FundNav(factory), "210");
        var form = await Ui.GetAsync(client, first);

        // Only the source is offered again, so an old price is never confirmed.
        Assert.Contains("name=\"Replace.SourceLabel\"", form.Raw);
        Assert.Contains($"value=\"{Ui.SourceText}\"", form.Raw);
        Assert.DoesNotContain("value=\"210\"", form.Raw);
        Assert.NotEqual(form.Hidden("Replace.IdempotencyKey"), form.Hidden("Withdraw.IdempotencyKey"));

        var fields = Ui.ReplaceFields(form, "211,5");
        var second = await Ui.SubmitAsync(client, first + "?handler=Replace", fields);
        var third = await Ui.ReplaceAsync(client, second, "212");

        Assert.Equal(second, await Ui.SubmitAsync(client, first + "?handler=Replace", fields));
        Assert.Equal((3, 3), await Data.CountAsync(factory));

        var old = await Ui.GetAsync(client, first);
        Assert.True(old.HasState("REPLACED"));
        old.HasFact("Fiyat", "210 TRY / fon birimi");
        Assert.Contains($"href=\"{second}\"", old.Raw);
        Assert.Contains("Bu kayıt artık geçerli değil.", old.Html);
        Assert.DoesNotContain("<form class=\"panel flow\"", old.Raw);

        var middle = await Ui.GetAsync(client, second);
        Assert.Contains($"href=\"{first}\"", middle.Raw);
        Assert.Contains($"href=\"{third}\"", middle.Raw);
        middle.HasFact("Gerekçe", "Synthetic correction.");

        var history = await Ui.GetAsync(client, Ui.History(Ui.FundNav(factory)));
        Assert.Equal(1, Regex.Count(history.Raw, "data-state=\"CURRENT\""));
        Assert.Equal(2, Regex.Count(history.Raw, "data-state=\"REPLACED\""));
    }

    [Fact]
    public async Task Observation_WithdrawThenReplaceRestoresAValue()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await Data.AddForeignMastersAsync(factory);
        var recorded = await Ui.RecordAsync(client, Ui.EquityClose, "10");
        var withdrawal = await Ui.WithdrawAsync(client, recorded);

        var page = await Ui.GetAsync(client, withdrawal);
        Assert.True(page.HasState("WITHDRAWN"));
        Assert.Contains("Bu tarih için geçerli değer yok; kayıt geri çekildi.", page.Html);
        Assert.DoesNotContain("<dt>Fiyat</dt>", page.Html);
        Assert.DoesNotContain("handler=Withdraw", page.Raw);
        Assert.Contains("Yeni değer kaydet", page.Html);

        // The currency comes from the revision before the withdrawal.
        var restored = await Ui.GetAsync(client, await Ui.ReplaceAsync(client, withdrawal, "11"));
        restored.HasFact("Fiyat", "11 USD / pay");
        Assert.True(restored.HasState("CURRENT"));

        // The date has a value again, so the withdrawal no longer denies it.
        foreach (var path in new[] { withdrawal, Ui.History(Ui.EquityClose) })
        {
            var later = await Ui.GetAsync(client, path);
            Assert.Contains("Bu kayıt bir geri çekmedir; değer içermez.", later.Html);
            Assert.DoesNotContain("geçerli değer yok", later.Html);
        }
    }

    [Fact]
    public async Task Observation_AStaleCommandIsAConflictThatLinksToTheNewerRecord()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var first = await Ui.RecordAsync(client, Ui.FundNav(factory), "210");
        var form = await Ui.GetAsync(client, first);
        var withdrawal = await Ui.WithdrawAsync(client, first);

        var replace = await Ui.RefuseAsync(
            client,
            first + "?handler=Replace",
            Ui.ReplaceFields(form, "211"),
            HttpStatusCode.Conflict);
        Assert.Contains("Bu kayıt bu arada değişti.", replace.Html);
        Assert.Contains($"href=\"{withdrawal}\"", replace.Raw);

        // The page offers no withdrawal here, so only a forged form gets this.
        var fields = Ui.WithdrawFields(form);
        fields["Withdraw.IdempotencyKey"] = Guid.NewGuid().ToString("D");
        var again = await Ui.RefuseAsync(
            client,
            withdrawal + "?handler=Withdraw",
            fields,
            HttpStatusCode.Conflict);
        Assert.Contains("Bu gözlem zaten geri çekilmiş.", again.Html);
        Assert.Equal((2, 2), await Data.CountAsync(factory));
    }

    [Fact]
    public async Task Observation_AFailedReplacementKeepsBothFormsUsable()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var first = await Ui.RecordAsync(client, Ui.FundNav(factory), "210");
        var fields = Ui.ReplaceFields(await Ui.GetAsync(client, first), "211");
        fields["Replace.Reason"] = "";

        var failed = await Ui.RefuseAsync(
            client,
            first + "?handler=Replace",
            fields,
            HttpStatusCode.UnprocessableEntity);

        Assert.Contains("href=\"#Replace_Reason\"", failed.Raw);
        Assert.Contains("value=\"211\"", failed.Raw);
        Assert.Equal(fields["Replace.IdempotencyKey"], failed.Hidden("Replace.IdempotencyKey"));
        Assert.True(Guid.TryParseExact(failed.Hidden("Withdraw.IdempotencyKey"), "D", out _));
        Assert.NotEqual(failed.Hidden("Replace.IdempotencyKey"), failed.Hidden("Withdraw.IdempotencyKey"));

        // Each key works after the failure: first the replacement's own one,
        // then, on another record, the withdrawal's.
        fields["Replace.Reason"] = "Synthetic correction.";
        var second = await Ui.SubmitAsync(client, first + "?handler=Replace", fields);
        await Ui.WithdrawAsync(client, second);

        var other = await Ui.RecordAsync(client, Ui.FundNav(factory), "210", Data.Date.AddDays(-1));
        fields = Ui.ReplaceFields(await Ui.GetAsync(client, other), "0");
        failed = await Ui.RefuseAsync(
            client,
            other + "?handler=Replace",
            fields,
            HttpStatusCode.UnprocessableEntity);
        await Ui.SubmitAsync(client, other + "?handler=Withdraw", Ui.WithdrawFields(failed));
        Assert.Equal((5, 5), await Data.CountAsync(factory));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Observation_CorrectingTheSeriesOrDateShowsBothRecordsAndBothOutcomes(bool wrongSeries)
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await Data.AddForeignMastersAsync(factory);
        var wrong = await Ui.RecordAsync(client, Ui.DollarRate, "34,5");
        var withdraw = Ui.WithdrawFields(await Ui.GetAsync(client, wrong));
        withdraw["Withdraw.Next"] = "record";

        var next = await Ui.SubmitAsync(client, wrong + "?handler=Withdraw", withdraw);
        Assert.Matches("^/assets/observations/new\\?corrects=[0-9a-f-]{36}$", next);
        var withdrawal = "/assets/observations/" + next[^36..];

        var picker = await Ui.GetAsync(client, next);
        Assert.Contains("1. adım tamamlandı: yanlış kayıt geri çekildi.", picker.Html);
        Assert.Contains("2. adım henüz kaydedilmedi", picker.Html);
        Assert.Contains($"href=\"{withdrawal}\"", picker.Raw);
        Assert.Contains("Döviz kuru · Synthetic Dollar · 18.09.2026", picker.Html);
        Assert.Equal(next[^36..], picker.Hidden("corrects"));

        var (series, date) = wrongSeries
            ? (Ui.FundNav(factory), Data.Date)
            : (Ui.DollarRate, Data.Date.AddDays(-1));
        var form = await Ui.GetAsync(client, $"{next}&series={series}");
        Assert.Contains("2. adım henüz kaydedilmedi", form.Html);

        // The withdrawn date is shown, and today is not offered as the new one.
        Assert.Contains("Döviz kuru · Synthetic Dollar · 18.09.2026", form.Html);
        Assert.Matches("<input id=\"Input_EffectiveDate\"[^>]*>", form.Raw);
        Assert.DoesNotMatch("<input id=\"Input_EffectiveDate\"[^>]*value=\"[^\"]+\"", form.Raw);

        // A failed second step still says that the withdrawal is recorded.
        var failed = await Ui.RefuseAsync(
            client,
            Ui.New,
            Ui.RecordFields(form, "0", date),
            HttpStatusCode.UnprocessableEntity);
        Assert.Contains("1. adım tamamlandı", failed.Html);
        Assert.Contains("2. adım henüz kaydedilmedi", failed.Html);

        var recorded = await Ui.SubmitAsync(client, Ui.New, Ui.RecordFields(failed, "34,5", date));
        Assert.EndsWith("?corrects=" + next[^36..], recorded);

        var done = await Ui.GetAsync(client, recorded);
        Assert.Contains("1. adım tamamlandı", done.Html);
        Assert.Contains("2. adım tamamlandı: doğru gözlem kaydedildi.", done.Html);
        Assert.Contains($"href=\"{withdrawal}\"", done.Raw);
        Assert.Contains(
            wrongSeries
                ? "Fon birim pay değeri · Synthetic Fund · 18.09.2026"
                : "Döviz kuru · Synthetic Dollar · 17.09.2026",
            done.Html);
        Assert.Equal((3, 3), await Data.CountAsync(factory));
    }

    [Fact]
    public async Task Observation_ACorrectionLinkThatProvesNothingShowsNoPanel()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await Data.AddForeignMastersAsync(factory);
        var older = await Ui.RecordAsync(client, Ui.FundNav(factory), "210");
        var recorded = await Ui.RecordAsync(client, Ui.DollarRate, "34,5");
        var withdrawal = await Ui.WithdrawAsync(client, recorded);
        var replacement = await Ui.ReplaceAsync(client, older, "211");

        foreach (var path in new[]
                 {
                     $"{older}?corrects={withdrawal[^36..]}",
                     $"{replacement}?corrects={withdrawal[^36..]}",
                     $"{withdrawal}?corrects={withdrawal[^36..]}",
                     $"{older}?corrects={recorded[^36..]}",
                     $"{older}?corrects={Guid.NewGuid():D}",
                     $"{older}?corrects=PRIVATE",
                     $"{Ui.New}?corrects={recorded[^36..]}",
                     $"{Ui.New}?corrects={Guid.NewGuid():D}",
                     $"{Ui.New}?corrects=PRIVATE"
                 })
        {
            var page = await Ui.GetAsync(client, path);

            Assert.DoesNotContain("İki adımlı düzeltme", page.Html);
            Assert.DoesNotContain("PRIVATE", page.Html);
        }
    }

    [Fact]
    public async Task Observation_ShowsSourceTextEscapedAndKeepsItOutOfLogsAndLinks()
    {
        const string label = "<b>Synthetic</b> & \"bulletin\"";
        const string reference = "<script>synthetic()</script>";
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var fields = Ui.RecordFields(
            await Ui.GetAsync(client, $"{Ui.New}?series={Ui.FundNav(factory)}"),
            "987,654321");
        fields["Input.SourceLabel"] = label;
        fields["Input.SourceReference"] = reference;

        var location = await Ui.SubmitAsync(client, Ui.New, fields);
        var withdraw = Ui.WithdrawFields(await Ui.GetAsync(client, location));
        withdraw["Withdraw.Reason"] = "Synthetic <i>private</i> reason.";
        var withdrawal = await Ui.SubmitAsync(client, location + "?handler=Withdraw", withdraw);

        foreach (var path in new[] { location, withdrawal, Ui.History(Ui.FundNav(factory)) })
        {
            var page = await Ui.GetAsync(client, path);

            Assert.DoesNotContain("<b>Synthetic", page.Raw);
            Assert.DoesNotContain("<script>synthetic", page.Raw);
            Assert.DoesNotContain("<i>private", page.Raw);
            Assert.Contains(path == withdrawal ? "Synthetic <i>private</i> reason." : label, page.Html);
        }

        Assert.DoesNotContain("Synthetic", location);
        var logs = string.Join(Environment.NewLine, factory.Logs.Messages);
        Assert.DoesNotContain("bulletin", logs);
        Assert.DoesNotContain("synthetic()", logs);
        Assert.DoesNotContain("private</i>", logs);
        Assert.DoesNotContain("987,654321", logs);
        Assert.DoesNotContain("98765432100", logs);
    }

    [Fact]
    public async Task EveryObservationPostHandler_RefusesAMissingAntiforgeryTokenWithoutMutation()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        var detail = await Ui.RecordAsync(client, Ui.FundNav(factory), "210");
        var form = await Ui.GetAsync(client, detail);
        var record = Ui.RecordFields(
            await Ui.GetAsync(client, $"{Ui.New}?series={Ui.FundNav(factory)}"),
            "210",
            Data.Date.AddDays(-1));

        foreach (var (path, fields) in new[]
                 {
                     (Ui.New, record),
                     (detail + "?handler=Replace", Ui.ReplaceFields(form, "211")),
                     (detail + "?handler=Withdraw", Ui.WithdrawFields(form))
                 })
        {
            fields.Remove("__RequestVerificationToken");

            await Ui.RefuseAsync(client, path, fields, HttpStatusCode.BadRequest);
        }

        Assert.Equal((1, 1), await Data.CountAsync(factory));
    }

    [Fact]
    public async Task MarketPages_SendNoStoreOnRefusedMethodsAndUnknownRecords()
    {
        // Every other test here reads its responses through a helper that
        // asserts the same header.
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);

        foreach (var path in new[] { "/assets/observations", "/assets/valuation" })
        {
            await Ui.RefuseAsync(
                client,
                path,
                new Dictionary<string, string>(),
                HttpStatusCode.MethodNotAllowed);
        }

        foreach (var id in new[] { Guid.NewGuid(), Guid.Empty })
        {
            var missing = await Ui.GetAsync(client, Ui.Detail(id), HttpStatusCode.NotFound);
            Assert.Contains("Bu gözlem kaydı bu hanede yok.", missing.Html);
            Assert.DoesNotContain(id.ToString("D"), missing.Raw);
        }
    }

    [Theory]
    [InlineData("Blocked")]
    [InlineData("StorageUninitialized")]
    [InlineData("WorkspaceUninitialized")]
    [InlineData("InitialBackupRequired")]
    public async Task MarketPages_AreNotFoundOutsideReady(string mode)
    {
        using var factory = new WealthLedgerApiFactory(Enum.Parse<ApiTestStartupMode>(mode));
        using var client = M010UiTestData.CreateClient(factory);

        foreach (var path in Pages(Guid.NewGuid()))
        {
            await Ui.GetAsync(client, path, HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task MarketPages_ReturnConflictWithoutASingleHousehold()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await M010ApiTestData.SeedAsync(factory, client);

        foreach (var path in Pages(Guid.NewGuid()))
        {
            var page = await Ui.GetAsync(client, path, HttpStatusCode.Conflict);
            Assert.Contains("Birden fazla hane bulundu.", page.Html);
            Assert.DoesNotContain("<form", page.Raw);
        }
    }

    [Fact]
    public async Task MarketPages_UnreadableStorageIsASanitizedConflict()
    {
        using var factory = new WealthLedgerApiFactory();
        using var client = M010UiTestData.CreateClient(factory);
        await M010UiTestData.SeedAsync(factory, client);
        var form = await Ui.GetAsync(client, $"{Ui.New}?series={Ui.Gold}");
        await Data.DamageAsync(factory, DropMarketTables);

        foreach (var path in new[]
                 {
                     Ui.History(Ui.Gold),
                     $"{Ui.New}?series={Ui.Gold}",
                     $"{Ui.New}?corrects={Guid.NewGuid():D}",
                     Ui.Detail(Guid.NewGuid()),
                     "/assets/valuation?asOf=2026-09-18"
                 })
        {
            var page = await Ui.GetAsync(client, path, HttpStatusCode.Conflict);
            Assert.Contains("Yerel veri güvenle okunamadı.", page.Html);
            Assert.DoesNotContain("no such table", page.Html);
        }

        var fields = Ui.RecordFields(form, "5000");
        var refused = await Ui.RefuseAsync(client, Ui.New, fields, HttpStatusCode.Conflict);
        Assert.Contains("Sonuç doğrulanamadı.", refused.Html);
        Assert.Equal(fields["Input.IdempotencyKey"], refused.Hidden("Input.IdempotencyKey"));
    }

    private static string[] Pages(Guid observationId)
        =>
        [
            "/assets/observations",
            Ui.New,
            Ui.Detail(observationId),
            "/assets/valuation",
            "/assets/valuation?asOf=2026-09-18"
        ];

    [GeneratedRegex("data-state=\"CURRENT\"", RegexOptions.CultureInvariant)]
    private static partial Regex StateBadgePattern();

    [GeneratedRegex(
        "href=\"(/assets/observations\\?series=[^\"]*cursor=[^\"]+)\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex NextLinkPattern();
}
