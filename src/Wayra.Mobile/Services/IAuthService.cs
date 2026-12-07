using Wayra.Domain.Contracts;

namespace Wayra.Mobile.Services;

public interface IAuthService
{
    AuthSessionResponse? CurrentSession { get; }
    bool IsSignedIn { get; }
    Guid? CurrentUserId { get; }
    string? CurrentUserEmail { get; }

    event EventHandler? SessionChanged;

    Task RestoreAsync(CancellationToken cancellationToken = default);
    Task LoginAsync(string email, string password, CancellationToken cancellationToken = default);
    Task RegisterAsync(string email, string password, CancellationToken cancellationToken = default);
    Task LogoutAsync(CancellationToken cancellationToken = default);
    Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default);
    Task<string?> TryRefreshAccessTokenAsync(Guid expectedUserId, CancellationToken cancellationToken = default);
    Task ForceLocalSignOutAsync();
}
