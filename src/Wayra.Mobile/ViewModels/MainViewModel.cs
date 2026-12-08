using CommunityToolkit.Mvvm.ComponentModel;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed partial class MainViewModel : ViewModelBase, IDisposable
{
    private readonly IAuthService _auth;
    private readonly IWayraApiClient _api;
    private readonly IThemeController _theme;
    private readonly IMapLauncher _mapLauncher;
    private Guid? _activeUserId;

    [ObservableProperty]
    private ViewModelBase? currentRootViewModel;

    [ObservableProperty]
    private bool isDarkMode;

    public MainViewModel(
        IAuthService authService,
        IWayraApiClient apiClient,
        IThemeController themeController,
        IMapLauncher? mapLauncher = null)
    {
        _auth = authService;
        _api = apiClient;
        _theme = themeController;
        _mapLauncher = mapLauncher ?? new AvaloniaMapLauncher();
        isDarkMode = _theme.IsDarkMode;
        _auth.SessionChanged += OnSessionChanged;
        UpdateRootForCurrentSession();
    }

    public async Task InitializeAsync()
    {
        await _auth.RestoreAsync();
        UpdateRootForCurrentSession();
    }

    partial void OnIsDarkModeChanged(bool value)
    {
        _theme.SetDarkMode(value);
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        UpdateRootForCurrentSession();
    }

    private void UpdateRootForCurrentSession()
    {
        var userId = _auth.CurrentUserId;
        if (userId is null)
        {
            _activeUserId = null;
            if (CurrentRootViewModel is not LoginViewModel)
            {
                CurrentRootViewModel = new LoginViewModel(_auth);
            }
            return;
        }

        if (_activeUserId == userId && CurrentRootViewModel is AppShellViewModel)
        {
            return;
        }

        _activeUserId = userId;
        var shell = new AppShellViewModel(userId.Value, _auth, _api, _theme, _mapLauncher);
        CurrentRootViewModel = shell;
        _ = shell.InitializeAsync();
    }

    public void Dispose()
    {
        _auth.SessionChanged -= OnSessionChanged;
    }
}
