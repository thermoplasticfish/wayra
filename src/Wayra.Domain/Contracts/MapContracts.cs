namespace Wayra.Domain.Contracts;

public sealed record PlaceSuggestionDto(
    string DisplayText,
    string PrimaryText,
    string SecondaryText,
    double? Latitude,
    double? Longitude,
    string? PlaceId,
    string Provider);

public sealed record PlaceSearchResponse(
    string Provider,
    IReadOnlyList<PlaceSuggestionDto> Suggestions);
