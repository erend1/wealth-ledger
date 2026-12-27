using Microsoft.AspNetCore.Http;
using WealthLedger.Application.MarketReference;
using WealthLedger.Application.Valuation;

namespace WealthLedger.UI.Pages.Assets;

/// <summary>
/// Maps stable market observation and valuation error codes onto sanitized
/// Turkish messages and HTTP status codes.
/// </summary>
public static class MarketReferenceErrorText
{
    public static string ResourceKey(string errorCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);

        return "M011Error_" + errorCode;
    }

    public static int StatusCode(MarketObservationErrorCategory category)
        => category switch
        {
            MarketObservationErrorCategory.NotFound => StatusCodes.Status404NotFound,
            MarketObservationErrorCategory.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };

    public static int StatusCode(ValuationErrorCategory category)
        => category switch
        {
            ValuationErrorCategory.NotFound => StatusCodes.Status404NotFound,
            ValuationErrorCategory.Validation => StatusCodes.Status422UnprocessableEntity,
            _ => StatusCodes.Status409Conflict
        };
}
