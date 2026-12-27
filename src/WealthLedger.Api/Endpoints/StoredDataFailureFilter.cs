using System.Data.Common;
using WealthLedger.Api.ErrorHandling;

namespace WealthLedger.Api.Endpoints;

/// <summary>
/// Answers an unreadable database with one stable operational code instead of
/// a generic error.
/// </summary>
/// <remarks>
/// The types are what the stores raise for a failed SQLite call, a stored code
/// the mappings do not know, a malformed stored value, and a receipt written
/// with a fingerprint this version does not support. Any other unmapped
/// exception is a defect and stays a generic 500.
/// </remarks>
internal sealed class StoredDataFailureFilter(string errorCode) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            return await next(context);
        }
        catch (Exception exception) when (
            exception is DbException
                or InvalidOperationException
                or FormatException
                or NotSupportedException
            && !ApiExceptionHandler.IsMapped(exception))
        {
            throw new StoredDataUnavailableException(errorCode, exception);
        }
    }
}
