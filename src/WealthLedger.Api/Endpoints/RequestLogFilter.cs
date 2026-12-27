using System.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using WealthLedger.Api.ErrorHandling;
using WealthLedger.Application.Evidence;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Valuation;

namespace WealthLedger.Api.Endpoints;

/// <summary>
/// One privacy-safe operational line per request of one milestone's routes.
/// </summary>
/// <remarks>
/// The line carries the route template, an outcome category, the status and
/// stable error code, an item count, a size class and the duration. It never
/// carries identities, labels, notes, references, file names, digests,
/// quantities, quotes, sources, amounts, cursors, idempotency keys, bodies,
/// SQL or stack traces.
/// </remarks>
internal abstract class RequestLogFilter : IEndpointFilter
{
    private const string ItemCountKey = "WealthLedger.RequestLog.ItemCount";
    private const string SizeClassKey = "WealthLedger.RequestLog.SizeClass";

    private readonly string _area;

    private protected RequestLogFilter(string area)
    {
        _area = area;
    }

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var httpContext = context.HttpContext;
        var startedAt = Stopwatch.GetTimestamp();

        try
        {
            var result = await next(context);
            var statusCode = (result as IStatusCodeHttpResult)?.StatusCode
                             ?? StatusCodes.Status200OK;
            var errorCode = result is ProblemHttpResult problem
                            && problem.ProblemDetails.Extensions.TryGetValue(
                                "code",
                                out var code)
                ? code as string
                : null;

            Write(httpContext, OutcomeOf(statusCode), statusCode, errorCode, startedAt);
            return result;
        }
        catch (OperationCanceledException)
            when (httpContext.RequestAborted.IsCancellationRequested)
        {
            // The client went away; nothing failed on the server.
            Write(
                httpContext,
                "CANCELLED",
                StatusCodes.Status499ClientClosedRequest,
                errorCode: null,
                startedAt);
            throw;
        }
        catch (Exception exception)
        {
            var (statusCode, errorCode) = ApiExceptionHandler.Describe(exception);

            var outcome = IsStoredDataFault(exception)
                ? "FAILED"
                : OutcomeOf(statusCode);

            Write(httpContext, outcome, statusCode, errorCode, startedAt);
            throw;
        }
    }

    internal static void SetItemCount(HttpContext httpContext, int itemCount)
        => httpContext.Items[ItemCountKey] = itemCount;

    internal static void SetSizeClass(HttpContext httpContext, long byteLength)
        => httpContext.Items[SizeClassKey] = byteLength switch
        {
            <= 0 => "EMPTY",
            <= 64 * 1024 => "UP_TO_64_KIB",
            <= 1024 * 1024 => "UP_TO_1_MIB",
            <= 10 * 1024 * 1024 => "UP_TO_10_MIB",
            _ => "OVER_10_MIB"
        };

    // Stored bytes that no longer match their digest, or stored inputs that
    // cannot be read or trusted, are a fault to notice, not a routine refusal,
    // whatever status the caller sees.
    private static bool IsStoredDataFault(Exception exception)
        => exception is EvidenceException { Category: EvidenceErrorCategory.Integrity }
            or MarketObservationPersistenceException
            or ValuationException { Category: ValuationErrorCategory.Unavailable }
            or StoredDataUnavailableException;

    private static string OutcomeOf(int statusCode)
        => statusCode switch
        {
            < 400 => "SUCCESS",
            < 500 => "REJECTED",
            _ => "FAILED"
        };

    private void Write(
        HttpContext httpContext,
        string outcome,
        int statusCode,
        string? errorCode,
        long startedAt)
    {
        // The template, never the concrete path: a path carries identities.
        // A group's root route ends in a slash; the log line drops it.
        var route = (httpContext.GetEndpoint() as RouteEndpoint)
                    ?.RoutePattern.RawText?.TrimEnd('/')
                    ?? "UNKNOWN";
        var itemCount = httpContext.Items[ItemCountKey] as int? ?? 0;
        var sizeClass = httpContext.Items[SizeClassKey] as string ?? "NONE";
        var durationMilliseconds = checked(
            (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        var logger = httpContext.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger($"WealthLedger.Api.{_area}");

        logger.Log(
            outcome == "FAILED" ? LogLevel.Warning : LogLevel.Information,
            "{Area} request completed for route {Route} with outcome {Outcome}, status {StatusCode}, code {ErrorCode}, item count {ItemCount}, size class {SizeClass}, and duration {DurationMilliseconds} ms.",
            _area,
            route,
            outcome,
            statusCode,
            errorCode ?? "NONE",
            itemCount,
            sizeClass,
            durationMilliseconds);
    }
}

internal sealed class M010RequestLogFilter() : RequestLogFilter("M010");

internal sealed class M011RequestLogFilter() : RequestLogFilter("M011");
