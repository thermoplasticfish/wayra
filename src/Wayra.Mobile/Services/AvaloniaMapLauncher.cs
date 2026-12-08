using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace Wayra.Mobile.Services;

public sealed class AvaloniaMapLauncher : IMapLauncher
{
    public async Task<bool> LaunchUriAsync(Uri uri)
    {
        var topLevel = ResolveTopLevel();
        if (topLevel?.Launcher is null)
        {
            return false;
        }

        return await topLevel.Launcher.LaunchUriAsync(uri);
    }

    private static TopLevel? ResolveTopLevel()
    {
        var lifetime = Application.Current?.ApplicationLifetime;
        return lifetime switch
        {
            IClassicDesktopStyleApplicationLifetime desktop => desktop.MainWindow,
            ISingleViewApplicationLifetime singleView => TopLevel.GetTopLevel(singleView.MainView),
            _ => null
        };
    }
}
