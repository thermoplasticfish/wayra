using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Wayra.Mobile.Services;
using Wayra.Mobile.ViewModels;
using Wayra.Mobile.Views;

namespace Wayra.Mobile;

public partial class App : Application
{
    public IServiceProvider? Services { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var collection = new ServiceCollection();
        collection.AddWayraMobile();
        Services = collection.BuildServiceProvider();

        var mainViewModel = Services.GetRequiredService<MainViewModel>();
        var mainView = new MainView
        {
            DataContext = mainViewModel
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Window
            {
                Title = "Wayra",
                Width = 390,
                Height = 844,
                MinWidth = 340,
                MinHeight = 640,
                Content = mainView
            };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            singleView.MainView = mainView;
        }

        _ = mainViewModel.InitializeAsync();
        base.OnFrameworkInitializationCompleted();
    }
}
