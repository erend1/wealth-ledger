using Microsoft.AspNetCore.Http;
using WealthLedger.Application.CoreLedger;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Navigation;
using WealthLedger.Domain.Common;
using WealthLedger.Domain.MarketReference;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// The series lookup, command failure handling and two-step correction shared
/// by the three market observation pages.
/// </summary>
public abstract class MarketObservationPageModel : MarketReferencePageModel
{
    private readonly GetMarketObservationUseCase _get;

    protected MarketObservationPageModel(
        ReadyHouseholdResolver householdResolver,
        ScopeChoiceLoader choiceLoader,
        GetMarketObservationUseCase get,
        MarketObservationPresenter presenter,
        UiText text)
        : base(householdResolver, choiceLoader, text)
    {
        _get = get ?? throw new ArgumentNullException(nameof(get));
        Presenter = presenter
            ?? throw new ArgumentNullException(nameof(presenter));
    }

    protected MarketObservationPresenter Presenter { get; }

    protected Task<MarketObservationRevision> GetRevisionAsync(
        Guid observationId,
        CancellationToken cancellationToken)
        => _get.ExecuteAsync(
            new GetMarketObservationQuery(HouseholdId, observationId),
            cancellationToken);

    protected async Task<AssetNavigationItem?> FindAssetAsync(
        MarketSeries series,
        CancellationToken cancellationToken)
        => series.AssetId is Guid assetId
            ? await ChoiceLoader.FindAssetAsync(Choices!, assetId, cancellationToken)
            : null;

    /// <summary>
    /// The one currency a series is quoted in, or null when its asset has
    /// none. It is derived from the masters and never typed.
    /// </summary>
    protected string? QuoteCurrency(MarketSeries series, AssetNavigationItem? asset)
        => series.AssetId is null ? BaseCurrencyCode : asset?.BaseCurrencyCode;

    protected SeriesDisplay PresentSeries(MarketSeries series, AssetNavigationItem? asset)
        => Presenter.PresentSeries(
            series,
            asset,
            Choices!.Currencies,
            QuoteCurrency(series, asset));

    protected void AddFormError(MarketObservationException exception)
        => AddFormError(
            MarketReferenceErrorText.ResourceKey(exception.ErrorCode),
            MarketReferenceErrorText.StatusCode(exception.Category));

    protected void AddFieldErrors(
        string prefix,
        IReadOnlyList<MarketObservationFormError> errors)
    {
        foreach (var error in errors)
        {
            ModelState.AddModelError(
                error.Field.Length == 0 ? string.Empty : prefix + "_" + error.Field,
                Text[error.ResourceKey]);
        }

        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
    }

    /// <summary>
    /// Runs one observation command and turns a failure into a form message.
    /// </summary>
    /// <returns>
    /// The recorded revision, or null with the refusal code when the
    /// Application gave one.
    /// </returns>
    protected async Task<(Guid? ObservationId, string? RefusalCode)> ExecuteAsync(
        Func<Task<MarketObservationCommandResult>> command)
    {
        ArgumentNullException.ThrowIfNull(command);

        try
        {
            return ((await command()).ObservationId, null);
        }
        catch (MarketObservationException exception)
        {
            AddFormError(exception);
            return (null, exception.ErrorCode);
        }
        catch (IdempotencyConflictException)
        {
            AddFormError("Evidence_Error_IdempotencyConflict", StatusCodes.Status409Conflict);
        }
        catch (Exception exception)
            when (exception is ArgumentException or DomainRuleViolationException)
        {
            AddFormError("MarketObservation_Error_InputInvalid", StatusCodes.Status422UnprocessableEntity);
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            AddFormError("MarketObservation_Error_Persistence", StatusCodes.Status409Conflict);
        }

        return (null, null);
    }

    /// <summary>
    /// Finds the withdrawal that a correction link names. The link is only
    /// navigation, so anything that is not a withdrawal of this household is
    /// ignored instead of reported.
    /// </summary>
    protected async Task<MarketObservationRevision?> FindWithdrawalAsync(
        string? corrects,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(corrects?.Trim(), "D", out var observationId)
            || observationId == Guid.Empty)
        {
            return null;
        }

        try
        {
            var revision = await GetRevisionAsync(observationId, cancellationToken);

            return revision.Observation.RevisionKind == MarketRevisionKind.Withdrawal
                ? revision
                : null;
        }
        catch (MarketObservationException)
        {
            return null;
        }
    }
}
