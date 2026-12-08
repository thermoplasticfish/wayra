using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Wayra.Domain.Contracts;
using Wayra.Domain.Validation;

namespace Wayra.API.Maps;

public sealed partial class HybridMapService : IMapService
{
    public const string HttpClientName = "WayraExternalMaps";
    private const int MaxSuggestions = 5;

    [GeneratedRegex("^[A-Za-z0-9_\\-]{1,200}$", RegexOptions.Compiled)]
    private static partial Regex ValidPlaceIdRegex();

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<WayraMapsOptions> _optionsMonitor;
    private readonly IMemoryCache _cache;

    public HybridMapService(
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<WayraMapsOptions> optionsMonitor,
        IMemoryCache cache)
    {
        _httpClientFactory = httpClientFactory;
        _optionsMonitor = optionsMonitor;
        _cache = cache;
    }

    public static bool IsValidPlaceId(string? placeId)
        => !string.IsNullOrWhiteSpace(placeId) && ValidPlaceIdRegex().IsMatch(placeId.Trim());

    public async Task<PlaceSearchResponse> AutocompleteAsync(
        string query,
        string? near,
        CancellationToken cancellationToken = default)
    {
        var options = _optionsMonitor.CurrentValue;
        var hasGoogleKey = !string.IsNullOrWhiteSpace(options.GoogleApiKey);
        var trimmedQuery = (query ?? string.Empty).Trim();
        var trimmedNear = string.IsNullOrWhiteSpace(near) ? null : near.Trim();

        if (trimmedQuery.Length < 2)
        {
            return new PlaceSearchResponse(hasGoogleKey ? "google" : "osm", []);
        }

        var cacheKey = $"ac:{(hasGoogleKey ? "google" : "osm")}:{trimmedNear?.ToLowerInvariant() ?? ""}:{trimmedQuery.ToLowerInvariant()}";
        if (_cache.TryGetValue(cacheKey, out PlaceSearchResponse? cached) && cached is not null)
        {
            return cached;
        }

        PlaceSearchResponse? response = null;
        if (hasGoogleKey)
        {
            response = await TryGoogleAutocompleteAsync(options, trimmedQuery, trimmedNear, cancellationToken);
        }

        response ??= await SearchOpenStreetMapAsync(options, trimmedQuery, trimmedNear, cancellationToken);

        _cache.Set(cacheKey, response, TimeSpan.FromMinutes(10));
        return response;
    }

    public async Task<PlaceSuggestionDto?> ResolvePlaceAsync(string placeId, CancellationToken cancellationToken = default)
    {
        if (!IsValidPlaceId(placeId))
        {
            return null;
        }

        var trimmedId = placeId.Trim();
        var options = _optionsMonitor.CurrentValue;
        if (string.IsNullOrWhiteSpace(options.GoogleApiKey))
        {
            return null;
        }

        var cacheKey = $"place:{trimmedId}";
        if (_cache.TryGetValue(cacheKey, out PlaceSuggestionDto? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            var client = CreateClient(options);
            var endpoint = BuildUrl(options.GooglePlacesBaseUrl, $"v1/places/{Uri.EscapeDataString(trimmedId)}");
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            req.Headers.Add("X-Goog-Api-Key", options.GoogleApiKey);
            req.Headers.Add("X-Goog-FieldMask", "id,displayName,formattedAddress,location");

            using var res = await client.SendAsync(req, cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            using var stream = await res.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;

            var id = GetString(root, "id") ?? trimmedId;
            var primary = root.TryGetProperty("displayName", out var dn) ? GetString(dn, "text") ?? string.Empty : string.Empty;
            var formattedAddress = GetString(root, "formattedAddress") ?? string.Empty;

            double? lat = null;
            double? lon = null;
            if (root.TryGetProperty("location", out var loc))
            {
                lat = GetDouble(loc, "latitude");
                lon = GetDouble(loc, "longitude");
            }

            var displayText = string.IsNullOrWhiteSpace(formattedAddress)
                ? primary
                : !string.IsNullOrWhiteSpace(primary) &&
                  !formattedAddress.Contains(primary, StringComparison.OrdinalIgnoreCase)
                    ? $"{primary}, {formattedAddress}"
                    : formattedAddress;

            displayText = Truncate(displayText, WayraValidation.MaxLocationLength);
            if (string.IsNullOrWhiteSpace(primary))
            {
                primary = displayText;
            }

            var dto = new PlaceSuggestionDto(
                displayText,
                primary,
                formattedAddress,
                lat,
                lon,
                id,
                "google");

            _cache.Set(cacheKey, dto, TimeSpan.FromHours(24));
            return dto;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<byte[]?> GetStaticMapAsync(
        double latitude,
        double longitude,
        int zoom,
        CancellationToken cancellationToken = default)
    {
        var options = _optionsMonitor.CurrentValue;
        if (string.IsNullOrWhiteSpace(options.GoogleApiKey))
        {
            return null;
        }

        var clampedZoom = Math.Clamp(zoom, 1, 20);
        var cacheKey = string.Create(
            CultureInfo.InvariantCulture,
            $"static:{latitude:F5}:{longitude:F5}:{clampedZoom}");

        if (_cache.TryGetValue(cacheKey, out byte[]? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            var client = CreateClient(options);
            var latStr = latitude.ToString("F6", CultureInfo.InvariantCulture);
            var lonStr = longitude.ToString("F6", CultureInfo.InvariantCulture);
            var endpoint = BuildUrl(
                options.GoogleStaticMapsBaseUrl,
                $"maps/api/staticmap?center={latStr},{lonStr}&zoom={clampedZoom}&size=520x200&scale=2&maptype=roadmap&key={Uri.EscapeDataString(options.GoogleApiKey)}");

            using var res = await client.GetAsync(endpoint, cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            var mediaType = res.Content.Headers.ContentType?.MediaType;
            if (mediaType is not null && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var bytes = await res.Content.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length == 0)
            {
                return null;
            }

            _cache.Set(cacheKey, bytes, TimeSpan.FromMinutes(30));
            return bytes;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<byte[]?> GetOsmTileAsync(int zoom, int x, int y, CancellationToken cancellationToken = default)
    {
        if (zoom is < 0 or > 19)
        {
            return null;
        }

        var maxIndex = (1 << zoom) - 1;
        if (x < 0 || x > maxIndex || y < 0 || y > maxIndex)
        {
            return null;
        }

        var cacheKey = $"tile:{zoom}:{x}:{y}";
        if (_cache.TryGetValue(cacheKey, out byte[]? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            var options = _optionsMonitor.CurrentValue;
            var client = CreateClient(options);
            var endpoint = BuildUrl(options.OsmTileBaseUrl, $"{zoom}/{x}/{y}.png");

            using var res = await client.GetAsync(endpoint, cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            var mediaType = res.Content.Headers.ContentType?.MediaType;
            if (mediaType is not null && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var bytes = await res.Content.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length == 0)
            {
                return null;
            }

            _cache.Set(cacheKey, bytes, TimeSpan.FromHours(6));
            return bytes;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<PlaceSearchResponse?> TryGoogleAutocompleteAsync(
        WayraMapsOptions options,
        string query,
        string? near,
        CancellationToken cancellationToken)
    {
        try
        {
            var biasCoords = near is not null
                ? await ResolveBiasCoordinatesAsync(options, near, cancellationToken)
                : null;

            var client = CreateClient(options);
            var endpoint = BuildUrl(options.GooglePlacesBaseUrl, "v1/places:autocomplete");

            object body = biasCoords is { } coords
                ? new
                {
                    input = query,
                    locationBias = new
                    {
                        circle = new
                        {
                            center = new { latitude = coords.Lat, longitude = coords.Lon },
                            radius = 50000.0
                        }
                    }
                }
                : new { input = query };

            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(body)
            };
            req.Headers.Add("X-Goog-Api-Key", options.GoogleApiKey);
            req.Headers.Add(
                "X-Goog-FieldMask",
                "suggestions.placePrediction.placeId,suggestions.placePrediction.text.text,suggestions.placePrediction.structuredFormat");

            using var res = await client.SendAsync(req, cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            using var stream = await res.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            var results = new List<PlaceSuggestionDto>(MaxSuggestions);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (doc.RootElement.TryGetProperty("suggestions", out var suggestions) &&
                suggestions.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in suggestions.EnumerateArray())
                {
                    if (!item.TryGetProperty("placePrediction", out var pred))
                    {
                        continue;
                    }

                    var placeId = GetString(pred, "placeId");
                    var fullText = pred.TryGetProperty("text", out var textObj)
                        ? GetString(textObj, "text") ?? string.Empty
                        : string.Empty;

                    string primary = string.Empty;
                    string secondary = string.Empty;
                    if (pred.TryGetProperty("structuredFormat", out var sf))
                    {
                        if (sf.TryGetProperty("mainText", out var mainObj))
                        {
                            primary = GetString(mainObj, "text") ?? string.Empty;
                        }
                        if (sf.TryGetProperty("secondaryText", out var secObj))
                        {
                            secondary = GetString(secObj, "text") ?? string.Empty;
                        }
                    }

                    if (string.IsNullOrWhiteSpace(fullText))
                    {
                        fullText = string.IsNullOrWhiteSpace(secondary)
                            ? primary
                            : $"{primary}, {secondary}";
                    }

                    var displayText = Truncate(fullText, WayraValidation.MaxLocationLength);
                    if (string.IsNullOrWhiteSpace(displayText))
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(primary))
                    {
                        primary = displayText;
                    }

                    if (!seen.Add(displayText))
                    {
                        continue;
                    }

                    results.Add(new PlaceSuggestionDto(
                        displayText,
                        primary,
                        secondary,
                        null,
                        null,
                        placeId,
                        "google"));

                    if (results.Count >= MaxSuggestions)
                    {
                        break;
                    }
                }
            }

            return new PlaceSearchResponse("google", results);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<PlaceSearchResponse> SearchOpenStreetMapAsync(
        WayraMapsOptions options,
        string query,
        string? near,
        CancellationToken cancellationToken)
    {
        var biasCoords = near is not null
            ? await ResolveBiasCoordinatesAsync(options, near, cancellationToken)
            : null;

        var photonResults = await TryPhotonSearchAsync(options, query, biasCoords, MaxSuggestions, cancellationToken);
        if (photonResults is not null)
        {
            return new PlaceSearchResponse("osm", photonResults);
        }

        var nominatimQuery = biasCoords is null && near is not null &&
                             !query.Contains(near, StringComparison.OrdinalIgnoreCase)
            ? $"{query}, {near}"
            : query;
        var nominatimResults = await TryNominatimSearchAsync(options, nominatimQuery, MaxSuggestions, cancellationToken);
        return new PlaceSearchResponse("osm", nominatimResults ?? []);
    }

    private async Task<(double Lat, double Lon)?> ResolveBiasCoordinatesAsync(
        WayraMapsOptions options,
        string near,
        CancellationToken cancellationToken)
    {
        var cacheKey = $"bias:{near.ToLowerInvariant()}";
        if (_cache.TryGetValue(cacheKey, out (double Lat, double Lon)? cached))
        {
            return cached;
        }

        var results = await TryPhotonSearchAsync(options, near, biasCoords: null, limit: 1, cancellationToken)
                      ?? await TryNominatimSearchAsync(options, near, limit: 1, cancellationToken);

        (double Lat, double Lon)? coords = results is { Count: > 0 } &&
                                           results[0].Latitude.HasValue &&
                                           results[0].Longitude.HasValue
            ? (results[0].Latitude!.Value, results[0].Longitude!.Value)
            : null;

        _cache.Set(cacheKey, coords, coords.HasValue ? TimeSpan.FromHours(24) : TimeSpan.FromMinutes(15));
        return coords;
    }

    private async Task<List<PlaceSuggestionDto>?> TryPhotonSearchAsync(
        WayraMapsOptions options,
        string query,
        (double Lat, double Lon)? biasCoords,
        int limit,
        CancellationToken cancellationToken)
    {
        try
        {
            var client = CreateClient(options);
            var url = $"api?q={Uri.EscapeDataString(query)}&limit={limit}";
            if (biasCoords is { } coords)
            {
                url += string.Create(
                    CultureInfo.InvariantCulture,
                    $"&lat={coords.Lat:F6}&lon={coords.Lon:F6}&location_bias_scale=0.5");
            }

            using var res = await client.GetAsync(BuildUrl(options.PhotonBaseUrl, url), cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            using var stream = await res.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            var list = new List<PlaceSuggestionDto>(limit);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!doc.RootElement.TryGetProperty("features", out var features) ||
                features.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            foreach (var feature in features.EnumerateArray())
            {
                if (!feature.TryGetProperty("geometry", out var geometry) ||
                    !geometry.TryGetProperty("coordinates", out var coordArray) ||
                    coordArray.ValueKind != JsonValueKind.Array ||
                    coordArray.GetArrayLength() < 2)
                {
                    continue;
                }

                // Photon GeoJSON uses [longitude, latitude].
                if (!coordArray[0].TryGetDouble(out var lon) || !coordArray[1].TryGetDouble(out var lat))
                {
                    continue;
                }

                if (!feature.TryGetProperty("properties", out var props))
                {
                    continue;
                }

                var name = GetString(props, "name");
                var houseNumber = GetString(props, "housenumber");
                var street = GetString(props, "street");
                var city = GetString(props, "city") ?? GetString(props, "town") ?? GetString(props, "village");
                var state = GetString(props, "state");
                var country = GetString(props, "country");

                var streetLine = JoinNonEmpty(" ", houseNumber, street);
                var primary = !string.IsNullOrWhiteSpace(name)
                    ? name!
                    : !string.IsNullOrWhiteSpace(streetLine)
                        ? streetLine
                        : city ?? country ?? string.Empty;

                if (string.IsNullOrWhiteSpace(primary))
                {
                    continue;
                }

                var secondaryParts = new List<string>(4);
                if (!string.IsNullOrWhiteSpace(name) &&
                    !string.IsNullOrWhiteSpace(streetLine) &&
                    !streetLine.Equals(primary, StringComparison.OrdinalIgnoreCase))
                {
                    secondaryParts.Add(streetLine);
                }

                foreach (var part in new[] { city, state, country })
                {
                    if (!string.IsNullOrWhiteSpace(part) &&
                        !part.Equals(primary, StringComparison.OrdinalIgnoreCase) &&
                        !secondaryParts.Any(s => s.Equals(part, StringComparison.OrdinalIgnoreCase)))
                    {
                        secondaryParts.Add(part);
                    }
                }

                var secondary = string.Join(", ", secondaryParts);
                var displayText = Truncate(
                    string.IsNullOrWhiteSpace(secondary) ? primary : $"{primary}, {secondary}",
                    WayraValidation.MaxLocationLength);

                if (!seen.Add(displayText))
                {
                    continue;
                }

                list.Add(new PlaceSuggestionDto(
                    displayText,
                    primary,
                    secondary,
                    lat,
                    lon,
                    null,
                    "osm"));

                if (list.Count >= limit)
                {
                    break;
                }
            }

            return list;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<PlaceSuggestionDto>?> TryNominatimSearchAsync(
        WayraMapsOptions options,
        string query,
        int limit,
        CancellationToken cancellationToken)
    {
        try
        {
            var client = CreateClient(options);
            var endpoint = BuildUrl(
                options.NominatimBaseUrl,
                $"search?format=jsonv2&q={Uri.EscapeDataString(query)}&limit={limit}&addressdetails=1");

            using var res = await client.GetAsync(endpoint, cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            using var stream = await res.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            var list = new List<PlaceSuggestionDto>(limit);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var latStr = GetString(item, "lat");
                var lonStr = GetString(item, "lon");
                if (!double.TryParse(latStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
                    !double.TryParse(lonStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
                {
                    continue;
                }

                var displayName = GetString(item, "display_name") ?? string.Empty;
                var name = GetString(item, "name");
                var firstComma = displayName.IndexOf(',');
                var primary = !string.IsNullOrWhiteSpace(name)
                    ? name!
                    : firstComma > 0
                        ? displayName[..firstComma].Trim()
                        : displayName;

                var secondary = firstComma > 0 && firstComma + 1 < displayName.Length
                    ? displayName[(firstComma + 1)..].Trim()
                    : string.Empty;

                var displayText = Truncate(
                    string.IsNullOrWhiteSpace(displayName) ? primary : displayName,
                    WayraValidation.MaxLocationLength);

                if (string.IsNullOrWhiteSpace(displayText) || !seen.Add(displayText))
                {
                    continue;
                }

                list.Add(new PlaceSuggestionDto(
                    displayText,
                    string.IsNullOrWhiteSpace(primary) ? displayText : primary,
                    secondary,
                    lat,
                    lon,
                    null,
                    "osm"));

                if (list.Count >= limit)
                {
                    break;
                }
            }

            return list;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private HttpClient CreateClient(WayraMapsOptions options)
    {
        var client = _httpClientFactory.CreateClient(HttpClientName);
        if (!client.DefaultRequestHeaders.UserAgent.Any() && !string.IsNullOrWhiteSpace(options.UserAgent))
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        }
        return client;
    }

    private static string BuildUrl(string baseUrl, string relative)
    {
        var normalizedBase = baseUrl.EndsWith('/') ? baseUrl : $"{baseUrl}/";
        return string.Concat(normalizedBase, relative.TrimStart('/'));
    }

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;

    private static double? GetDouble(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.TryGetDouble(out var number)
            ? number
            : null;

    private static string JoinNonEmpty(string separator, params string?[] parts)
        => string.Join(separator, parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    private static string Truncate(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength].TrimEnd();
    }
}
