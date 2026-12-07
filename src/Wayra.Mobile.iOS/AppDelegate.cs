using Avalonia;
using Avalonia.iOS;
using Foundation;

namespace Wayra.Mobile.iOS;

[Register("AppDelegate")]
public partial class AppDelegate : AvaloniaAppDelegate<Wayra.Mobile.App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }
}
