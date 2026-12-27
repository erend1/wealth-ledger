using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using WealthLedger.Application.Common;
using WealthLedger.Application.LocalData;
using WealthLedger.Application.MarketReference;
using WealthLedger.UI.Hosting;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// Records the first observation of one series and date, also as the second
/// step of a correction.
/// </summary>
/// <remarks>
/// This is one explicit step. A page-issued retry key makes a double submit
/// return the first record, and the use case decides that before any date or
/// slot check, so the page never refuses a command it can hand over.
/// </remarks>
[AutoValidateAntiforgeryToken]
[LocalStartupPage(
    supportsPost: true,
    LocalStartupMode.Ready,
    NoStore = true)]
public sealed class NewObservationModel : MarketObservationPageModel
{
    private readonly RecordMarketObservationUseCase _record;
    private readonly ListMarketObservationHistoryUseCase _listHistory;
    private readonly PresentationCulture _presentationCulture;
    private readonly TimeProvider _timeProvider;

    public NewObservationModel(
        ReadyHouseholdResolver householdResolver,
        ScopeChoiceLoader choiceLoader,
        GetMarketObservationUseCase get,
        RecordMarketObservationUseCase record,
        ListMarketObservationHistoryUseCase listHistory,
        MarketObservationPresenter presenter,
        UiText text,
        PresentationCulture presentationCulture,
        TimeProvider timeProvider)
        : base(householdResolver, choiceLoader, get, presenter, text)
    {
        _record = record ?? throw new ArgumentNullException(nameof(record));
        _listHistory = listHistory
            ?? throw new ArgumentNullException(nameof(listHistory));
        _presentationCulture = presentationCulture
            ?? throw new ArgumentNullException(nameof(presentationCulture));
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    [BindProperty]
    public NewObservationForm Input { get; set; } = new();

    /// <summary>The series being recorded, or null while one is chosen.</summary>
    public SeriesDisplay? Selected { get; private set; }

    public QuoteFields? Fields { get; private set; }

    public CorrectionDisplay? Correction { get; private set; }

    public bool SlotOccupied { get; private set; }

    /// <summary>
    /// The current revision of the occupied date, when the first history page
    /// holds it.
    /// </summary>
    public Guid? ExistingObservationId { get; private set; }

    public string Today
        => OperatingDate.Today(_timeProvider).ToString("yyyy-MM-dd");

    public SeriesPicker Picker
        => new(
            "/Assets/NewObservation",
            MarketSeriesOptions.Build(Choices!, BaseCurrencyCode, Text),
            Selected: null,
            Text["NewMarketObservation_ChooseSeries"],
            SelectedDate,
            Input.Corrects);

    /// <summary>
    /// The entered date for a link or query, or null while it is not a date.
    /// </summary>
    public string? SelectedDate
        => MarketObservationFormMapper.TryParseDate(Input.EffectiveDate, out var date)
            ? date.ToString("yyyy-MM-dd")
            : null;

    public async Task<IActionResult> OnGetAsync(
        string? series,
        string? date,
        string? corrects,
        CancellationToken cancellationToken)
    {
        if (!await PrepareAsync(withCurrencies: true, cancellationToken)
            || !await LoadCorrectionAsync(corrects, cancellationToken))
        {
            return Page();
        }

        var today = OperatingDate.Today(_timeProvider);

        Input.EffectiveDate =
            MarketObservationFormMapper.TryParseDate(date, out var requested)
            && requested <= today
                ? requested.ToString("yyyy-MM-dd")
                : null;

        if (string.IsNullOrEmpty(series))
        {
            return Page();
        }

        if (!MarketSeriesSelection.TryParse(series, out var selection))
        {
            AddSeriesError(StatusCodes.Status400BadRequest);
            return Page();
        }

        try
        {
            // The history read applies the household's series rules, so a
            // series that cannot be recorded is refused before the form.
            _ = await _listHistory.ExecuteAsync(
                new ListMarketObservationHistoryQuery(
                    HouseholdId,
                    selection!.ToInput()),
                cancellationToken);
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

        if (await SelectAsync(selection, cancellationToken) is null)
        {
            return Page();
        }

        // A correction usually keeps the old date or needs another past one,
        // so today is not offered where it could be confirmed by accident.
        if (Correction is null)
        {
            Input.EffectiveDate ??= Today;
        }

        Input.IdempotencyKey = Guid.NewGuid().ToString("D");

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!await PrepareAsync(withCurrencies: true, cancellationToken)
            || !await LoadCorrectionAsync(Input.Corrects, cancellationToken))
        {
            return Page();
        }

        // Binding records entries under property names; the messages below
        // are keyed by the ids of the controls they name.
        ModelState.Clear();

        if (!MarketSeriesSelection.TryParse(Input.Series, out var selection))
        {
            AddSeriesError(StatusCodes.Status422UnprocessableEntity);
            return Page();
        }

        if (await SelectAsync(selection!, cancellationToken) is not { } quoteCurrency)
        {
            return Page();
        }

        if (!MarketObservationFormMapper.TryMapRecord(
                Input,
                HouseholdId,
                selection!,
                quoteCurrency,
                OperatingDate.Today(_timeProvider),
                _timeProvider.GetUtcNow(),
                _presentationCulture.DisplayTimeZone,
                out var command,
                out var idempotencyKey,
                out var errors))
        {
            AddFieldErrors(nameof(Input), errors);
            return Page();
        }

        var (observationId, refusalCode) = await ExecuteAsync(
            () => _record.ExecuteAsync(idempotencyKey!, command!, cancellationToken));

        if (observationId is Guid recorded)
        {
            return RedirectToPage(
                "/Assets/Observation",
                new
                {
                    observationId = recorded.ToString("D"),
                    corrects = Input.Corrects
                });
        }

        if (refusalCode == MarketObservationErrorCodes.SlotOccupied)
        {
            SlotOccupied = true;
            ExistingObservationId = await FindOccupantAsync(command!, cancellationToken);
        }

        return Page();
    }

    /// <summary>
    /// Shows the entry form for a series and returns its quote currency, or
    /// null after recording why the series cannot be quoted.
    /// </summary>
    private async Task<string?> SelectAsync(
        MarketSeriesSelection selection,
        CancellationToken cancellationToken)
    {
        var series = selection.Series;

        try
        {
            var asset = await FindAssetAsync(series, cancellationToken);

            if (series.AssetId is not null && asset is null)
            {
                MarkNotFound(MarketReferenceErrorText.ResourceKey(
                    MarketObservationErrorCodes.SeriesNotFound));
                return null;
            }

            if (QuoteCurrency(series, asset) is not { } quoteCurrency)
            {
                AddFormError(
                    MarketReferenceErrorText.ResourceKey(
                        MarketObservationErrorCodes.SeriesUnsupported),
                    StatusCodes.Status422UnprocessableEntity);
                return null;
            }

            Input.Series = selection.Token;
            Selected = PresentSeries(series, asset);
            Fields = new QuoteFields(
                nameof(Input),
                Input,
                series.Kind,
                Selected.QuoteBasis);

            return quoteCurrency;
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            Unavailable();
            return null;
        }
    }

    /// <summary>
    /// Keeps a correction link only when it names a withdrawal. Returns false
    /// when the local data cannot be read.
    /// </summary>
    private async Task<bool> LoadCorrectionAsync(
        string? corrects,
        CancellationToken cancellationToken)
    {
        Input.Corrects = null;

        try
        {
            if (await FindWithdrawalAsync(corrects, cancellationToken)
                is { Observation: { } withdrawal })
            {
                var asset = await FindAssetAsync(withdrawal.Series, cancellationToken);

                Input.Corrects = withdrawal.Id.ToString("D");
                Correction = Presenter.PresentCorrection(
                    withdrawal,
                    PresentSeries(withdrawal.Series, asset));
            }

            return true;
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            Unavailable();
            return false;
        }
    }

    /// <summary>
    /// The refusal carries no identity, so the occupant is looked up in the
    /// newest page. Without it, the page still links to the whole history.
    /// </summary>
    private async Task<Guid?> FindOccupantAsync(
        RecordMarketObservationCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var history = await _listHistory.ExecuteAsync(
                new ListMarketObservationHistoryQuery(HouseholdId, command.Series),
                cancellationToken);

            return history.Items
                .FirstOrDefault(revision =>
                    revision.IsCurrent
                    && revision.Observation.EffectiveDate == command.EffectiveDate)
                ?.Observation.Id;
        }
        catch (Exception exception)
            when (exception is MarketObservationException || IsUnavailable(exception))
        {
            return null;
        }
    }

    private void AddSeriesError(int statusCode)
    {
        ModelState.AddModelError("series", Text["MarketObservation_Validation_Series"]);
        Response.StatusCode = statusCode;
    }
}
