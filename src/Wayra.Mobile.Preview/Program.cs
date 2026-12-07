using Avalonia;

namespace Wayra.Mobile.Preview;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<Wayra.Mobile.App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
