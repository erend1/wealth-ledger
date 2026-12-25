using System.Text;
using WealthLedger.Application.Evidence;
using WealthLedger.Application.Inventory;
using WealthLedger.Application.LedgerSearch;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Navigation;
using WealthLedger.Application.Reconciliation;
using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Application.Tests.Common;

/// <summary>
/// Pins the exact cursor text of every family. The literals were produced
/// outside this code base from the JSON payload shapes, so a cursor issued by
/// an earlier build stays valid for as long as these tests pass unchanged.
/// </summary>
public sealed class CursorCompatibilityTests
{
    private const string HouseholdsCursor =
        "eyJ2IjoxLCJyIjoiSE9VU0VIT0xEUyIsImgiOm51bGwsImYiOm51bGwsInQiOiIyMDI2LTA5LTAy"
        + "VDA4OjE1OjMwLjEyMzQ1NjdcdTAwMkIwMDowMCIsImMiOm51bGwsImkiOiIyMDAwMDAwMC0wMDAw"
        + "LTAwMDAtMDAwMC0wMDAwMDAwMDAwMDIifQ";

    private const string HouseholdMembersCursor =
        "eyJ2IjoxLCJyIjoiSE9VU0VIT0xEX01FTUJFUlMiLCJoIjoiMTAwMDAwMDAtMDAwMC0wMDAwLTAw"
        + "MDAtMDAwMDAwMDAwMDAxIiwiZiI6ZmFsc2UsInQiOiIyMDI2LTA5LTAyVDA4OjE1OjMwLjEyMzQ1"
        + "NjdcdTAwMkIwMDowMCIsImMiOm51bGwsImkiOiIyMDAwMDAwMC0wMDAwLTAwMDAtMDAwMC0wMDAw"
        + "MDAwMDAwMDIifQ";

    private const string AssetsCursor =
        "eyJ2IjoxLCJyIjoiQVNTRVRTIiwiaCI6bnVsbCwiZiI6dHJ1ZSwidCI6bnVsbCwiYyI6IkZVTkRf"
        + "QS0xIiwiaSI6IjIwMDAwMDAwLTAwMDAtMDAwMC0wMDAwLTAwMDAwMDAwMDAwMiJ9";

    private const string CurrenciesCursor =
        "eyJ2IjoxLCJyIjoiQ1VSUkVOQ0lFUyIsImgiOm51bGwsImYiOm51bGwsInQiOm51bGwsImMiOiJU"
        + "UlkiLCJpIjpudWxsfQ";

    private const string RecentLedgerCursor =
        "eyJ2IjoxLCJyIjoiUkVDRU5UX0xFREdFUl9UUkFOU0FDVElPTlMiLCJoIjoiMTAwMDAwMDAtMDAw"
        + "MC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAxIiwiZiI6bnVsbCwidCI6IjIwMjYtMDktMDJUMDg6MTU6"
        + "MzAuMTIzNDU2N1x1MDAyQjAwOjAwIiwiYyI6bnVsbCwiaSI6IjIwMDAwMDAwLTAwMDAtMDAwMC0w"
        + "MDAwLTAwMDAwMDAwMDAwMiJ9";

    private const string LedgerSearchCursor =
        "eyJ2IjoxLCJyIjoiTEVER0VSX1NFQVJDSCIsImgiOiIxMDAwMDAwMC0wMDAwLTAwMDAtMDAwMC0w"
        + "MDAwMDAwMDAwMDEiLCJmIjoiMDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWYwMTIzNDU2"
        + "Nzg5YWJjZGVmMDEyMzQ1Njc4OWFiY2RlZiIsImQiOiIyMDI2LTA5LTAxIiwicCI6IjIwMjYtMDkt"
        + "MDJUMDg6MTU6MzAuMTIzNDU2N1x1MDAyQjAwOjAwIiwiaSI6IjIwMDAwMDAwLTAwMDAtMDAwMC0w"
        + "MDAwLTAwMDAwMDAwMDAwMiJ9";

    private const string InventoryCursor =
        "eyJ2IjoxLCJyIjoiSU5WRU5UT1JZX0xPVFMiLCJoIjoiMTAwMDAwMDAtMDAwMC0wMDAwLTAwMDAt"
        + "MDAwMDAwMDAwMDAxIiwiZiI6IjAxMjM0NTY3ODlhYmNkZWYwMTIzNDU2Nzg5YWJjZGVmMDEyMzQ1"
        + "Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWYiLCJjIjoiRlVORF9BIiwiYSI6IjIwMjYtMDktMDEi"
        + "LCJpIjoiMjAwMDAwMDAtMDAwMC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAyIn0";

    private const string InventoryEscapedCursor =
        "eyJ2IjoxLCJyIjoiSU5WRU5UT1JZX0xPVFMiLCJoIjoiMTAwMDAwMDAtMDAwMC0wMDAwLTAwMDAt"
        + "MDAwMDAwMDAwMDAxIiwiZiI6IjAxMjM0NTY3ODlhYmNkZWYwMTIzNDU2Nzg5YWJjZGVmMDEyMzQ1"
        + "Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWYiLCJjIjoiXHUwMERDXHUwMDJCfn5-Pz8_IiwiYSI6"
        + "bnVsbCwiaSI6IjIwMDAwMDAwLTAwMDAtMDAwMC0wMDAwLTAwMDAwMDAwMDAwMiJ9";

    private const string EvidenceCursor =
        "eyJ2IjoxLCJyIjoiRVZJREVOQ0VfTElTVCIsImgiOiIxMDAwMDAwMC0wMDAwLTAwMDAtMDAwMC0w"
        + "MDAwMDAwMDAwMDEiLCJkIjoiMjAyNi0wOS0wMSIsImMiOiIyMDI2LTA5LTAyVDA4OjE1OjMwLjEy"
        + "MzQ1NjdcdTAwMkIwMDowMCIsImkiOiIyMDAwMDAwMC0wMDAwLTAwMDAtMDAwMC0wMDAwMDAwMDAw"
        + "MDIifQ";

    private const string ReconciliationCursor =
        "eyJ2IjoxLCJyIjoiUkVDT05DSUxJQVRJT05fUlVOX0xJU1QiLCJoIjoiMTAwMDAwMDAtMDAwMC0w"
        + "MDAwLTAwMDAtMDAwMDAwMDAwMDAxIiwiZSI6IjMwMDAwMDAwLTAwMDAtMDAwMC0wMDAwLTAwMDAw"
        + "MDAwMDAwMyIsImMiOiIyMDI2LTA5LTAyVDA4OjE1OjMwLjEyMzQ1NjdcdTAwMkIwMDowMCIsImki"
        + "OiIyMDAwMDAwMC0wMDAwLTAwMDAtMDAwMC0wMDAwMDAwMDAwMDIifQ";

    private const string ReconciliationUnfilteredCursor =
        "eyJ2IjoxLCJyIjoiUkVDT05DSUxJQVRJT05fUlVOX0xJU1QiLCJoIjoiMTAwMDAwMDAtMDAwMC0w"
        + "MDAwLTAwMDAtMDAwMDAwMDAwMDAxIiwiZSI6IiIsImMiOiIyMDI2LTA5LTAyVDA4OjE1OjMwLjEy"
        + "MzQ1NjdcdTAwMkIwMDowMCIsImkiOiIyMDAwMDAwMC0wMDAwLTAwMDAtMDAwMC0wMDAwMDAwMDAw"
        + "MDIifQ";

    private const string MarketObservationCursor =
        "eyJ2IjoxLCJyIjoiTUFSS0VUX09CU0VSVkFUSU9OX0hJU1RPUlkiLCJoIjoiMTAwMDAwMDAtMDAw"
        + "MC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAxIiwicyI6IkZVTkRfTkFWOjMwMDAwMDAwLTAwMDAtMDAw"
        + "MC0wMDAwLTAwMDAwMDAwMDAwMyIsImQiOiIyMDI2LTA5LTAxIiwiYyI6IjIwMjYtMDktMDJUMDg6"
        + "MTU6MzAuMTIzNDU2N1x1MDAyQjAwOjAwIiwiaSI6IjIwMDAwMDAwLTAwMDAtMDAwMC0wMDAwLTAw"
        + "MDAwMDAwMDAwMiJ9";

    private const string Fingerprint =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string OtherFingerprint =
        "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

    private static readonly Guid HouseholdId =
        Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid ItemId =
        Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid EvidenceId =
        Guid.Parse("30000000-0000-0000-0000-000000000003");
    private static readonly Guid OtherId =
        Guid.Parse("40000000-0000-0000-0000-000000000004");
    private static readonly DateOnly Date = new(2026, 9, 1);
    private static readonly DateTimeOffset Timestamp =
        new DateTimeOffset(2026, 9, 2, 8, 15, 30, TimeSpan.Zero)
            .AddTicks(1_234_567);

    private static readonly NavigationCreatedAtKey CreatedAtKey = new(Timestamp, ItemId);
    private static readonly NavigationCodeKey CodeKey = new("FUND_A-1", ItemId);
    private static readonly NavigationCurrencyKey CurrencyKey = new("TRY");
    private static readonly RecentLedgerNavigationKey RecentLedgerKey = new(Timestamp, ItemId);
    private static readonly LedgerSearchCursorKey SearchKey = new(Date, Timestamp, ItemId);
    private static readonly LotInventoryCursorKey LotKey = new("FUND_A", Date, ItemId);
    private static readonly LotInventoryCursorKey EscapedLotKey =
        new("\u00DC+~~~???", AcquiredOn: null, ItemId);
    private static readonly EvidenceCursorKey EvidenceKey = new(Date, Timestamp, ItemId);
    private static readonly ReconciliationRunCursorKey RunKey = new(Timestamp, ItemId);
    private static readonly MarketObservationCursorKey ObservationKey = new(Date, Timestamp, ItemId);
    private static readonly MarketSeries FundSeries =
        MarketSeries.Create(MarketSeriesKind.FundNav, EvidenceId);

    [Fact]
    public void Encode_ProducesThePinnedText()
    {
        Assert.Equal(
            HouseholdsCursor,
            NavigationCursorCodec.EncodeCreatedAt(
                NavigationCursorResources.Households, null, null, CreatedAtKey));
        Assert.Equal(
            HouseholdMembersCursor,
            NavigationCursorCodec.EncodeCreatedAt(
                NavigationCursorResources.HouseholdMembers, HouseholdId, false, CreatedAtKey));
        Assert.Equal(
            AssetsCursor,
            NavigationCursorCodec.EncodeCode(
                NavigationCursorResources.Assets, null, true, CodeKey));
        Assert.Equal(
            CurrenciesCursor,
            NavigationCursorCodec.EncodeCurrency(CurrencyKey));
        Assert.Equal(
            RecentLedgerCursor,
            NavigationCursorCodec.EncodeRecentLedger(HouseholdId, RecentLedgerKey));
        Assert.Equal(
            LedgerSearchCursor,
            LedgerSearchCursorCodec.Encode(HouseholdId, Fingerprint, SearchKey));
        Assert.Equal(
            InventoryCursor,
            LotInventoryCursorCodec.Encode(HouseholdId, Fingerprint, LotKey));
        Assert.Equal(
            InventoryEscapedCursor,
            LotInventoryCursorCodec.Encode(HouseholdId, Fingerprint, EscapedLotKey));
        Assert.Equal(
            EvidenceCursor,
            EvidenceCursorCodec.Encode(HouseholdId, EvidenceKey));
        Assert.Equal(
            ReconciliationCursor,
            ReconciliationCursorCodec.Encode(HouseholdId, EvidenceId, RunKey));
        Assert.Equal(
            ReconciliationUnfilteredCursor,
            ReconciliationCursorCodec.Encode(HouseholdId, null, RunKey));
        Assert.Equal(
            MarketObservationCursor,
            MarketObservationCursorCodec.Encode(HouseholdId, FundSeries, ObservationKey));
    }

    [Fact]
    public void PinnedInventoryText_CoversBothUrlSafeSubstitutions()
    {
        Assert.Contains('-', InventoryEscapedCursor);
        Assert.Contains('_', InventoryEscapedCursor);
    }

    [Fact]
    public void Decode_AcceptsThePinnedText()
    {
        Assert.Equal(
            CreatedAtKey,
            NavigationCursorCodec.DecodeCreatedAt(
                HouseholdsCursor, NavigationCursorResources.Households, null, null));
        Assert.Equal(
            CreatedAtKey,
            NavigationCursorCodec.DecodeCreatedAt(
                HouseholdMembersCursor,
                NavigationCursorResources.HouseholdMembers,
                HouseholdId,
                false));
        Assert.Equal(
            CodeKey,
            NavigationCursorCodec.DecodeCode(
                AssetsCursor, NavigationCursorResources.Assets, null, true));
        Assert.Equal(
            CurrencyKey,
            NavigationCursorCodec.DecodeCurrency(CurrenciesCursor));
        Assert.Equal(
            RecentLedgerKey,
            NavigationCursorCodec.DecodeRecentLedger(RecentLedgerCursor, HouseholdId));
        Assert.Equal(SearchKey, DecodeSearch(LedgerSearchCursor));
        Assert.Equal(LotKey, DecodeInventory(InventoryCursor));
        Assert.Equal(EscapedLotKey, DecodeInventory(InventoryEscapedCursor));
        Assert.Equal(EvidenceKey, DecodeEvidence(EvidenceCursor));
        Assert.Equal(RunKey, DecodeReconciliation(ReconciliationCursor));
        Assert.Equal(
            RunKey,
            ReconciliationCursorCodec.Decode(
                ReconciliationUnfilteredCursor, HouseholdId, null));
        Assert.Equal(ObservationKey, DecodeMarketObservation(MarketObservationCursor));
    }

    [Fact]
    public void Decode_MalformedTextKeepsEachFamilyErrorCode()
    {
        string[] malformed =
        [
            "",
            " ",
            "not a cursor",
            "not+a/cursor",
            "AAAA=",
            "\u0130AAA",
            // One character past a full group is never valid Base64.
            "AAAAA",
            // A lone 0xFF byte, then a truncated two-byte sequence.
            "_w",
            EncodeBytes([(byte)'"', 0xC3, (byte)'"']),
            EncodeText("\uFEFF{}"),
            EncodeText("{"),
            EncodeText("null"),
            EncodeText("{\"unexpected\":1}")
        ];

        foreach (var cursor in malformed)
        {
            AssertInvalidInEveryFamily(_ => cursor);
        }
    }

    [Fact]
    public void Decode_EnforcesEachFamilyLengthLimit()
    {
        // Trailing JSON white space is legal, so padding reaches the exact
        // decoded limit with a cursor that is otherwise valid.
        Assert.Equal(CreatedAtKey, DecodeNavigation(Pad(HouseholdsCursor, 768)));
        Assert.Equal(SearchKey, DecodeSearch(Pad(LedgerSearchCursor, 768)));
        Assert.Equal(LotKey, DecodeInventory(Pad(InventoryCursor, 2_048)));
        Assert.Equal(EvidenceKey, DecodeEvidence(Pad(EvidenceCursor, 384)));
        Assert.Equal(RunKey, DecodeReconciliation(Pad(ReconciliationCursor, 384)));
        Assert.Equal(
            ObservationKey,
            DecodeMarketObservation(Pad(MarketObservationCursor, 384)));

        AssertInvalidInEveryFamily(
            family => family switch
            {
                Family.Navigation => Pad(HouseholdsCursor, 769),
                Family.LedgerSearch => Pad(LedgerSearchCursor, 769),
                Family.Inventory => Pad(InventoryCursor, 2_049),
                Family.Evidence => Pad(EvidenceCursor, 385),
                Family.MarketObservation => Pad(MarketObservationCursor, 385),
                _ => Pad(ReconciliationCursor, 385)
            });
        AssertInvalidInEveryFamily(_ => new string('A', 2_817));
    }

    [Fact]
    public void Decode_WrongHouseholdOrFilterKeepsEachFamilyErrorCode()
    {
        AssertNavigationMismatch(
            () => NavigationCursorCodec.DecodeCreatedAt(
                HouseholdMembersCursor,
                NavigationCursorResources.HouseholdMembers,
                OtherId,
                false));
        AssertNavigationMismatch(
            () => NavigationCursorCodec.DecodeCreatedAt(
                HouseholdMembersCursor,
                NavigationCursorResources.HouseholdMembers,
                HouseholdId,
                true));
        AssertNavigationMismatch(
            () => NavigationCursorCodec.DecodeCode(
                AssetsCursor, NavigationCursorResources.Assets, null, false));
        AssertNavigationMismatch(
            () => NavigationCursorCodec.DecodeRecentLedger(RecentLedgerCursor, OtherId));

        foreach (var (household, fingerprint) in new[]
                 {
                     (OtherId, Fingerprint),
                     (HouseholdId, OtherFingerprint)
                 })
        {
            Assert.Equal(
                LedgerSearchRequestException.CursorScopeMismatchCode,
                Assert.Throws<LedgerSearchRequestException>(
                    () => LedgerSearchCursorCodec.Decode(
                        LedgerSearchCursor, household, fingerprint)).ErrorCode);
            Assert.Equal(
                InventoryRequestException.CursorScopeMismatchCode,
                Assert.Throws<InventoryRequestException>(
                    () => LotInventoryCursorCodec.Decode(
                        InventoryCursor, household, fingerprint)).ErrorCode);
        }

        Assert.Equal(
            EvidenceErrorCodes.CursorScopeMismatch,
            Assert.Throws<EvidenceException>(
                () => EvidenceCursorCodec.Decode(EvidenceCursor, OtherId)).ErrorCode);

        foreach (var (household, evidence) in new (Guid, Guid?)[]
                 {
                     (OtherId, EvidenceId),
                     (HouseholdId, OtherId),
                     (HouseholdId, null)
                 })
        {
            Assert.Equal(
                ReconciliationErrorCodes.CursorScopeMismatch,
                Assert.Throws<ReconciliationException>(
                    () => ReconciliationCursorCodec.Decode(
                        ReconciliationCursor, household, evidence)).ErrorCode);
        }

        foreach (var (household, series) in new[]
                 {
                     (OtherId, FundSeries),
                     (HouseholdId, MarketSeries.Create(MarketSeriesKind.FundNav, OtherId)),
                     (HouseholdId, MarketSeries.Create(MarketSeriesKind.EquityClose, EvidenceId))
                 })
        {
            Assert.Equal(
                MarketObservationErrorCodes.CursorScopeMismatch,
                Assert.Throws<MarketObservationException>(
                    () => MarketObservationCursorCodec.Decode(
                        MarketObservationCursor, household, series)).ErrorCode);
        }
    }

    private static void AssertInvalidInEveryFamily(Func<Family, string> cursorFor)
    {
        Assert.Equal(
            NavigationRequestException.CursorInvalidCode,
            Assert.Throws<NavigationRequestException>(
                () => DecodeNavigation(cursorFor(Family.Navigation))).ErrorCode);
        Assert.Equal(
            LedgerSearchRequestException.CursorInvalidCode,
            Assert.Throws<LedgerSearchRequestException>(
                () => DecodeSearch(cursorFor(Family.LedgerSearch))).ErrorCode);
        Assert.Equal(
            InventoryRequestException.CursorInvalidCode,
            Assert.Throws<InventoryRequestException>(
                () => DecodeInventory(cursorFor(Family.Inventory))).ErrorCode);
        Assert.Equal(
            EvidenceErrorCodes.CursorInvalid,
            Assert.Throws<EvidenceException>(
                () => DecodeEvidence(cursorFor(Family.Evidence))).ErrorCode);
        Assert.Equal(
            ReconciliationErrorCodes.CursorInvalid,
            Assert.Throws<ReconciliationException>(
                () => DecodeReconciliation(cursorFor(Family.Reconciliation))).ErrorCode);
        Assert.Equal(
            MarketObservationErrorCodes.CursorInvalid,
            Assert.Throws<MarketObservationException>(
                () => DecodeMarketObservation(cursorFor(Family.MarketObservation))).ErrorCode);
    }

    private static void AssertNavigationMismatch(Func<object?> decode)
        => Assert.Equal(
            NavigationRequestException.CursorScopeMismatchCode,
            Assert.Throws<NavigationRequestException>(decode).ErrorCode);

    private static NavigationCreatedAtKey? DecodeNavigation(string cursor)
        => NavigationCursorCodec.DecodeCreatedAt(
            cursor, NavigationCursorResources.Households, null, null);

    private static LedgerSearchCursorKey? DecodeSearch(string cursor)
        => LedgerSearchCursorCodec.Decode(cursor, HouseholdId, Fingerprint);

    private static LotInventoryCursorKey? DecodeInventory(string cursor)
        => LotInventoryCursorCodec.Decode(cursor, HouseholdId, Fingerprint);

    private static EvidenceCursorKey? DecodeEvidence(string cursor)
        => EvidenceCursorCodec.Decode(cursor, HouseholdId);

    private static ReconciliationRunCursorKey? DecodeReconciliation(string cursor)
        => ReconciliationCursorCodec.Decode(cursor, HouseholdId, EvidenceId);

    private static MarketObservationCursorKey? DecodeMarketObservation(string cursor)
        => MarketObservationCursorCodec.Decode(cursor, HouseholdId, FundSeries);

    private static string Pad(string cursor, int decodedLength)
    {
        var base64 = cursor.Replace('-', '+').Replace('_', '/');
        var json = Encoding.UTF8.GetString(
            Convert.FromBase64String(
                base64.PadRight((base64.Length + 3) / 4 * 4, '=')));
        return EncodeText(json.PadRight(decodedLength));
    }

    private static string EncodeText(string text)
        => EncodeBytes(Encoding.UTF8.GetBytes(text));

    private static string EncodeBytes(byte[] bytes)
        => Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private enum Family
    {
        Navigation,
        LedgerSearch,
        Inventory,
        Evidence,
        Reconciliation,
        MarketObservation
    }
}
