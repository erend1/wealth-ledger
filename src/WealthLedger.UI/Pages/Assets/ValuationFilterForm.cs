using WealthLedger.Application.Valuation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>The raw dated valuation query string.</summary>
public sealed class ValuationFilterForm
{
    public string? AsOf { get; set; }

    public string? PortfolioId { get; set; }
}

public static class ValuationFilterMapper
{
    /// <summary>
    /// Requires an explicit date. The use case decides whether it is in the
    /// future and whether the portfolio belongs to the household.
    /// </summary>
    public static bool TryMap(
        ValuationFilterForm form,
        Guid householdId,
        out DatedValuationQuery? query,
        out IReadOnlyList<InventoryFilterError> errors)
    {
        ArgumentNullException.ThrowIfNull(form);

        var found = new List<InventoryFilterError>();
        Guid? portfolioId = null;

        if (!MarketObservationFormMapper.TryParseDate(form.AsOf, out var asOf))
        {
            found.Add(new InventoryFilterError(
                nameof(form.AsOf),
                "Assets_Validation_Date"));
        }

        if (!string.IsNullOrWhiteSpace(form.PortfolioId))
        {
            if (Guid.TryParseExact(form.PortfolioId.Trim(), "D", out var parsed)
                && parsed != Guid.Empty)
            {
                portfolioId = parsed;
            }
            else
            {
                found.Add(new InventoryFilterError(
                    nameof(form.PortfolioId),
                    "Assets_Validation_Selection"));
            }
        }

        errors = found;
        query = found.Count == 0
            ? new DatedValuationQuery(householdId, asOf, portfolioId)
            : null;
        return query is not null;
    }
}
