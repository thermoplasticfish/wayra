using System.Text.Json;
using System.Text.Json.Serialization;
using Wayra.API.Security;
using Wayra.Domain.Models;

namespace Wayra.API.Repositories;

/// <summary>
/// Thread-safe, file-backed persistence storing accounts in accounts.json,
/// active refresh sessions in sessions.json, and each account's saved trips
/// (with itinerary events) in its own plaintext JSON file under trips/{accountId}.json.
/// </summary>
public sealed class FileWayraStore : IUserRepository, IRefreshSessionRepository, ITripRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _dataDirectory;
    private readonly string _tripsDirectory;
    private readonly string _accountsFilePath;
    private readonly string _sessionsFilePath;

    private readonly Dictionary<Guid, UserRecord> _usersById = new();
    private readonly Dictionary<string, Guid> _userIdsByEmail = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RefreshSessionRecord> _refreshSessions = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, Trip> _trips = new();
    private readonly Dictionary<Guid, TripEvent> _events = new();

    public FileWayraStore(string dataDirectory, bool seedDefaultAccount = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);

        _dataDirectory = Path.GetFullPath(dataDirectory);
        _tripsDirectory = Path.Combine(_dataDirectory, "trips");
        _accountsFilePath = Path.Combine(_dataDirectory, "accounts.json");
        _sessionsFilePath = Path.Combine(_dataDirectory, "sessions.json");

        InitializeFromDisk(seedDefaultAccount);
    }

    public string DataDirectory => _dataDirectory;

    public string GetAccountTripsFilePath(Guid userId)
        => Path.Combine(_tripsDirectory, $"{userId:D}.json");

    public async Task<UserRecord?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_userIdsByEmail.TryGetValue(normalizedEmail, out var userId) &&
                _usersById.TryGetValue(userId, out var user))
            {
                return user;
            }

            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<UserRecord?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _usersById.TryGetValue(userId, out var user);
            return user;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<UserRecord?> CreateAsync(string normalizedEmail, string passwordHash, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_userIdsByEmail.ContainsKey(normalizedEmail))
            {
                return null;
            }

            var user = new UserRecord(Guid.NewGuid(), normalizedEmail, passwordHash, DateTimeOffset.UtcNow);
            _usersById[user.Id] = user;
            _userIdsByEmail[normalizedEmail] = user.Id;

            await SaveAccountsLockedAsync(cancellationToken);
            await SaveAccountTripsLockedAsync(user.Id, cancellationToken);
            return user;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(RefreshSessionRecord session, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _refreshSessions[session.TokenHash] = session;
            await SaveSessionsLockedAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RefreshSessionRecord?> ConsumeAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_refreshSessions.Remove(tokenHash, out var session))
            {
                return null;
            }

            await SaveSessionsLockedAsync(cancellationToken);
            return session.ExpiresAtUtc > nowUtc ? session : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RevokeForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var keys = _refreshSessions
                .Where(kv => kv.Value.UserId == userId)
                .Select(kv => kv.Key)
                .ToList();

            if (keys.Count == 0)
            {
                return;
            }

            foreach (var key in keys)
            {
                _refreshSessions.Remove(key);
            }

            await SaveSessionsLockedAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<Trip>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _trips.Values
                .Where(t => t.OwnerId == ownerId)
                .OrderBy(t => t.StartDate)
                .ThenBy(t => t.Id)
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Trip?> GetOwnedAsync(Guid ownerId, Guid tripId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _trips.TryGetValue(tripId, out var trip) && trip.OwnerId == ownerId
                ? trip
                : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Trip> CreateAsync(Trip trip, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _trips[trip.Id] = trip;
            await SaveAccountTripsLockedAsync(trip.OwnerId, cancellationToken);
            return trip;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Trip?> UpdateOwnedAsync(Trip trip, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_trips.TryGetValue(trip.Id, out var existing) || existing.OwnerId != trip.OwnerId)
            {
                return null;
            }

            _trips[trip.Id] = trip;
            await SaveAccountTripsLockedAsync(trip.OwnerId, cancellationToken);
            return trip;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteOwnedAsync(Guid ownerId, Guid tripId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_trips.TryGetValue(tripId, out var existing) || existing.OwnerId != ownerId)
            {
                return false;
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

            await SaveAccountTripsLockedAsync(ownerId, cancellationToken);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<TripEvent>> ListEventsAsync(Guid tripId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _events.Values
                .Where(e => e.TripId == tripId)
                .OrderBy(e => e.EventDate)
                .ThenBy(e => e.StartMinute)
                .ThenBy(e => e.Id)
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<TripEvent>>> ListEventsByTripIdsAsync(
        IEnumerable<Guid> tripIds,
        CancellationToken cancellationToken = default)
    {
        var idSet = tripIds.ToHashSet();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _events.Values
                .Where(e => idSet.Contains(e.TripId))
                .OrderBy(e => e.EventDate)
                .ThenBy(e => e.StartMinute)
                .ThenBy(e => e.Id)
                .GroupBy(e => e.TripId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<TripEvent>)g.ToList());
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountEventsByTripIdsAsync(
        IEnumerable<Guid> tripIds,
        CancellationToken cancellationToken = default)
    {
        var idSet = tripIds.ToHashSet();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _events.Values
                .Where(e => idSet.Contains(e.TripId))
                .GroupBy(e => e.TripId)
                .ToDictionary(g => g.Key, g => g.Count());
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TripEvent?> GetEventAsync(Guid tripId, Guid eventId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _events.TryGetValue(eventId, out var ev) && ev.TripId == tripId
                ? ev
                : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TripEvent> CreateEventAsync(TripEvent tripEvent, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _events[tripEvent.Id] = tripEvent;
            if (_trips.TryGetValue(tripEvent.TripId, out var trip))
            {
                await SaveAccountTripsLockedAsync(trip.OwnerId, cancellationToken);
            }

            return tripEvent;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TripEvent?> UpdateEventAsync(TripEvent tripEvent, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_events.TryGetValue(tripEvent.Id, out var existing) || existing.TripId != tripEvent.TripId)
            {
                return null;
            }

            _events[tripEvent.Id] = tripEvent;
            if (_trips.TryGetValue(tripEvent.TripId, out var trip))
            {
                await SaveAccountTripsLockedAsync(trip.OwnerId, cancellationToken);
            }

            return tripEvent;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteEventAsync(Guid tripId, Guid eventId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_events.TryGetValue(eventId, out var existing) || existing.TripId != tripId)
            {
                return false;
            }

            _events.Remove(eventId);
            if (_trips.TryGetValue(tripId, out var trip))
            {
                await SaveAccountTripsLockedAsync(trip.OwnerId, cancellationToken);
            }

            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void InitializeFromDisk(bool seedDefaultAccount)
    {
        Directory.CreateDirectory(_dataDirectory);
        Directory.CreateDirectory(_tripsDirectory);

        if (File.Exists(_accountsFilePath))
        {
            var raw = File.ReadAllText(_accountsFilePath);
            var doc = JsonSerializer.Deserialize<AccountsDocument>(raw, JsonOptions);
            if (doc?.Accounts is not null)
            {
                foreach (var entry in doc.Accounts)
                {
                    var normalizedEmail = (entry.Email ?? string.Empty).Trim().ToLowerInvariant();
                    if (entry.Id == Guid.Empty ||
                        string.IsNullOrEmpty(normalizedEmail) ||
                        string.IsNullOrEmpty(entry.PasswordHash) ||
                        _userIdsByEmail.ContainsKey(normalizedEmail))
                    {
                        continue;
                    }

                    var user = new UserRecord(entry.Id, normalizedEmail, entry.PasswordHash, entry.CreatedAtUtc);
                    _usersById[user.Id] = user;
                    _userIdsByEmail[normalizedEmail] = user.Id;
                }
            }
        }

        foreach (var user in _usersById.Values)
        {
            var tripsPath = GetAccountTripsFilePath(user.Id);
            if (!File.Exists(tripsPath))
            {
                WriteJsonAtomicallySync(tripsPath, BuildAccountTripsDocument(user.Id));
                continue;
            }

            var rawTrips = File.ReadAllText(tripsPath);
            var tripsDoc = JsonSerializer.Deserialize<AccountTripsDocument>(rawTrips, JsonOptions);
            if (tripsDoc?.Trips is null)
            {
                continue;
            }

            foreach (var savedTrip in tripsDoc.Trips)
            {
                if (savedTrip.Id == Guid.Empty)
                {
                    continue;
                }

                var trip = new Trip
                {
                    Id = savedTrip.Id,
                    OwnerId = user.Id,
                    Name = savedTrip.Name ?? string.Empty,
                    Destination = savedTrip.Destination ?? string.Empty,
                    StartDate = savedTrip.StartDate,
                    EndDate = savedTrip.EndDate,
                    Notes = savedTrip.Notes ?? string.Empty,
                    Budget = savedTrip.Budget
                };
                _trips[trip.Id] = trip;

                if (savedTrip.Events is null)
                {
                    continue;
                }

                foreach (var savedEvent in savedTrip.Events)
                {
                    if (savedEvent.Id == Guid.Empty)
                    {
                        continue;
                    }

                    _events[savedEvent.Id] = new TripEvent
                    {
                        Id = savedEvent.Id,
                        TripId = trip.Id,
                        EventDate = savedEvent.EventDate,
                        StartMinute = savedEvent.StartMinute,
                        EndMinute = savedEvent.EndMinute,
                        Title = savedEvent.Title ?? string.Empty,
                        Location = savedEvent.Location ?? string.Empty,
                        LocationLatitude = savedEvent.LocationLatitude,
                        LocationLongitude = savedEvent.LocationLongitude,
                        LocationPlaceId = savedEvent.LocationPlaceId,
                        Notes = savedEvent.Notes ?? string.Empty,
                        Category = savedEvent.Category,
                        Cost = savedEvent.Cost
                    };
                }
            }
        }

        if (File.Exists(_sessionsFilePath))
        {
            var nowUtc = DateTimeOffset.UtcNow;
            var rawSessions = File.ReadAllText(_sessionsFilePath);
            var sessionsDoc = JsonSerializer.Deserialize<SessionsDocument>(rawSessions, JsonOptions);
            if (sessionsDoc?.Sessions is not null)
            {
                foreach (var session in sessionsDoc.Sessions)
                {
                    if (!string.IsNullOrEmpty(session.TokenHash) &&
                        _usersById.ContainsKey(session.UserId) &&
                        session.ExpiresAtUtc > nowUtc)
                    {
                        _refreshSessions[session.TokenHash] = session;
                    }
                }
            }
        }

        if (seedDefaultAccount && !_userIdsByEmail.ContainsKey(WayraStorageOptions.DefaultDevEmail))
        {
            var defaultUser = new UserRecord(
                Guid.NewGuid(),
                WayraStorageOptions.DefaultDevEmail,
                PasswordHasher.Hash(WayraStorageOptions.DefaultDevPassword),
                DateTimeOffset.UtcNow);

            _usersById[defaultUser.Id] = defaultUser;
            _userIdsByEmail[defaultUser.Email] = defaultUser.Id;

            WriteJsonAtomicallySync(_accountsFilePath, BuildAccountsDocument());
            WriteJsonAtomicallySync(GetAccountTripsFilePath(defaultUser.Id), BuildAccountTripsDocument(defaultUser.Id));
        }
        else if (!File.Exists(_accountsFilePath))
        {
            WriteJsonAtomicallySync(_accountsFilePath, BuildAccountsDocument());
        }
    }

    private AccountsDocument BuildAccountsDocument()
    {
        var list = _usersById.Values
            .OrderBy(u => u.CreatedAtUtc)
            .ThenBy(u => u.Email, StringComparer.OrdinalIgnoreCase)
            .Select(u => new SavedAccountRecord(
                u.Id,
                u.Email,
                u.PasswordHash,
                $"trips/{u.Id:D}.json",
                u.CreatedAtUtc))
            .ToList();

        return new AccountsDocument(list);
    }

    private AccountTripsDocument BuildAccountTripsDocument(Guid ownerId)
    {
        var email = _usersById.TryGetValue(ownerId, out var user) ? user.Email : string.Empty;
        var ownedTrips = _trips.Values
            .Where(t => t.OwnerId == ownerId)
            .OrderBy(t => t.StartDate)
            .ThenBy(t => t.Id)
            .Select(t =>
            {
                var tripEvents = _events.Values
                    .Where(e => e.TripId == t.Id)
                    .OrderBy(e => e.EventDate)
                    .ThenBy(e => e.StartMinute)
                    .ThenBy(e => e.Id)
                    .Select(e => new SavedTripEventRecord(
                        e.Id,
                        e.EventDate,
                        e.StartMinute,
                        e.EndMinute,
                        e.Title,
                        e.Location,
                        e.Notes,
                        e.Category,
                        e.Cost,
                        e.LocationLatitude,
                        e.LocationLongitude,
                        e.LocationPlaceId))
                    .ToList();

                return new SavedTripRecord(
                    t.Id,
                    t.Name,
                    t.Destination,
                    t.StartDate,
                    t.EndDate,
                    t.Notes,
                    t.Budget,
                    tripEvents);
            })
            .ToList();

        return new AccountTripsDocument(ownerId, email, DateTimeOffset.UtcNow, ownedTrips);
    }

    private SessionsDocument BuildSessionsDocument()
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var active = _refreshSessions.Values
            .Where(s => s.ExpiresAtUtc > nowUtc && _usersById.ContainsKey(s.UserId))
            .OrderBy(s => s.ExpiresAtUtc)
            .ToList();

        return new SessionsDocument(active);
    }

    private Task SaveAccountsLockedAsync(CancellationToken cancellationToken)
        => WriteJsonAtomicallyAsync(_accountsFilePath, BuildAccountsDocument(), cancellationToken);

    private Task SaveAccountTripsLockedAsync(Guid ownerId, CancellationToken cancellationToken)
        => WriteJsonAtomicallyAsync(GetAccountTripsFilePath(ownerId), BuildAccountTripsDocument(ownerId), cancellationToken);

    private Task SaveSessionsLockedAsync(CancellationToken cancellationToken)
        => WriteJsonAtomicallyAsync(_sessionsFilePath, BuildSessionsDocument(), cancellationToken);

    private static async Task WriteJsonAtomicallyAsync<T>(string targetPath, T document, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, document, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* Best-effort temp cleanup */ }
            }
        }
    }

    private static void WriteJsonAtomicallySync<T>(string targetPath, T document)
    {
        var directory = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            var json = JsonSerializer.Serialize(document, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* Best-effort temp cleanup */ }
            }
        }
    }

    private sealed record AccountsDocument(IReadOnlyList<SavedAccountRecord> Accounts);

    private sealed record SavedAccountRecord(
        Guid Id,
        string Email,
        string PasswordHash,
        string TripsFile,
        DateTimeOffset CreatedAtUtc);

    private sealed record AccountTripsDocument(
        Guid AccountId,
        string Email,
        DateTimeOffset UpdatedAtUtc,
        IReadOnlyList<SavedTripRecord> Trips);

    private sealed record SavedTripRecord(
        Guid Id,
        string Name,
        string Destination,
        DateOnly StartDate,
        DateOnly EndDate,
        string Notes,
        decimal Budget,
        IReadOnlyList<SavedTripEventRecord> Events);

    private sealed record SavedTripEventRecord(
        Guid Id,
        DateOnly EventDate,
        int StartMinute,
        int EndMinute,
        string Title,
        string Location,
        string Notes,
        ExpenseCategory Category,
        decimal Cost,
        double? LocationLatitude = null,
        double? LocationLongitude = null,
        string? LocationPlaceId = null);

    private sealed record SessionsDocument(IReadOnlyList<RefreshSessionRecord> Sessions);
}
