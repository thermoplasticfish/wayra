using Wayra.Domain.Contracts;

namespace Wayra.Mobile.Services;

public sealed class InMemorySessionStore : ISessionStore
{
    private AuthSessionResponse? _session;

    public Task<AuthSessionResponse?> LoadAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(_session);

    public Task SaveAsync(AuthSessionResponse session, CancellationToken cancellationToken = default)
    {
        _session = session;
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        _session = null;
        return Task.CompletedTask;
    }
}
