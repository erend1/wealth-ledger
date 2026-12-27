namespace WealthLedger.Api.Endpoints;

/// <summary>
/// Keeps every response of a route out of browser and shared caches.
/// </summary>
/// <remarks>
/// The header is applied as the response starts, so a problem written after
/// the exception handler clears the response carries it too.
/// </remarks>
internal sealed class NoStoreFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        context.HttpContext.Response.OnStarting(
            static state =>
            {
                ((HttpResponse)state).Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            },
            context.HttpContext.Response);

        return next(context);
    }
}
