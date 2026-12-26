namespace WealthLedger.Api.ErrorHandling;

/// <summary>
/// A route could not read or write stored data for a reason that no
/// Application failure describes.
/// </summary>
internal sealed class StoredDataUnavailableException : Exception
{
    internal StoredDataUnavailableException(
        string errorCode,
        Exception innerException)
        : base(
            "The stored data could not be read or written safely.",
            innerException)
    {
        ErrorCode = errorCode;
    }

    internal string ErrorCode { get; }
}
