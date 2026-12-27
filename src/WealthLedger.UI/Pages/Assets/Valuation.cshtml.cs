using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using WealthLedger.Application.Common;
using WealthLedger.Application.LocalData;
using WealthLedger.Application.Valuation;
using WealthLedger.UI.Hosting;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// What the recorded holdings were worth on one explicit date.
/// </summary>
/// <remarks>
/// The Application use case derives every amount on each read and stores
/// nothing. The page never substitutes today for a missing date, and a refusal
/// keeps the form, because another date or portfolio is the way out.
/// </remarks>
[LocalStartupPage(
    supportsPost: false,
    LocalStartupMode.Ready,
    NoStore = true)]
public sealed class ValuationModel : MarketReferencePageModel
{
    private readonly DeriveDatedValuationUseCase _derive;
    private readonly ValuationPresenter _presenter;
    private readonly TimeProvider _timeProvider;

    public ValuationModel(
        ReadyHouseholdResolver householdResolver,
        ScopeChoiceLoader choiceLoader,
        DeriveDatedValuationUseCase derive,
        ValuationPresenter presenter,
        UiText text,
        TimeProvider timeProvider)
        : base(householdResolver, choiceLoader, text)
    {
        _derive = derive ?? throw new ArgumentNullException(nameof(derive));
        _presenter = presenter
            ?? throw new ArgumentNullException(nameof(presenter));
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public ValuationFilterForm Filters { get; private set; } = new();

    public ValuationDisplay? Result { get; private set; }

    /// <summary>The valued date for record links; set with the result.</summary>
    public string? AsOfDate { get; private set; }

    /// <summary>A refusal shown below the form, which stays usable.</summary>
    public string? RefusalTitleKey { get; private set; }

    public string? RefusalExplanationKey { get; private set; }

    public string Today
        => OperatingDate.Today(_timeProvider).ToString("yyyy-MM-dd");

    public override string UnavailableTitleKey => "Valuation_UnavailableTitle";

    public override string BackPage => "/Assets/Index";

    public override string BackLinkKey => "Assets_StartOverLink";

    public ScopeSelect PortfolioSelect
        => new(
            "portfolioId",
            Text["LedgerSearch_PortfolioLabel"],
            Text["Valuation_WholeHousehold"],
            Text["Scope_InactiveMarker"],
            ScopeChoiceLoader.PortfolioOptions(Choices!),
            Filters.PortfolioId);

    public async Task<IActionResult> OnGetAsync(
        [FromQuery] ValuationFilterForm filters,
        CancellationToken cancellationToken)
    {
        Filters = filters ?? new ValuationFilterForm();

        if (!await PrepareAsync(withCurrencies: false, cancellationToken))
        {
            return Page();
        }

        if (!Request.Query.ContainsKey("asOf")
            && !Request.Query.ContainsKey("portfolioId"))
        {
            // Offer today, but derive nothing until a date is submitted.
            Filters.AsOf = Today;
            return Page();
        }

        // Binding records entries under property names; the messages below
        // are keyed by the ids of the controls they name.
        ModelState.Clear();

        if (!ValuationFilterMapper.TryMap(
                Filters,
                HouseholdId,
                out var query,
                out var errors))
        {
            foreach (var error in errors)
            {
                ModelState.AddModelError(
                    error.Field == nameof(Filters.AsOf) ? "asOf" : "portfolioId",
                    Text[error.ResourceKey]);
            }

            Response.StatusCode = StatusCodes.Status400BadRequest;
            return Page();
        }

        DatedValuation valuation;

        try
        {
            valuation = await _derive.ExecuteAsync(query!, cancellationToken);
        }
        catch (ValuationException exception)
        {
            Refuse(exception);
            return Page();
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            RefusalTitleKey = "Valuation_UnavailableTitle";
            RefusalExplanationKey = "MarketObservations_UnavailableExplanation";
            Response.StatusCode = StatusCodes.Status409Conflict;
            return Page();
        }

        AsOfDate = valuation.AsOf.ToString("yyyy-MM-dd");
        Result = _presenter.Present(
            valuation,
            Choices!.Portfolios
                .SingleOrDefault(portfolio => portfolio.PortfolioId == valuation.PortfolioId)
                ?.Name);

        return Page();
    }

    private void Refuse(ValuationException exception)
    {
        var explanationKey = MarketReferenceErrorText.ResourceKey(exception.ErrorCode);

        Response.StatusCode = MarketReferenceErrorText.StatusCode(exception.Category);

        if (exception.ErrorCode == ValuationErrorCodes.DateInFuture)
        {
            ModelState.AddModelError("asOf", Text[explanationKey]);
            return;
        }

        RefusalTitleKey = exception.ErrorCode switch
        {
            ValuationErrorCodes.ScopeNotFound => "Valuation_NotFoundTitle",
            ValuationErrorCodes.ScopeTooLarge => "Valuation_TooLargeTitle",
            _ => "Valuation_UnavailableTitle"
        };
        RefusalExplanationKey = explanationKey;
    }
}
