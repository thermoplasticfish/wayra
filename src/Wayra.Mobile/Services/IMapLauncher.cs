namespace Wayra.Mobile.Services;

/// <summary>
/// Opens external map URIs using the host platform's universal link or browser handler.
/// </summary>
public interface IMapLauncher
{
    Task<bool> LaunchUriAsync(Uri uri);
}
