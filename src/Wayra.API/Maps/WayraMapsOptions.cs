namespace Wayra.API.Maps;

public sealed class WayraMapsOptions
{
    public const string SectionName = "Maps";

    public string? GoogleApiKey { get; set; }
    public string PhotonBaseUrl { get; set; } = "https://photon.komoot.io/";
    public string NominatimBaseUrl { get; set; } = "https://nominatim.openstreetmap.org/";
    public string OsmTileBaseUrl { get; set; } = "https://tile.openstreetmap.org/";
    public string GooglePlacesBaseUrl { get; set; } = "https://places.googleapis.com/";
    public string GoogleStaticMapsBaseUrl { get; set; } = "https://maps.googleapis.com/";
    public string UserAgent { get; set; } = "WayraTravelPlanner/1.0";
}
