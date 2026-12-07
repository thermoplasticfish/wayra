using Wayra.Domain.Contracts;

namespace Wayra.Mobile.Services;

/// <summary>
/// Abstraction for persisting the signed-in session.
/// On Android and iOS targets, replace the file store with Keystore / Keychain implementations.
/// </summary>
public interface ISessionStore
{
    Task<AuthSessionResponse?> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AuthSessionResponse session, CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}
