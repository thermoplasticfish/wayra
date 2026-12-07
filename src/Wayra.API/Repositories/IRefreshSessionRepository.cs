namespace Wayra.API.Repositories;

public sealed record RefreshSessionRecord(string TokenHash, Guid UserId, DateTimeOffset ExpiresAtUtc);

public interface IRefreshSessionRepository
{
    Task SaveAsync(RefreshSessionRecord session, CancellationToken cancellationToken = default);
    Task<RefreshSessionRecord?> ConsumeAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
    Task RevokeForUserAsync(Guid userId, CancellationToken cancellationToken = default);
}
