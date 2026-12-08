using Avalonia;
using Avalonia.Media.Imaging;

namespace Wayra.Mobile.Services;

/// <summary>
/// Safely decodes PNG/image bytes into an Avalonia <see cref="Bitmap"/> when an Avalonia application
/// render platform is active, returning null cleanly in headless unit-test environments.
/// </summary>
public static class SafeBitmapLoader
{
    public static Bitmap? TryDecode(byte[]? imageBytes)
    {
        if (imageBytes is null || imageBytes.Length == 0 || Application.Current is null)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(imageBytes, writable: false);
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }
}
