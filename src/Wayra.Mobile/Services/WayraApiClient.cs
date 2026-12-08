using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Wayra.Domain.Contracts;

namespace Wayra.Mobile.Services;

public sealed class WayraApiClient : IWayraApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly IAuthService _auth;

    public WayraApiClient(HttpClient httpClient, IAuthService authService)
    {
        _http = httpClient;
        _auth = authService;
    }

    public Task<AppShellScreenDto> GetShellScreenAsync(CancellationToken cancellationToken = default)
        => SendReadAsync<AppShellScreenDto>("api/v1/screens/shell", cancellationToken);

    public Task<TripsScreenDto> GetTripsScreenAsync(CancellationToken cancellationToken = default)
        => SendReadAsync<TripsScreenDto>("api/v1/screens/trips", cancellationToken);

    public Task<TripWorkspaceScreenDto> GetTripWorkspaceScreenAsync(Guid tripId, CancellationToken cancellationToken = default)
        => SendReadAsync<TripWorkspaceScreenDto>($"api/v1/screens/trips/{tripId}/workspace", cancellationToken);

    public Task<ItineraryOverviewScreenDto> GetItineraryOverviewAsync(CancellationToken cancellationToken = default)
        => SendReadAsync<ItineraryOverviewScreenDto>("api/v1/screens/itinerary", cancellationToken);

    public Task<BudgetOverviewScreenDto> GetBudgetOverviewAsync(CancellationToken cancellationToken = default)
        => SendReadAsync<BudgetOverviewScreenDto>("api/v1/screens/budget", cancellationToken);

    public Task<TripDetailDto> CreateTripAsync(CreateTripRequest request, CancellationToken cancellationToken = default)
        => SendWriteAsync<CreateTripRequest, TripDetailDto>(HttpMethod.Post, "api/v1/trips", request, cancellationToken);

    public Task<TripDetailDto> UpdateTripAsync(Guid tripId, UpdateTripRequest request, CancellationToken cancellationToken = default)
        => SendWriteAsync<UpdateTripRequest, TripDetailDto>(HttpMethod.Put, $"api/v1/trips/{tripId}", request, cancellationToken);

    public Task<TripDetailDto> UpdateTripBudgetAsync(Guid tripId, UpdateTripBudgetRequest request, CancellationToken cancellationToken = default)
        => SendWriteAsync<UpdateTripBudgetRequest, TripDetailDto>(HttpMethod.Put, $"api/v1/trips/{tripId}/budget", request, cancellationToken);

    public Task DeleteTripAsync(Guid tripId, CancellationToken cancellationToken = default)
        => SendWriteNoContentAsync(HttpMethod.Delete, $"api/v1/trips/{tripId}", cancellationToken);

    public Task<TripEventDto> CreateTripEventAsync(Guid tripId, UpsertTripEventRequest request, CancellationToken cancellationToken = default)
        => SendWriteAsync<UpsertTripEventRequest, TripEventDto>(HttpMethod.Post, $"api/v1/trips/{tripId}/events", request, cancellationToken);

    public Task<TripEventDto> UpdateTripEventAsync(Guid tripId, Guid eventId, UpsertTripEventRequest request, CancellationToken cancellationToken = default)
        => SendWriteAsync<UpsertTripEventRequest, TripEventDto>(HttpMethod.Put, $"api/v1/trips/{tripId}/events/{eventId}", request, cancellationToken);

    public Task DeleteTripEventAsync(Guid tripId, Guid eventId, CancellationToken cancellationToken = default)
        => SendWriteNoContentAsync(HttpMethod.Delete, $"api/v1/trips/{tripId}/events/{eventId}", cancellationToken);

    public Task<PlaceSearchResponse> SearchPlacesAsync(string query, string? near = null, CancellationToken cancellationToken = default)
    {
        var path = $"api/v1/maps/autocomplete?q={Uri.EscapeDataString(query)}";
        if (!string.IsNullOrWhiteSpace(near))
        {
            path += $"&near={Uri.EscapeDataString(near.Trim())}";
        }

        return SendReadAsync<PlaceSearchResponse>(path, cancellationToken);
    }

    public async Task<PlaceSuggestionDto?> ResolvePlaceAsync(string placeId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await SendReadAsync<PlaceSuggestionDto>($"api/v1/maps/places/{Uri.EscapeDataString(placeId)}", cancellationToken);
        }
        catch (WayraApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task<byte[]?> GetStaticMapImageAsync(double latitude, double longitude, int zoom = 15, CancellationToken cancellationToken = default)
    {
        var path = string.Create(
            CultureInfo.InvariantCulture,
            $"api/v1/maps/static?lat={latitude:F6}&lon={longitude:F6}&zoom={zoom}");
        return SendBinaryReadAsync(path, cancellationToken);
    }

    public Task<byte[]?> GetMapTileImageAsync(int zoom, int x, int y, CancellationToken cancellationToken = default)
        => SendBinaryReadAsync($"api/v1/maps/tiles/{zoom}/{x}/{y}", cancellationToken);

    private async Task<byte[]?> SendBinaryReadAsync(string path, CancellationToken cancellationToken)
    {
        var ownerId = _auth.CurrentUserId
            ?? throw new WayraApiException("Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");

        var token = await _auth.GetValidAccessTokenAsync(cancellationToken);
        var response = await SendOnceAsync(HttpMethod.Get, path, token, body: null, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            var refreshed = await _auth.TryRefreshAccessTokenAsync(ownerId, cancellationToken);
            if (string.IsNullOrEmpty(refreshed))
            {
                await _auth.ForceLocalSignOutAsync();
                throw new WayraApiException("Session expired. Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");
            }

            response.Dispose();
            response = await SendOnceAsync(HttpMethod.Get, path, refreshed, body: null, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await _auth.ForceLocalSignOutAsync();
                throw new WayraApiException("Session expired. Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");
            }
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
            {
                return null;
            }

            if (_auth.CurrentUserId != ownerId)
            {
                throw new WayraApiException("Session changed. Please sign in again.", HttpStatusCode.Unauthorized, "session_changed");
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return bytes.Length == 0 ? null : bytes;
        }
    }

    private async Task<T> SendReadAsync<T>(string path, CancellationToken cancellationToken)
    {
        var ownerId = _auth.CurrentUserId
            ?? throw new WayraApiException("Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");

        var token = await _auth.GetValidAccessTokenAsync(cancellationToken);
        var response = await SendOnceAsync(HttpMethod.Get, path, token, body: null, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            var refreshed = await _auth.TryRefreshAccessTokenAsync(ownerId, cancellationToken);
            if (string.IsNullOrEmpty(refreshed))
            {
                await _auth.ForceLocalSignOutAsync();
                throw new WayraApiException("Session expired. Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");
            }

            response.Dispose();
            response = await SendOnceAsync(HttpMethod.Get, path, refreshed, body: null, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await _auth.ForceLocalSignOutAsync();
                throw new WayraApiException("Session expired. Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");
            }
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw await AuthService.ReadApiErrorAsync(response, cancellationToken);
            }

            if (_auth.CurrentUserId != ownerId)
            {
                throw new WayraApiException("Session changed. Please sign in again.", HttpStatusCode.Unauthorized, "session_changed");
            }

            return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
                   ?? throw new WayraApiException("Unexpected server response.");
        }
    }

    /// <summary>
    /// Writes are never automatically replayed after an ambiguous network failure or timeout.
    /// </summary>
    private async Task<TResponse> SendWriteAsync<TRequest, TResponse>(
        HttpMethod method,
        string path,
        TRequest payload,
        CancellationToken cancellationToken)
    {
        var ownerId = _auth.CurrentUserId
            ?? throw new WayraApiException("Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");

        var token = await _auth.GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendOnceAsync(method, path, token, JsonContent.Create(payload, options: JsonOptions), cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await _auth.ForceLocalSignOutAsync();
            throw new WayraApiException("Session expired. Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw await AuthService.ReadApiErrorAsync(response, cancellationToken);
        }

        if (_auth.CurrentUserId != ownerId)
        {
            throw new WayraApiException("Session changed. Please sign in again.", HttpStatusCode.Unauthorized, "session_changed");
        }

        return await response.Content.ReadFromJsonAsync<TResponse>(JsonOptions, cancellationToken)
               ?? throw new WayraApiException("Unexpected server response.");
    }

    private async Task SendWriteNoContentAsync(
        HttpMethod method,
        string path,
        CancellationToken cancellationToken)
    {
        var ownerId = _auth.CurrentUserId
            ?? throw new WayraApiException("Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");

        var token = await _auth.GetValidAccessTokenAsync(cancellationToken);
        using var response = await SendOnceAsync(method, path, token, body: null, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await _auth.ForceLocalSignOutAsync();
            throw new WayraApiException("Session expired. Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw await AuthService.ReadApiErrorAsync(response, cancellationToken);
        }

        if (_auth.CurrentUserId != ownerId)
        {
            throw new WayraApiException("Session changed. Please sign in again.", HttpStatusCode.Unauthorized, "session_changed");
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        HttpMethod method,
        string path,
        string bearerToken,
        HttpContent? body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        try
        {
            return await _http.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new WayraApiException(
                "Could not reach the server. Check your connection and retry.",
                isNetworkFailure: true,
                innerException: ex);
        }
    }
}
