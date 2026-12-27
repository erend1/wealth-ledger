using WealthLedger.Application.Common;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Navigation;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// The scope choices and sanitized failure handling shared by the market
/// observation and dated valuation pages.
/// </summary>
public abstract class MarketReferencePageModel : ReadyPageModel
{
    protected MarketReferencePageModel(
        ReadyHouseholdResolver householdResolver,
        ScopeChoiceLoader choiceLoader,
        UiText text)
        : base(householdResolver, text)
    {
        ChoiceLoader = choiceLoader
            ?? throw new ArgumentNullException(nameof(choiceLoader));
    }

    protected ScopeChoiceLoader ChoiceLoader { get; }

    public ScopeChoices? Choices { get; private set; }

    // The state card's title and way back differ between the two workflows.
    public virtual string UnavailableTitleKey => "MarketObservations_UnavailableTitle";

    public virtual string BackPage => "/Assets/Observations";

    public virtual string BackLinkKey => "MarketObservations_BackLink";

    /// <summary>
    /// Resolves the Ready household and loads the scope choices. Returns
    /// false when the page must render a state instead of its content.
    /// </summary>
    protected async Task<bool> PrepareAsync(
        bool withCurrencies,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!await ResolveHouseholdAsync(cancellationToken))
            {
                return false;
            }

            Choices = withCurrencies
                ? await ChoiceLoader.LoadWithCurrenciesAsync(HouseholdId, cancellationToken)
                : await ChoiceLoader.LoadAsync(HouseholdId, cancellationToken);
            return true;
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            Unavailable();
            return false;
        }
    }

    /// <summary>
    /// True for a failed or untrustworthy read of the local data.
    /// </summary>
    /// <remarks>
    /// The stores do not wrap a failed SQLite call, an unknown stored code, a
    /// malformed stored value or a receipt from a newer version, so their
    /// exception types are named here, as the API does. The list is broad:
    /// guard only Application calls with it, never presentation code.
    /// </remarks>
    protected static bool IsUnavailable(Exception exception)
        => exception is MarketObservationPersistenceException
            or NavigationPersistenceException
            or NavigationRequestException
            or HouseholdNotFoundException
            or System.Data.Common.DbException
            or InvalidOperationException
            or FormatException
            or NotSupportedException;
}
