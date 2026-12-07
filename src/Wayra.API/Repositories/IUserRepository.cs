namespace Wayra.API.Repositories;

public sealed record UserRecord(Guid Id, string Email, string PasswordHash, DateTimeOffset CreatedAtUtc);

public interface IUserRepository
{
    Task<UserRecord?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<UserRecord?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<UserRecord?> CreateAsync(string normalizedEmail, string passwordHash, CancellationToken cancellationToken = default);
}
