using System.Security.Claims;
using Wayra.API.Repositories;
using Wayra.API.Security;
using Wayra.Domain.Contracts;
using Wayra.Domain.Validation;

namespace Wayra.API.Endpoints;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/register", RegisterAsync);
        group.MapPost("/login", LoginAsync);
        group.MapPost("/refresh", RefreshAsync);
        group.MapPost("/logout", LogoutAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request,
        IUserRepository users,
        IRefreshSessionRepository sessions,
        JwtTokenService jwt,
        CancellationToken cancellationToken)
    {
        var validation = WayraValidation.ValidateCredentials(request.Email, request.Password);
        if (!validation.IsValid)
        {
            return Results.BadRequest(new ApiErrorResponse(validation.ErrorCode!, validation.ErrorMessage!));
        }

        var passwordHash = PasswordHasher.Hash(validation.Value!.Password);
        var created = await users.CreateAsync(validation.Value.Email, passwordHash, cancellationToken);
        if (created is null)
        {
            return Results.Conflict(new ApiErrorResponse("account_exists", "An account with this email already exists."));
        }

        var (response, refreshRecord) = jwt.IssueSession(created);
        await sessions.SaveAsync(refreshRecord, cancellationToken);
        return Results.Created($"/api/v1/users/{created.Id}", response);
    }

    private static async Task<IResult> LoginAsync(
        HttpContext httpContext,
        LoginRequest request,
        IUserRepository users,
        IRefreshSessionRepository sessions,
        JwtTokenService jwt,
        LoginRateLimiter rateLimiter,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        if (rateLimiter.IsRateLimited(clientIp, normalizedEmail))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var user = await users.FindByEmailAsync(normalizedEmail, cancellationToken);
        if (user is null || string.IsNullOrEmpty(request.Password) || !PasswordHasher.Verify(request.Password, user.PasswordHash))
        {
            return Results.Json(
                new ApiErrorResponse("invalid_credentials", "Incorrect email or password."),
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var (response, refreshRecord) = jwt.IssueSession(user);
        await sessions.SaveAsync(refreshRecord, cancellationToken);
        return Results.Ok(response);
    }

    private static async Task<IResult> RefreshAsync(
        RefreshRequest request,
        IUserRepository users,
        IRefreshSessionRepository sessions,
        JwtTokenService jwt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return Results.Json(
                new ApiErrorResponse("session_expired", "Session expired. Please sign in again."),
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var tokenHash = JwtTokenService.HashRefreshToken(request.RefreshToken);
        var consumed = await sessions.ConsumeAsync(tokenHash, DateTimeOffset.UtcNow, cancellationToken);
        if (consumed is null)
        {
            return Results.Json(
                new ApiErrorResponse("session_expired", "Session expired. Please sign in again."),
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var user = await users.FindByIdAsync(consumed.UserId, cancellationToken);
        if (user is null)
        {
            return Results.Json(
                new ApiErrorResponse("session_expired", "Session expired. Please sign in again."),
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var (response, nextRefreshRecord) = jwt.IssueSession(user);
        await sessions.SaveAsync(nextRefreshRecord, cancellationToken);
        return Results.Ok(response);
    }

    private static async Task<IResult> LogoutAsync(
        ClaimsPrincipal principal,
        IRefreshSessionRepository sessions,
        CancellationToken cancellationToken)
    {
        var userId = principal.GetRequiredUserId();
        await sessions.RevokeForUserAsync(userId, cancellationToken);
        return Results.Ok(new { ok = true });
    }
}
