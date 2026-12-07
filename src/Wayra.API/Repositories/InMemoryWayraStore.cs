using Wayra.Domain.Models;

namespace Wayra.API.Repositories;

/// <summary>
/// Thread-safe in-memory persistence backing the initial Wayra baseline behind repository boundaries.
/// </summary>
public sealed class InMemoryWayraStore : IUserRepository, IRefreshSessionRepository, ITripRepository
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, UserRecord> _usersById = new();
    private readonly Dictionary<string, Guid> _userIdsByEmail = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RefreshSessionRecord> _refreshSessions = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, Trip> _trips = new();
    private readonly Dictionary<Guid, TripEvent> _events = new();

    public Task<UserRecord?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_userIdsByEmail.TryGetValue(normalizedEmail, out var userId) &&
                _usersById.TryGetValue(userId, out var user))
            {
                return Task.FromResult<UserRecord?>(user);
            }
            return Task.FromResult<UserRecord?>(null);
        }
    }

    public Task<UserRecord?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _usersById.TryGetValue(userId, out var user);
            return Task.FromResult<UserRecord?>(user);
        }
    }

    public Task<UserRecord?> CreateAsync(string normalizedEmail, string passwordHash, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_userIdsByEmail.ContainsKey(normalizedEmail))
            {
                return Task.FromResult<UserRecord?>(null);
            }

            var user = new UserRecord(Guid.NewGuid(), normalizedEmail, passwordHash, DateTimeOffset.UtcNow);
            _usersById[user.Id] = user;
            _userIdsByEmail[normalizedEmail] = user.Id;
            return Task.FromResult<UserRecord?>(user);
        }
    }

    public Task SaveAsync(RefreshSessionRecord session, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _refreshSessions[session.TokenHash] = session;
        }
        return Task.CompletedTask;
    }

    public Task<RefreshSessionRecord?> ConsumeAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_refreshSessions.Remove(tokenHash, out var session))
            {
                return Task.FromResult<RefreshSessionRecord?>(null);
            }

            return Task.FromResult<RefreshSessionRecord?>(session.ExpiresAtUtc > nowUtc ? session : null);
        }
    }

    public Task RevokeForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var keys = _refreshSessions
                .Where(kv => kv.Value.UserId == userId)
                .Select(kv => kv.Key)
                .ToList();

            foreach (var key in keys)
            {
                _refreshSessions.Remove(key);
            }
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Trip>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var list = _trips.Values
                .Where(t => t.OwnerId == ownerId)
                .OrderBy(t => t.StartDate)
                .ThenBy(t => t.Id)
                .ToList();
            return Task.FromResult<IReadOnlyList<Trip>>(list);
        }
    }

    public Task<Trip?> GetOwnedAsync(Guid ownerId, Guid tripId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_trips.TryGetValue(tripId, out var trip) && trip.OwnerId == ownerId)
            {
                return Task.FromResult<Trip?>(trip);
            }
            return Task.FromResult<Trip?>(null);
        }
    }

    public Task<Trip> CreateAsync(Trip trip, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _trips[trip.Id] = trip;
            return Task.FromResult(trip);
        }
    }

    public Task<Trip?> UpdateOwnedAsync(Trip trip, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_trips.TryGetValue(trip.Id, out var existing) || existing.OwnerId != trip.OwnerId)
            {
                return Task.FromResult<Trip?>(null);
            }

            _trips[trip.Id] = trip;
            return Task.FromResult<Trip?>(trip);
        }
    }

    public Task<bool> DeleteOwnedAsync(Guid ownerId, Guid tripId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_trips.TryGetValue(tripId, out var existing) || existing.OwnerId != ownerId)
            {
                return Task.FromResult(false);
            }

            _trips.Remove(tripId);
            var eventIds = _events.Values
                .Where(e => e.TripId == tripId)
                .Select(e => e.Id)
                .ToList();

            foreach (var eventId in eventIds)
            {
                _events.Remove(eventId);
            }

            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<TripEvent>> ListEventsAsync(Guid tripId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var list = _events.Values
                .Where(e => e.TripId == tripId)
                .OrderBy(e => e.EventDate)
                .ThenBy(e => e.StartMinute)
                .ThenBy(e => e.Id)
                .ToList();
            return Task.FromResult<IReadOnlyList<TripEvent>>(list);
        }
    }

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<TripEvent>>> ListEventsByTripIdsAsync(IEnumerable<Guid> tripIds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var idSet = tripIds.ToHashSet();
        lock (_gate)
        {
            var grouped = _events.Values
                .Where(e => idSet.Contains(e.TripId))
                .OrderBy(e => e.EventDate)
                .ThenBy(e => e.StartMinute)
                .ThenBy(e => e.Id)
                .GroupBy(e => e.TripId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<TripEvent>)g.ToList());
            return Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<TripEvent>>>(grouped);
        }
    }

    public Task<IReadOnlyDictionary<Guid, int>> CountEventsByTripIdsAsync(IEnumerable<Guid> tripIds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var idSet = tripIds.ToHashSet();
        lock (_gate)
        {
            var counts = _events.Values
                .Where(e => idSet.Contains(e.TripId))
                .GroupBy(e => e.TripId)
                .ToDictionary(g => g.Key, g => g.Count());
            return Task.FromResult<IReadOnlyDictionary<Guid, int>>(counts);
        }
    }

    public Task<TripEvent?> GetEventAsync(Guid tripId, Guid eventId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_events.TryGetValue(eventId, out var ev) && ev.TripId == tripId)
            {
                return Task.FromResult<TripEvent?>(ev);
            }
            return Task.FromResult<TripEvent?>(null);
        }
    }

    public Task<TripEvent> CreateEventAsync(TripEvent tripEvent, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _events[tripEvent.Id] = tripEvent;
            return Task.FromResult(tripEvent);
        }
    }

    public Task<TripEvent?> UpdateEventAsync(TripEvent tripEvent, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_events.TryGetValue(tripEvent.Id, out var existing) || existing.TripId != tripEvent.TripId)
            {
                return Task.FromResult<TripEvent?>(null);
            }

            _events[tripEvent.Id] = tripEvent;
            return Task.FromResult<TripEvent?>(tripEvent);
        }
    }

    public Task<bool> DeleteEventAsync(Guid tripId, Guid eventId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_events.TryGetValue(eventId, out var existing) || existing.TripId != tripId)
            {
                return Task.FromResult(false);
            }

            _events.Remove(eventId);
            return Task.FromResult(true);
        }
    }
}
