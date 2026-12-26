using WealthLedger.Api.Contracts;
using WealthLedger.Api.ErrorHandling;
using WealthLedger.Api.Mapping;
using WealthLedger.Application.MarketReference;
using WealthLedger.Domain.MarketReference;

namespace WealthLedger.Api.Endpoints;

/// <summary>
/// Manual market observation commands and reads. There is no update or delete
/// route: a correction or withdrawal is a new revision.
/// </summary>
internal static class MarketObservationEndpoints
{
    internal const string RequestInvalidCode = "MARKET_OBSERVATION_REQUEST_INVALID";

    // The page size is fixed, so a pageSize parameter is an unsupported one.
    internal static readonly BoundedRequestProblems Problems = new(
        "Invalid market observation request",
        RequestInvalidCode,
        PageSizeInvalidCode: RequestInvalidCode,
        MarketObservationErrorCodes.CursorInvalid);

    internal static IEndpointRouteBuilder MapMarketObservationEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup("/api/households/{householdId:guid}/market-observations")
            .AddEndpointFilter<NoStoreFilter>()
            .AddEndpointFilter<M011RequestLogFilter>()
            .AddEndpointFilter(
                new StoredDataFailureFilter(
                    ApiExceptionHandler.MarketObservationDataUnavailableCode));

        group.MapGet(string.Empty, ListAsync)
            .WithName("ListMarketObservations");
        group.MapPost(string.Empty, RecordAsync)
            .WithName("RecordMarketObservation");
        group.MapGet("/{observationId:guid}", GetAsync)
            .WithName("GetMarketObservation");
        group.MapPost("/{observationId:guid}/revisions", ReviseAsync)
            .WithName("ReviseMarketObservation");

        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        HttpContext httpContext,
        Guid householdId,
        ListMarketObservationHistoryUseCase useCase,
        CancellationToken cancellationToken)
    {
        var query = new BoundedQueryReader(httpContext.Request, Problems);

        if (!query.TryRouteIdentity(householdId)
            || !query.TryRequiredCode(
                "seriesKind",
                MarketObservationContractMapper.SeriesKindCodes,
                out var seriesKind)
            || !query.TryOptionalGuid("assetId", out var assetId)
            || !query.TryOptionalText("foreignCurrencyCode", out var foreignCurrencyCode)
            || !query.TryCursor(out var cursor)
            || !query.TryRejectUnsupported())
        {
            return query.Error!;
        }

        var page = await useCase.ExecuteAsync(
            new ListMarketObservationHistoryQuery(
                householdId,
                new MarketSeriesInput(seriesKind, assetId, foreignCurrencyCode),
                cursor),
            cancellationToken);
        RequestLogFilter.SetItemCount(httpContext, page.Items.Count);

        return Results.Ok(
            new NavigationPageResponse<MarketObservationResponse>(
                page.Items.Select(item => item.ToResponse()).ToArray(),
                page.NextCursor));
    }

    private static async Task<IResult> GetAsync(
        HttpContext httpContext,
        Guid householdId,
        Guid observationId,
        GetMarketObservationUseCase useCase,
        CancellationToken cancellationToken)
    {
        var query = new BoundedQueryReader(httpContext.Request, Problems);

        if (!query.TryRouteIdentity(householdId)
            || !query.TryRouteIdentity(observationId)
            || !query.TryRejectUnsupported())
        {
            return query.Error!;
        }

        var revision = await useCase.ExecuteAsync(
            new GetMarketObservationQuery(householdId, observationId),
            cancellationToken);
        RequestLogFilter.SetItemCount(httpContext, 1);

        return Results.Ok(revision.ToResponse());
    }

    private static async Task<IResult> RecordAsync(
        HttpContext httpContext,
        Guid householdId,
        RecordMarketObservationUseCase useCase,
        CancellationToken cancellationToken)
    {
        var query = new BoundedQueryReader(httpContext.Request, Problems);

        if (!query.TryRouteIdentity(householdId)
            || !query.TryRejectUnsupported())
        {
            return query.Error!;
        }

        if (!LedgerEndpoints.TryGetIdempotencyKey(
                httpContext.Request,
                out var idempotencyKey,
                out var keyError))
        {
            return keyError!;
        }

        var body = await BoundedJsonBody.ReadAsync<RecordMarketObservationRequest>(
            httpContext.Request,
            Problems,
            cancellationToken);

        if (body.Error is not null)
        {
            return body.Error;
        }

        if (body.Value!.ToCommand(householdId) is not { } command)
        {
            return BoundedJsonBody.Malformed(Problems);
        }

        var result = await useCase.ExecuteAsync(
            idempotencyKey,
            command,
            cancellationToken);

        return Created(httpContext, householdId, result);
    }

    // The route names the revision that the caller expects to be current.
    private static async Task<IResult> ReviseAsync(
        HttpContext httpContext,
        Guid householdId,
        Guid observationId,
        ReplaceMarketObservationUseCase replaceUseCase,
        WithdrawMarketObservationUseCase withdrawUseCase,
        CancellationToken cancellationToken)
    {
        var query = new BoundedQueryReader(httpContext.Request, Problems);

        if (!query.TryRouteIdentity(householdId)
            || !query.TryRouteIdentity(observationId)
            || !query.TryRejectUnsupported())
        {
            return query.Error!;
        }

        if (!LedgerEndpoints.TryGetIdempotencyKey(
                httpContext.Request,
                out var idempotencyKey,
                out var keyError))
        {
            return keyError!;
        }

        var body = await BoundedJsonBody.ReadAsync<ReviseMarketObservationRequest>(
            httpContext.Request,
            Problems,
            cancellationToken);

        if (body.Error is not null)
        {
            return body.Error;
        }

        var request = body.Value!;

        if (request.RevisionKindCode
                == MarketObservationContractMapper.ToCode(MarketRevisionKind.Replacement)
            && request.Quote?.ToInput() is { } quote
            && request.Source is not null)
        {
            return Created(
                httpContext,
                householdId,
                await replaceUseCase.ExecuteAsync(
                    idempotencyKey,
                    new ReplaceMarketObservationCommand(
                        householdId,
                        observationId,
                        quote,
                        request.Source.ToInput(),
                        request.Reason),
                    cancellationToken));
        }

        if (request.RevisionKindCode
                == MarketObservationContractMapper.ToCode(MarketRevisionKind.Withdrawal)
            && request is { Quote: null, Source: null })
        {
            return Created(
                httpContext,
                householdId,
                await withdrawUseCase.ExecuteAsync(
                    idempotencyKey,
                    new WithdrawMarketObservationCommand(
                        householdId,
                        observationId,
                        request.Reason),
                    cancellationToken));
        }

        return BoundedJsonBody.Malformed(Problems);
    }

    private static IResult Created(
        HttpContext httpContext,
        Guid householdId,
        MarketObservationCommandResult result)
    {
        var location = MarketObservationContractMapper.ObservationLocation(
            householdId,
            result.ObservationId);
        RequestLogFilter.SetItemCount(httpContext, 1);

        return Results.Created(
            location,
            new MarketObservationCommandResponse(result.ObservationId, location));
    }
}
