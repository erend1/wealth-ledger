using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using WealthLedger.Application.LocalData;
using WealthLedger.Application.MarketReference;
using WealthLedger.UI.Hosting;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// Picks one market series and reads every revision recorded for it.
/// </summary>
[LocalStartupPage(
    supportsPost: false,
    LocalStartupMode.Ready,
    NoStore = true)]
public sealed class ObservationsModel : MarketObservationPageModel
{
    private readonly ListMarketObservationHistoryUseCase _listHistory;

    public ObservationsModel(
        ReadyHouseholdResolver householdResolver,
        ScopeChoiceLoader choiceLoader,
        GetMarketObservationUseCase get,
        ListMarketObservationHistoryUseCase listHistory,
        MarketObservationPresenter presenter,
        UiText text)
        : base(householdResolver, choiceLoader, get, presenter, text)
    {
        _listHistory = listHistory
            ?? throw new ArgumentNullException(nameof(listHistory));
    }

    [BindProperty(SupportsGet = true, Name = "series")]
    public string? Series { get; set; }

    [BindProperty(SupportsGet = true, Name = "cursor")]
    public string? Cursor { get; set; }

    public SeriesDisplay? Selected { get; private set; }

    public IReadOnlyList<ObservationRowDisplay> Rows { get; private set; } = [];

    public string? NextCursor { get; private set; }

    public SeriesPicker Picker
        => new(
            "/Assets/Observations",
            MarketSeriesOptions.Build(Choices!, BaseCurrencyCode, Text),
            Selected?.Token,
            Text["MarketObservations_ShowHistory"]);

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (!await PrepareAsync(withCurrencies: true, cancellationToken)
            || string.IsNullOrEmpty(Series))
        {
            return Page();
        }

        if (!MarketSeriesSelection.TryParse(Series, out var selection))
        {
            ModelState.AddModelError("series", Text["MarketObservation_Validation_Series"]);
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return Page();
        }

        MarketObservationHistoryPage history;

        try
        {
            history = await _listHistory.ExecuteAsync(
                new ListMarketObservationHistoryQuery(
                    HouseholdId,
                    selection!.ToInput(),
                    string.IsNullOrEmpty(Cursor) ? null : Cursor),
                cancellationToken);
            Selected = PresentSeries(
                selection.Series,
                await FindAssetAsync(selection.Series, cancellationToken));
        }
        catch (MarketObservationException exception)
            when (exception.ErrorCode is MarketObservationErrorCodes.CursorInvalid
                  or MarketObservationErrorCodes.CursorScopeMismatch)
        {
            InvalidNavigation();
            return Page();
        }
        catch (MarketObservationException exception)
            when (exception.Category == MarketObservationErrorCategory.NotFound)
        {
            MarkNotFound(MarketReferenceErrorText.ResourceKey(exception.ErrorCode));
            return Page();
        }
        catch (MarketObservationException exception)
        {
            AddFormError(exception);
            return Page();
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            Unavailable();
            return Page();
        }

        Rows = history.Items.Select(Presenter.PresentRow).ToArray();
        NextCursor = history.NextCursor;

        return Page();
    }
}
