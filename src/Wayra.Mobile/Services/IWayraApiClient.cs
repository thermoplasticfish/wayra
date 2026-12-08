using Wayra.Domain.Contracts;

namespace Wayra.Mobile.Services;

public interface IWayraApiClient
{
    Task<AppShellScreenDto> GetShellScreenAsync(CancellationToken cancellationToken = default);
    Task<TripsScreenDto> GetTripsScreenAsync(CancellationToken cancellationToken = default);
    Task<TripWorkspaceScreenDto> GetTripWorkspaceScreenAsync(Guid tripId, CancellationToken cancellationToken = default);
    Task<ItineraryOverviewScreenDto> GetItineraryOverviewAsync(CancellationToken cancellationToken = default);
    Task<BudgetOverviewScreenDto> GetBudgetOverviewAsync(CancellationToken cancellationToken = default);

    Task<TripDetailDto> CreateTripAsync(CreateTripRequest request, CancellationToken cancellationToken = default);
    Task<TripDetailDto> UpdateTripAsync(Guid tripId, UpdateTripRequest request, CancellationToken cancellationToken = default);
    Task<TripDetailDto> UpdateTripBudgetAsync(Guid tripId, UpdateTripBudgetRequest request, CancellationToken cancellationToken = default);
    Task DeleteTripAsync(Guid tripId, CancellationToken cancellationToken = default);

    Task<TripEventDto> CreateTripEventAsync(Guid tripId, UpsertTripEventRequest request, CancellationToken cancellationToken = default);
    Task<TripEventDto> UpdateTripEventAsync(Guid tripId, Guid eventId, UpsertTripEventRequest request, CancellationToken cancellationToken = default);
    Task DeleteTripEventAsync(Guid tripId, Guid eventId, CancellationToken cancellationToken = default);

    Task<PlaceSearchResponse> SearchPlacesAsync(string query, string? near = null, CancellationToken cancellationToken = default);
    Task<PlaceSuggestionDto?> ResolvePlaceAsync(string placeId, CancellationToken cancellationToken = default);
    Task<byte[]?> GetStaticMapImageAsync(double latitude, double longitude, int zoom = 15, CancellationToken cancellationToken = default);
    Task<byte[]?> GetMapTileImageAsync(int zoom, int x, int y, CancellationToken cancellationToken = default);
}
