using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Wayra.Domain.Contracts;
using Wayra.Domain.Validation;

namespace Wayra.Mobile.Services;

public sealed class AuthService : IAuthService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly ISessionStore _store;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public AuthService(HttpClient httpClient, ISessionStore sessionStore)
    {
        _http = httpClient;
        _store = sessionStore;
    }

    public AuthSessionResponse? CurrentSession { get; private set; }
    public bool IsSignedIn => CurrentSession is not null;
    public Guid? CurrentUserId => CurrentSession?.User.Id;
    public string? CurrentUserEmail => CurrentSession?.User.Email;

    public event EventHandler? SessionChanged;

    public async Task RestoreAsync(CancellationToken cancellationToken = default)
    {
        var saved = await _store.LoadAsync(cancellationToken);
        if (saved is null)
        {
            return;
        }

        CurrentSession = saved;
        if (saved.ExpiresAtUtc <= DateTimeOffset.UtcNow.AddSeconds(30))
        {
            await TryRefreshAccessTokenAsync(saved.User.Id, cancellationToken);
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task LoginAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized) || string.IsNullOrEmpty(password))
        {
            throw new WayraApiException("Enter your email and password.");
        }

        var session = await PostAuthAsync("api/v1/auth/login", new LoginRequest(normalized, password), cancellationToken);
        await SetSessionAsync(session, cancellationToken);
    }

    public async Task RegisterAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        var validation = WayraValidation.ValidateCredentials(email, password);
        if (!validation.IsValid)
        {
            throw new WayraApiException(validation.ErrorMessage!, HttpStatusCode.BadRequest, validation.ErrorCode);
        }

        var session = await PostAuthAsync(
            "api/v1/auth/register",
            new RegisterRequest(validation.Value!.Email, validation.Value.Password),
            cancellationToken);
        await SetSessionAsync(session, cancellationToken);
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        var token = CurrentSession?.AccessToken;
        if (!string.IsNullOrEmpty(token))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/logout");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                await _http.SendAsync(req, cancellationToken);
            }
            catch
            {
                // Best-effort remote logout; local session must always clear.
            }
        }

        await ForceLocalSignOutAsync();
    }

    public async Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        var session = CurrentSession ?? throw new WayraApiException("Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");
        if (session.ExpiresAtUtc > DateTimeOffset.UtcNow.AddSeconds(30))
        {
            return session.AccessToken;
        }

        var refreshed = await TryRefreshAccessTokenAsync(session.User.Id, cancellationToken);
        return refreshed ?? throw new WayraApiException("Session expired. Please sign in again.", HttpStatusCode.Unauthorized, "session_expired");
    }

    public async Task<string?> TryRefreshAccessTokenAsync(Guid expectedUserId, CancellationToken cancellationToken = default)
    {
        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            var current = CurrentSession;
            if (current is null || current.User.Id != expectedUserId)
            {
                return null;
            }

            // Another concurrent caller may have already rotated the session.
            if (current.ExpiresAtUtc > DateTimeOffset.UtcNow.AddSeconds(30))
            {
                return current.AccessToken;
            }

            HttpResponseMessage response;
            try
            {
                response = await _http.PostAsJsonAsync(
                    "api/v1/auth/refresh",
                    new RefreshRequest(current.RefreshToken),
                    JsonOptions,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new WayraApiException(
                    "Could not reach the server. Check your connection and retry.",
                    isNetworkFailure: true,
                    innerException: ex);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await ClearSessionInternalAsync();
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw await ReadApiErrorAsync(response, cancellationToken);
            }

            var rotated = await response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions, cancellationToken);
            if (rotated is null || rotated.User.Id != expectedUserId)
            {
                await ClearSessionInternalAsync();
                return null;
            }

            CurrentSession = rotated;
            await _store.SaveAsync(rotated, cancellationToken);
            return rotated.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task ForceLocalSignOutAsync()
    {
        await _refreshLock.WaitAsync();
        try
        {
            await ClearSessionInternalAsync();
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<AuthSessionResponse> PostAuthAsync<TBody>(
        string path,
        TBody body,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync(path, body, JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new WayraApiException(
                "Could not reach the server. Check your connection and retry.",
                isNetworkFailure: true,
                innerException: ex);
        }

        if (!response.IsSuccessStatusCode)
        {
            throw await ReadApiErrorAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions, cancellationToken)
               ?? throw new WayraApiException("Unexpected server response.");
    }

    private async Task SetSessionAsync(AuthSessionResponse session, CancellationToken cancellationToken)
    {
        CurrentSession = session;
        await _store.SaveAsync(session, cancellationToken);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task ClearSessionInternalAsync()
    {
        var hadSession = CurrentSession is not null;
        CurrentSession = null;
        await _store.ClearAsync();
        if (hadSession)
        {
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal static async Task<WayraApiException> ReadApiErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return new WayraApiException("Too many attempts. Please wait a minute and try again.", response.StatusCode, "rate_limited");
        }

        try
        {
            var err = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions, cancellationToken);
            if (!string.IsNullOrWhiteSpace(err?.Message))
            {
                return new WayraApiException(err.Message, response.StatusCode, err.Code);
            }
        }
        catch
        {
            // Ignore malformed error body and fall back to status-based safe message.
        }

        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Session expired. Please sign in again.",
            HttpStatusCode.Forbidden => "You do not have permission for this action.",
            HttpStatusCode.NotFound => "The requested item was not found.",
            HttpStatusCode.Conflict => "This action conflicts with current trip data. Refresh and retry.",
            _ => "Request failed. Please try again."
        };
        return new WayraApiException(message, response.StatusCode);
    }
}
