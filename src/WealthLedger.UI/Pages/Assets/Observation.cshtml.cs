using Microsoft.AspNetCore.Mvc;
using WealthLedger.Application.LocalData;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.MarketReference;
using WealthLedger.UI.Hosting;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// One recorded revision with its provenance and neighbours, and the two ways
/// to correct it.
/// </summary>
/// <remarks>
/// Whether a revision is current only decides which forms are shown. A
/// submitted command always reaches its use case, because a double submit of
/// an accepted command arrives when the revision is no longer current and must
/// still be answered with the first result.
/// </remarks>
[AutoValidateAntiforgeryToken]
[LocalStartupPage(
    supportsPost: true,
    LocalStartupMode.Ready,
    NoStore = true)]
public sealed class ObservationModel : MarketObservationPageModel
{
    private readonly ReplaceMarketObservationUseCase _replace;
    private readonly WithdrawMarketObservationUseCase _withdraw;
    private readonly PresentationCulture _presentationCulture;
    private readonly TimeProvider _timeProvider;

    private MarketObservationRevision? _revision;
    private string? _quoteCurrency;

    public ObservationModel(
        ReadyHouseholdResolver householdResolver,
        ScopeChoiceLoader choiceLoader,
        GetMarketObservationUseCase get,
        ReplaceMarketObservationUseCase replace,
        WithdrawMarketObservationUseCase withdraw,
        MarketObservationPresenter presenter,
        UiText text,
        PresentationCulture presentationCulture,
        TimeProvider timeProvider)
        : base(householdResolver, choiceLoader, get, presenter, text)
    {
        _replace = replace ?? throw new ArgumentNullException(nameof(replace));
        _withdraw = withdraw ?? throw new ArgumentNullException(nameof(withdraw));
        _presentationCulture = presentationCulture
            ?? throw new ArgumentNullException(nameof(presentationCulture));
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    [BindProperty(SupportsGet = true)]
    public Guid ObservationId { get; set; }

    [BindProperty]
    public ReplaceObservationForm Replace { get; set; } = new();

    [BindProperty]
    public WithdrawObservationForm Withdraw { get; set; } = new();

    public ObservationDetailDisplay? Detail { get; private set; }

    public CorrectionDisplay? Correction { get; private set; }

    public QuoteFields ReplaceFields
        => new(
            nameof(Replace),
            Replace,
            _revision!.Observation.Series.Kind,
            Detail!.Series.QuoteBasis);

    public async Task<IActionResult> OnGetAsync(
        string? corrects,
        CancellationToken cancellationToken)
    {
        if (!await LoadRevisionAsync(cancellationToken))
        {
            return Page();
        }

        try
        {
            await LoadCorrectionAsync(corrects, cancellationToken);
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            Unavailable();
            return Page();
        }

        // Only the source is offered again. A prefilled price could be
        // confirmed by accident, and the reason is new each time.
        Replace.SourceCode = _revision!.Observation.Source?.Code;
        Replace.SourceLabel = _revision.Observation.Source?.Label;

        return FormPage();
    }

    public async Task<IActionResult> OnPostReplaceAsync(
        CancellationToken cancellationToken)
    {
        if (!await LoadRevisionAsync(cancellationToken))
        {
            return Page();
        }

        // Binding records entries under property names; the messages below
        // are keyed by the ids of the controls they name.
        ModelState.Clear();

        if (!MarketObservationFormMapper.TryMapReplace(
                Replace,
                HouseholdId,
                ObservationId,
                _revision!.Observation.Series.QuoteUnit,
                _quoteCurrency!,
                _timeProvider.GetUtcNow(),
                _presentationCulture.DisplayTimeZone,
                out var command,
                out var idempotencyKey,
                out var errors))
        {
            AddFieldErrors(nameof(Replace), errors);
            return FormPage();
        }

        var (observationId, refusalCode) = await ExecuteAsync(
            () => _replace.ExecuteAsync(idempotencyKey!, command!, cancellationToken));

        return observationId is Guid recorded
            ? RedirectToPage(
                "/Assets/Observation",
                new { observationId = recorded.ToString("D") })
            : await RefusedAsync(refusalCode, cancellationToken);
    }

    public async Task<IActionResult> OnPostWithdrawAsync(
        CancellationToken cancellationToken)
    {
        if (!await LoadRevisionAsync(cancellationToken))
        {
            return Page();
        }

        ModelState.Clear();

        if (!MarketObservationFormMapper.TryMapWithdraw(
                Withdraw,
                HouseholdId,
                ObservationId,
                out var command,
                out var idempotencyKey,
                out var errors))
        {
            AddFieldErrors(nameof(Withdraw), errors);
            return FormPage();
        }

        var (observationId, refusalCode) = await ExecuteAsync(
            () => _withdraw.ExecuteAsync(idempotencyKey!, command!, cancellationToken));

        if (observationId is not Guid withdrawal)
        {
            return await RefusedAsync(refusalCode, cancellationToken);
        }

        return Withdraw.Next == WithdrawObservationForm.RecordNext
            ? RedirectToPage(
                "/Assets/NewObservation",
                new { corrects = withdrawal.ToString("D") })
            : RedirectToPage(
                "/Assets/Observation",
                new { observationId = withdrawal.ToString("D") });
    }

    /// <summary>
    /// Shows a refused command. Another writer may have followed the revision
    /// after it was loaded, so its neighbours are read again.
    /// </summary>
    private async Task<IActionResult> RefusedAsync(
        string? refusalCode,
        CancellationToken cancellationToken)
    {
        if (refusalCode == MarketObservationErrorCodes.RevisionNotCurrent
            && Detail!.SuccessorId is null
            && !await LoadRevisionAsync(cancellationToken))
        {
            return Page();
        }

        return FormPage();
    }

    /// <summary>
    /// Renders both forms complete. A posted form keeps its own retry key, and
    /// the other one gets a new key: replacing and withdrawing share one
    /// operation, so a shared key would make the second one a conflict.
    /// </summary>
    private IActionResult FormPage()
    {
        Replace.IdempotencyKey ??= Guid.NewGuid().ToString("D");
        Withdraw.IdempotencyKey ??= Guid.NewGuid().ToString("D");

        return Page();
    }

    private async Task<bool> LoadRevisionAsync(CancellationToken cancellationToken)
    {
        if (!await PrepareAsync(withCurrencies: true, cancellationToken))
        {
            return false;
        }

        if (ObservationId == Guid.Empty)
        {
            MarkNotFound(MarketReferenceErrorText.ResourceKey(
                MarketObservationErrorCodes.NotFound));
            return false;
        }

        try
        {
            _revision = await GetRevisionAsync(ObservationId, cancellationToken);

            var observation = _revision.Observation;

            // A withdrawal has no quote; the revision it follows always has.
            var quote = observation.Quote
                        ?? (await GetRevisionAsync(
                            observation.PredecessorId!.Value,
                            cancellationToken)).Observation.Quote!;
            var asset = await FindAssetAsync(observation.Series, cancellationToken);

            _quoteCurrency = quote.Currency.Value;
            Detail = Presenter.PresentDetail(
                _revision,
                Presenter.PresentSeries(
                    observation.Series,
                    asset,
                    Choices!.Currencies,
                    _quoteCurrency));
            return true;
        }
        catch (MarketObservationException exception)
        {
            MarkNotFound(MarketReferenceErrorText.ResourceKey(exception.ErrorCode));
            return false;
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            Unavailable();
            return false;
        }
    }

    /// <summary>
    /// Shows a finished two-step correction only when it can have happened:
    /// the link names a withdrawal, and this first record of a slot was made
    /// after it.
    /// </summary>
    private async Task LoadCorrectionAsync(
        string? corrects,
        CancellationToken cancellationToken)
    {
        var recorded = _revision!.Observation;

        if (recorded.RevisionKind != MarketRevisionKind.Initial
            || await FindWithdrawalAsync(corrects, cancellationToken)
                is not { Observation: { } withdrawal }
            || recorded.RecordedAtUtc < withdrawal.RecordedAtUtc)
        {
            return;
        }

        var asset = await FindAssetAsync(withdrawal.Series, cancellationToken);

        Correction = Presenter.PresentCorrection(
            withdrawal,
            PresentSeries(withdrawal.Series, asset),
            recorded,
            Detail!.Series);
    }
}
