using Wayra.API.Maps;
using Wayra.Domain.Contracts;
using Wayra.Domain.Validation;

namespace Wayra.API.Endpoints;

public static class MapEndpoints
{
    public static RouteGroupBuilder MapMapEndpoints(this RouteGroupBuilder group)
    {
        group.RequireAuthorization();
        group.MapGet("/autocomplete", AutocompleteAsync);
        group.MapGet("/places/{placeId}", ResolvePlaceAsync);
        group.MapGet("/static", GetStaticMapAsync);
        group.MapGet("/tiles/{z:int}/{x:int}/{y:int}", GetOsmTileAsync);
        return group;
    }

    private static async Task<IResult> AutocompleteAsync(
        string? q,
        string? near,
        IMapService maps,
        CancellationToken cancellationToken)
    {
        if (q is not null && q.Length > WayraValidation.MaxLocationLength)
        {
            return Results.BadRequest(new ApiErrorResponse(
                "query_too_long",
                $"Location query must be {WayraValidation.MaxLocationLength} characters or fewer."));
        }

        if (near is not null && near.Length > WayraValidation.MaxDestinationLength)
        {
            return Results.BadRequest(new ApiErrorResponse(
                "near_too_long",
                $"Destination hint must be {WayraValidation.MaxDestinationLength} characters or fewer."));
        }

        var response = await maps.AutocompleteAsync(q ?? string.Empty, near, cancellationToken);
        return Results.Ok(response);
    }

    private static async Task<IResult> ResolvePlaceAsync(
        string placeId,
        IMapService maps,
        CancellationToken cancellationToken)
    {
        if (!HybridMapService.IsValidPlaceId(placeId))
        {
            return Results.BadRequest(new ApiErrorResponse("invalid_place_id", "Invalid place identifier."));
        }

        var place = await maps.ResolvePlaceAsync(placeId, cancellationToken);
        return place is null
            ? Results.NotFound(new ApiErrorResponse("place_not_found", "Place details were not found."))
            : Results.Ok(place);
    }

    private static async Task<IResult> GetStaticMapAsync(
        double lat,
        double lon,
        int? zoom,
        IMapService maps,
        CancellationToken cancellationToken)
    {
        if (!double.IsFinite(lat) || !double.IsFinite(lon) || lat < -90.0 || lat > 90.0 || lon < -180.0 || lon > 180.0)
        {
            return Results.BadRequest(new ApiErrorResponse(
                "invalid_coordinates",
                "Latitude must be between -90 and 90 and longitude between -180 and 180."));
        }

        var bytes = await maps.GetStaticMapAsync(lat, lon, zoom ?? 15, cancellationToken);
        return bytes is null
            ? Results.NoContent()
            : Results.File(bytes, "image/png");
    }

    private static async Task<IResult> GetOsmTileAsync(
        int z,
        int x,
        int y,
        IMapService maps,
        CancellationToken cancellationToken)
    {
        if (z is < 0 or > 19)
        {
            return Results.BadRequest(new ApiErrorResponse("invalid_tile", "Tile zoom must be between 0 and 19."));
        }

        var maxIndex = (1 << z) - 1;
        if (x < 0 || x > maxIndex || y < 0 || y > maxIndex)
        {
            return Results.BadRequest(new ApiErrorResponse("invalid_tile", "Tile coordinates are out of range."));
        }

        var bytes = await maps.GetOsmTileAsync(z, x, y, cancellationToken);
        return bytes is null
            ? Results.Json(
                new ApiErrorResponse("map_unavailable", "Map preview is temporarily unavailable."),
                statusCode: StatusCodes.Status502BadGateway)
            : Results.File(bytes, "image/png");
    }
}
