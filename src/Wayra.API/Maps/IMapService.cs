using Wayra.Domain.Contracts;

namespace Wayra.API.Maps;

public interface IMapService
{
    Task<PlaceSearchResponse> AutocompleteAsync(string query, string? near, CancellationToken cancellationToken = default);
    Task<PlaceSuggestionDto?> ResolvePlaceAsync(string placeId, CancellationToken cancellationToken = default);
    Task<byte[]?> GetStaticMapAsync(double latitude, double longitude, int zoom, CancellationToken cancellationToken = default);
    Task<byte[]?> GetOsmTileAsync(int zoom, int x, int y, CancellationToken cancellationToken = default);
}
