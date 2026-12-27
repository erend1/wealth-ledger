using System.Numerics;
using WealthLedger.Application.Inventory;
using WealthLedger.Domain.Assets;
using WealthLedger.Domain.ValueObjects;

namespace WealthLedger.Application.Valuation;

/// <summary>
/// The exact signed holding of one asset in a valuation scope.
/// </summary>
/// <param name="FineWeightRaw">
/// Gross raw E8 grams times fineness ppm, summed over lots without rounding;
/// present only for physical gold.
/// </param>
internal sealed record ValuationHolding(
    Guid AssetId,
    string AssetCode,
    string AssetName,
    AssetType AssetType,
    AssetUnit AssetBaseUnit,
    CurrencyCode? AssetBaseCurrency,
    bool AssetIsActive,
    long QuantityRawE8,
    BigInteger? FineWeightRaw)
{
    /// <summary>What a price multiplies: fine weight for gold.</summary>
    internal BigInteger Exposure => FineWeightRaw ?? QuantityRawE8;
}

/// <summary>
/// Nets the M010 as-of inventory to one holding per asset.
/// </summary>
internal sealed class ValuationHoldingDerivation
{
    private readonly ListPositionInventoryUseCase _positions;
    private readonly ListLotInventoryUseCase _lots;

    internal ValuationHoldingDerivation(IInventoryReadStore inventoryReadStore)
    {
        _positions = new ListPositionInventoryUseCase(inventoryReadStore);
        _lots = new ListLotInventoryUseCase(inventoryReadStore);
    }

    /// <summary>
    /// Returns the holdings with a nonzero quantity, by asset code. Gold also
    /// stays when its gross weight nets to zero but its fine weight does not.
    /// </summary>
    internal async Task<IReadOnlyList<ValuationHolding>> DeriveAsync(
        Guid householdId,
        Guid? portfolioId,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        // Zero positions are kept because they can hide fine-weight exposure.
        var positions = await _positions.DeriveAsync(
            new ListPositionInventoryQuery(
                householdId,
                portfolioId,
                AsOf: asOf,
                IncludeZero: true),
            cancellationToken);
        var fineWeights = positions.Items.Any(IsPhysicalGold)
            ? await DeriveFineWeightsAsync(
                positions,
                householdId,
                portfolioId,
                asOf,
                cancellationToken)
            : [];
        var holdings = new List<ValuationHolding>();

        foreach (var group in positions.Items.GroupBy(item => item.AssetId))
        {
            var asset = group.First();
            var quantityRawE8 = 0L;

            foreach (var item in group)
            {
                quantityRawE8 = checked(quantityRawE8 + item.QuantityRawE8);
            }

            BigInteger? fineWeightRaw = IsPhysicalGold(asset)
                ? fineWeights.GetValueOrDefault(asset.AssetId)
                : null;

            if (quantityRawE8 == 0 && (fineWeightRaw ?? 0).IsZero)
            {
                continue;
            }

            holdings.Add(
                new ValuationHolding(
                    asset.AssetId,
                    asset.AssetCode,
                    asset.AssetName,
                    asset.AssetType,
                    asset.AssetBaseUnit,
                    ToStoredCurrency(asset.AssetBaseCurrencyCode),
                    asset.AssetIsActive,
                    quantityRawE8,
                    fineWeightRaw));
        }

        return holdings
            .OrderBy(holding => holding.AssetCode, StringComparer.Ordinal)
            .ThenBy(holding => holding.AssetId)
            .ToArray();
    }

    private async Task<Dictionary<Guid, BigInteger>> DeriveFineWeightsAsync(
        PositionInventory positions,
        Guid householdId,
        Guid? portfolioId,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        // A lot at global zero can still be held in one portfolio and owed in
        // another, so exhausted lots are included.
        var lots = await _lots.DeriveAllAsync(
            new ListLotInventoryQuery(
                householdId,
                portfolioId,
                AsOf: asOf,
                IncludeExhausted: true),
            cancellationToken);
        var fineWeights = new Dictionary<Guid, BigInteger>();
        var unmatched = positions.Items
            .Where(IsPhysicalGold)
            .ToDictionary(
                item => (item.PortfolioId, item.AccountId, item.AssetId),
                item => (BigInteger)item.QuantityRawE8);

        foreach (var lot in lots.Items)
        {
            if (lot.PhysicalGold is not { } gold)
            {
                continue;
            }

            // A matching lot carries its custody in every portfolio.
            foreach (var custody in lot.Custody.Where(
                         item => portfolioId is null
                                 || item.PortfolioId == portfolioId))
            {
                var scope = (custody.PortfolioId, custody.AccountId, lot.AssetId);

                unmatched[scope] =
                    unmatched.GetValueOrDefault(scope) - custody.QuantityRawE8;
                fineWeights[lot.AssetId] =
                    fineWeights.GetValueOrDefault(lot.AssetId)
                    + (BigInteger)custody.QuantityRawE8 * gold.FinenessPpm;
            }
        }

        // Every gold position must be explained exactly by its lots, or its
        // fine weight would be wrong without any sign of it.
        return unmatched.Values.All(difference => difference.IsZero)
            ? fineWeights
            : throw ValuationException.InputInconsistent();
    }

    // A malformed stored code is not the caller's fault, so it must not
    // surface as an argument error.
    private static CurrencyCode? ToStoredCurrency(string? code)
    {
        try
        {
            return code is null ? null : new CurrencyCode(code);
        }
        catch (ArgumentException exception)
        {
            throw ValuationException.InputInconsistent(exception);
        }
    }

    private static bool IsPhysicalGold(PositionInventoryItem item)
        => item.AssetType == AssetType.PhysicalGold;
}
