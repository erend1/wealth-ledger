using WealthLedger.Api.ErrorHandling;
using WealthLedger.Api.Mapping;
using WealthLedger.Application.Valuation;

namespace WealthLedger.Api.Endpoints;

internal static class ValuationEndpoints
{
    internal const string RequestInvalidCode = "VALUATION_REQUEST_INVALID";

    // The route returns every line at once, so it has no page or cursor.
    internal static readonly BoundedRequestProblems Problems = new(
        "Invalid valuation request",
        RequestInvalidCode,
        PageSizeInvalidCode: RequestInvalidCode,
        CursorInvalidCode: RequestInvalidCode);

    internal static IEndpointRouteBuilder MapValuationEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
                "/api/households/{householdId:guid}/valuations",
                DeriveAsync)
            .WithName("DeriveDatedValuation")
            .AddEndpointFilter<NoStoreFilter>()
            .AddEndpointFilter<M011RequestLogFilter>()
            .AddEndpointFilter(
                new StoredDataFailureFilter(
                    ApiExceptionHandler.ValuationDataUnavailableCode));

        return endpoints;
    }

    private static async Task<IResult> DeriveAsync(
        HttpContext httpContext,
        Guid householdId,
        DeriveDatedValuationUseCase useCase,
        CancellationToken cancellationToken)
    {
        var query = new BoundedQueryReader(httpContext.Request, Problems);

        if (!query.TryRouteIdentity(householdId)
            || !query.TryRequiredDate("asOf", out var asOf)
            || !query.TryOptionalGuid("portfolioId", out var portfolioId)
            || !query.TryRejectUnsupported())
        {
            return query.Error!;
        }

        var valuation = await useCase.ExecuteAsync(
            new DatedValuationQuery(householdId, asOf, portfolioId),
            cancellationToken);
        RequestLogFilter.SetItemCount(httpContext, valuation.Lines.Count);

        return Results.Ok(valuation.ToResponse());
    }
}
