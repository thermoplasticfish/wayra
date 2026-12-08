using System.Globalization;

namespace Wayra.Domain.Maps;

/// <summary>
/// Builds cross-platform Google Maps universal links that open the Google Maps app when installed
/// or fall back to the browser.
/// </summary>
public static class GoogleMapsUrlBuilder
{
    public static Uri? BuildSearchUri(
        string? location,
        double? latitude,
        double? longitude,
        string? placeId,
        string? destinationHint = null)
    {
        var trimmedLocation = (location ?? string.Empty).Trim();
        var trimmedPlaceId = string.IsNullOrWhiteSpace(placeId) ? null : placeId.Trim();
        var hasCoords = latitude.HasValue && longitude.HasValue &&
                        double.IsFinite(latitude.Value) && double.IsFinite(longitude.Value);

        if (string.IsNullOrEmpty(trimmedLocation) && trimmedPlaceId is null && !hasCoords)
        {
            return null;
        }

        string query;
        if (trimmedPlaceId is not null)
        {
            if (!string.IsNullOrEmpty(trimmedLocation))
            {
                query = trimmedLocation;
            }
            else if (hasCoords)
            {
                query = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:F6},{1:F6}",
                    latitude!.Value,
                    longitude!.Value);
            }
            else
            {
                query = trimmedPlaceId;
            }

            var url = $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(query)}&query_place_id={Uri.EscapeDataString(trimmedPlaceId)}";
            return new Uri(url, UriKind.Absolute);
        }

        if (hasCoords)
        {
            query = string.Format(
                CultureInfo.InvariantCulture,
                "{0:F6},{1:F6}",
                latitude!.Value,
                longitude!.Value);
        }
        else
        {
            var trimmedHint = (destinationHint ?? string.Empty).Trim();
            query = !string.IsNullOrEmpty(trimmedHint) &&
                    !trimmedLocation.Contains(trimmedHint, StringComparison.OrdinalIgnoreCase)
                ? $"{trimmedLocation}, {trimmedHint}"
                : trimmedLocation;
        }

        return new Uri($"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(query)}", UriKind.Absolute);
    }
}
