using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public enum AuxiliaryPageKind
{
    None,
    Notifications,
    Account
}

public sealed partial class NotificationsViewModel : ViewModelBase
{
    public ObservableCollection<NotificationItemDto> Items { get; }

    public NotificationsViewModel(IEnumerable<NotificationItemDto> items)
    {
        Items = new ObservableCollection<NotificationItemDto>(items);
    }

    public bool IsEmpty => Items.Count == 0;
}

public sealed partial class AccountViewModel : ViewModelBase
{
    private readonly AppShellViewModel _shell;

    [ObservableProperty]
    private string email;

    [ObservableProperty]
    private int tripCount;

    [ObservableProperty]
    private bool isDarkMode;

    [ObservableProperty]
    private bool isSigningOut;

    [ObservableProperty]
    private string? errorMessage;

    public AccountViewModel(AppShellViewModel shell, string email, int tripCount, bool isDarkMode)
    {
        _shell = shell;
        this.email = email;
        this.tripCount = tripCount;
        this.isDarkMode = isDarkMode;
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    partial void OnIsDarkModeChanged(bool value)
    {
        _shell.SetThemeMode(value);
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        if (IsSigningOut) return;
        IsSigningOut = true;
        ErrorMessage = null;
        try
        {
            await _shell.SignOutAsync();
        }
        catch (WayraApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsSigningOut = false;
        }
    }
}

public sealed partial class AppShellViewModel : ViewModelBase
{
    private readonly IAuthService _auth;
    private readonly IWayraApiClient _api;
    private readonly IThemeController _theme;
    private readonly IMapLauncher _mapLauncher;
    private readonly Stack<ViewModelBase> _pushStack = new();

    private readonly TripsViewModel _tripsTab;
    private readonly ItineraryOverviewViewModel _itineraryTab;
    private readonly BudgetOverviewViewModel _budgetTab;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTripsTabSelected))]
    [NotifyPropertyChangedFor(nameof(IsItineraryTabSelected))]
    [NotifyPropertyChangedFor(nameof(IsBudgetTabSelected))]
    private int selectedTabIndex;

    [ObservableProperty]
    private AuxiliaryPageKind auxiliaryPage = AuxiliaryPageKind.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModalSheet))]
    private ViewModelBase? activeModalSheet;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDialogModal))]
    private ViewModelBase? activeDialogModal;

    [ObservableProperty]
    private ViewModelBase currentContent;

    [ObservableProperty]
    private string headerTitle = "Trips";

    [ObservableProperty]
    private bool canGoBack;

    [ObservableProperty]
    private bool showBottomBar = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InitialsBadge))]
    private string userEmail;

    [ObservableProperty]
    private int tripCount;

    public Guid OwnerUserId { get; }
    public ObservableCollection<NotificationItemDto> Notifications { get; } = [];

    public bool IsTripsTabSelected => SelectedTabIndex == 0 && AuxiliaryPage == AuxiliaryPageKind.None;
    public bool IsItineraryTabSelected => SelectedTabIndex == 1 && AuxiliaryPage == AuxiliaryPageKind.None;
    public bool IsBudgetTabSelected => SelectedTabIndex == 2 && AuxiliaryPage == AuxiliaryPageKind.None;
    public bool HasModalSheet => ActiveModalSheet is not null;
    public bool HasDialogModal => ActiveDialogModal is not null;
    public string InitialsBadge => string.IsNullOrWhiteSpace(UserEmail) ? "W" : UserEmail[..1].ToUpperInvariant();

    public AppShellViewModel(
        Guid ownerUserId,
        IAuthService authService,
        IWayraApiClient apiClient,
        IThemeController themeController,
        IMapLauncher? mapLauncher = null)
    {
        OwnerUserId = ownerUserId;
        _auth = authService;
        _api = apiClient;
        _theme = themeController;
        _mapLauncher = mapLauncher ?? new AvaloniaMapLauncher();
        userEmail = authService.CurrentUserEmail ?? string.Empty;

        _tripsTab = new TripsViewModel(this, _api);
        _itineraryTab = new ItineraryOverviewViewModel(this, _api);
        _budgetTab = new BudgetOverviewViewModel(_api, this);
        currentContent = _tripsTab;
        SyncNavigationState();
    }

    public async Task InitializeAsync()
    {
        await RefreshShellSummaryAsync();
        await _tripsTab.LoadAsync();
    }

    public async Task RefreshShellSummaryAsync()
    {
        if (_auth.CurrentUserId != OwnerUserId) return;
        try
        {
            var shell = await _api.GetShellScreenAsync();
            if (_auth.CurrentUserId != OwnerUserId) return;

            UserEmail = shell.User.Email;
            TripCount = shell.TripCount;
            if (CurrentContent is AccountViewModel accountVm)
            {
                accountVm.Email = UserEmail;
                accountVm.TripCount = TripCount;
            }
            Notifications.Clear();
            foreach (var item in shell.Notifications)
            {
                Notifications.Add(item);
            }
        }
        catch (WayraApiException)
        {
            // Shell summary is non-blocking; active screens surface their own recoverable errors.
        }
    }

    [RelayCommand]
    private void SelectTab(string indexText)
    {
        if (!int.TryParse(indexText, out var index) || index is < 0 or > 2) return;
        ActiveModalSheet = null;
        ActiveDialogModal = null;
        _pushStack.Clear();
        AuxiliaryPage = AuxiliaryPageKind.None;
        SelectedTabIndex = index;
        SyncNavigationState();

        switch (index)
        {
            case 0:
                _ = _tripsTab.LoadAsync();
                break;
            case 1:
                _ = _itineraryTab.LoadAsync();
                break;
            case 2:
                _ = _budgetTab.LoadAsync();
                break;
        }
    }

    [RelayCommand]
    private void OpenNotifications()
    {
        ActiveModalSheet = null;
        ActiveDialogModal = null;
        _pushStack.Clear();
        AuxiliaryPage = AuxiliaryPageKind.Notifications;
        SyncNavigationState();
    }

    [RelayCommand]
    private void OpenAccount()
    {
        ActiveModalSheet = null;
        ActiveDialogModal = null;
        _pushStack.Clear();
        AuxiliaryPage = AuxiliaryPageKind.Account;
        SyncNavigationState();
        _ = RefreshShellSummaryAsync();
    }

    [RelayCommand]
    private void GoBack()
    {
        if (ActiveDialogModal is not null)
        {
            ActiveDialogModal = null;
            return;
        }

        if (ActiveModalSheet is not null)
        {
            ActiveModalSheet = null;
            return;
        }

        if (_pushStack.Count > 0)
        {
            _pushStack.Pop();
            SyncNavigationState();
            return;
        }

        if (AuxiliaryPage != AuxiliaryPageKind.None)
        {
            AuxiliaryPage = AuxiliaryPageKind.None;
            SyncNavigationState();
        }
    }

    public void OpenCalendarSheet(CalendarSheetViewModel sheet) => ActiveModalSheet = sheet;

    public void CloseModalSheet() => ActiveModalSheet = null;

    [RelayCommand]
    private void DismissModalSheet() => ActiveModalSheet = null;

    public void OpenDialogModal(ViewModelBase modal) => ActiveDialogModal = modal;

    public void CloseDialogModal() => ActiveDialogModal = null;

    [RelayCommand]
    private void DismissDialogModal() => ActiveDialogModal = null;

    [RelayCommand]
    private void PrimaryQuickAction()
    {
        if (_pushStack.Count > 0 && _pushStack.Peek() is TripWorkspaceViewModel ws)
        {
            ws.AddEventCommand.Execute(null);
            return;
        }

        PushAddTrip();
    }

    public void PushAddTrip()
    {
        var vm = new AddTripViewModel(
            _api,
            createdTripId =>
            {
                if (_pushStack.Count > 0) _pushStack.Pop();
                OpenTripWorkspace(createdTripId);
                _ = _tripsTab.LoadAsync();
                _ = RefreshShellSummaryAsync();
            },
            OpenCalendarSheet,
            CloseModalSheet);
        _pushStack.Push(vm);
        SyncNavigationState();
    }

    public void OpenTripWorkspace(Guid tripId)
    {
        _budgetTab.SetPreferredTrip(tripId);
        var vm = new TripWorkspaceViewModel(
            this,
            _api,
            tripId,
            onTripDeleted: () =>
            {
                if (_pushStack.Count > 0) _pushStack.Pop();
                SyncNavigationState();
                _ = _tripsTab.LoadAsync();
                _ = RefreshShellSummaryAsync();
            },
            onTripMutated: () =>
            {
                _ = _tripsTab.LoadAsync();
                _ = RefreshShellSummaryAsync();
            });

        _pushStack.Push(vm);
        SyncNavigationState();
        _ = vm.LoadAsync();
    }

    public void PushEventDetails(
        TripDetailDto trip,
        TripEventDto eventModel,
        Action onMutated,
        Action onDeleted)
    {
        var vm = new EventDetailViewModel(
            this,
            _api,
            trip,
            eventModel,
            onMutated,
            () =>
            {
                if (_pushStack.Count > 0) _pushStack.Pop();
                SyncNavigationState();
                onDeleted();
                _ = _tripsTab.LoadAsync();
                _ = RefreshShellSummaryAsync();
            },
            _mapLauncher);

        _pushStack.Push(vm);
        SyncNavigationState();
    }

    public void PushEventEditor(
        TripDetailDto trip,
        DateOnly initialDay,
        int initialStartMinute,
        TripEventDto? existingEvent,
        Action<TripEventDto> onSaved)
    {
        var vm = new EventEditorViewModel(
            _api,
            trip,
            initialDay,
            initialStartMinute,
            existingEvent,
            saved =>
            {
                if (_pushStack.Count > 0) _pushStack.Pop();
                SyncNavigationState();
                onSaved(saved);
                _ = _tripsTab.LoadAsync();
                _ = RefreshShellSummaryAsync();
            },
            OpenCalendarSheet,
            CloseModalSheet,
            OpenDialogModal,
            CloseDialogModal);

        _pushStack.Push(vm);
        SyncNavigationState();
    }

    public void SetThemeMode(bool isDark)
    {
        _theme.SetDarkMode(isDark);
    }

    public Task SignOutAsync() => _auth.LogoutAsync();

    private void SyncNavigationState()
    {
        if (_pushStack.Count > 0)
        {
            var top = _pushStack.Peek();
            CurrentContent = top;
            CanGoBack = true;
            ShowBottomBar = false;
            HeaderTitle = top switch
            {
                AddTripViewModel => "New trip",
                TripWorkspaceViewModel ws => string.IsNullOrWhiteSpace(ws.TripTitle) ? "Trip workspace" : ws.TripTitle,
                EventDetailViewModel => "Event details",
                EventEditorViewModel ev => ev.ScreenTitle,
                _ => "Wayra"
            };
            return;
        }

        ShowBottomBar = AuxiliaryPage == AuxiliaryPageKind.None;
        CanGoBack = AuxiliaryPage != AuxiliaryPageKind.None;

        switch (AuxiliaryPage)
        {
            case AuxiliaryPageKind.Notifications:
                HeaderTitle = "Notifications";
                CurrentContent = new NotificationsViewModel(Notifications);
                break;

            case AuxiliaryPageKind.Account:
                HeaderTitle = "Settings";
                CurrentContent = new AccountViewModel(this, UserEmail, TripCount, _theme.IsDarkMode);
                break;

            default:
                HeaderTitle = SelectedTabIndex switch
                {
                    0 => "Trips",
                    1 => "Schedule",
                    2 => "Budget",
                    _ => "Trips"
                };
                CurrentContent = SelectedTabIndex switch
                {
                    0 => _tripsTab,
                    1 => _itineraryTab,
                    2 => _budgetTab,
                    _ => _tripsTab
                };
                break;
        }
    }

    internal void UpdateWorkspaceTitle(string title)
    {
        if (_pushStack.Count > 0 && _pushStack.Peek() is TripWorkspaceViewModel)
        {
            HeaderTitle = string.IsNullOrWhiteSpace(title) ? "Trip workspace" : title;
        }
    }
}
