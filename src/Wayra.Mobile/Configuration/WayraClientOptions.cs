namespace Wayra.Mobile.Configuration;

public sealed class WayraClientOptions
{
    public Uri ApiBaseUri { get; }
    public TimeSpan RequestTimeout { get; }

    public WayraClientOptions(string? apiBaseUrl = null, bool requireHttps = false, TimeSpan? requestTimeout = null)
    {
        var rawUrl = string.IsNullOrWhiteSpace(apiBaseUrl)
            ? Environment.GetEnvironmentVariable("WAYRA_API_URL") ?? "http://localhost:5180"
            : apiBaseUrl;

        if (!Uri.TryCreate(rawUrl.TrimEnd('/') + "/", UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException("Invalid Wayra API base URL.");
        }

        if (requireHttps && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Wayra API base URL must use HTTPS.");
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Wayra API base URL must use HTTP or HTTPS.");
        }

        ApiBaseUri = uri;
        RequestTimeout = requestTimeout ?? TimeSpan.FromSeconds(15);
    }
}
