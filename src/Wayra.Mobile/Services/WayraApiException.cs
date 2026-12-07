using System.Net;

namespace Wayra.Mobile.Services;

public sealed class WayraApiException : Exception
{
    public HttpStatusCode? StatusCode { get; }
    public string? ErrorCode { get; }
    public bool IsSessionExpired => StatusCode == HttpStatusCode.Unauthorized || ErrorCode == "session_expired";
    public bool IsNetworkFailure { get; }

    public WayraApiException(
        string message,
        HttpStatusCode? statusCode = null,
        string? errorCode = null,
        bool isNetworkFailure = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
        IsNetworkFailure = isNetworkFailure;
    }
}
