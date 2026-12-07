using Wayra.Domain.Models;

namespace Wayra.API.Repositories;

public interface ITripRepository
{
    Task<IReadOnlyList<Trip>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default);
    Task<Trip?> GetOwnedAsync(Guid ownerId, Guid tripId, CancellationToken cancellationToken = default);
    Task<Trip> CreateAsync(Trip trip, CancellationToken cancellationToken = default);
    Task<Trip?> UpdateOwnedAsync(Trip trip, CancellationToken cancellationToken = default);
    Task<bool> DeleteOwnedAsync(Guid ownerId, Guid tripId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TripEvent>> ListEventsAsync(Guid tripId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<TripEvent>>> ListEventsByTripIdsAsync(IEnumerable<Guid> tripIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, int>> CountEventsByTripIdsAsync(IEnumerable<Guid> tripIds, CancellationToken cancellationToken = default);
    Task<TripEvent?> GetEventAsync(Guid tripId, Guid eventId, CancellationToken cancellationToken = default);
    Task<TripEvent> CreateEventAsync(TripEvent tripEvent, CancellationToken cancellationToken = default);
    Task<TripEvent?> UpdateEventAsync(TripEvent tripEvent, CancellationToken cancellationToken = default);
    Task<bool> DeleteEventAsync(Guid tripId, Guid eventId, CancellationToken cancellationToken = default);
}
