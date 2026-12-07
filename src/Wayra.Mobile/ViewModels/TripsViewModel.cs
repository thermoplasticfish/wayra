using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed partial class TripCardItemViewModel : ViewModelBase
{
    private readonly int _variantIndex;

    public TripCardDto Model { get; }

    [ObservableProperty]
    private bool isConfirmingDelete;

    public TripCardItemViewModel(TripCardDto model, int variantIndex = 0)
    {
        Model = model;
        _variantIndex = variantIndex;
    }

    public Guid Id => Model.Id;
    public string Name => Model.Name;
    public string Destination => Model.Destination;
    public string DateRangeLabel => $"{Model.StartDate:MMM d} – {Model.EndDate:MMM d, yyyy}";
    public string SubtitleLabel => $"{Model.Destination} · {DateRangeLabel}";
    public string NightsLabel => Model.Nights switch
    {
        0 => "Day trip",
        1 => "1 night",
        _ => $"{Model.Nights} nights"
    };
    public string EventCountLabel => Model.EventCount == 1 ? "1 event" : $"{Model.EventCount} events";
    public string NotesPreview => Model.NotesPreview;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Model.NotesPreview);
    public string StatusBadge => Model.StatusBadge;
    public bool IsPlanning => Model.StatusBadge == "Planning";
    public bool IsActive => Model.StatusBadge == "Active";
    public bool IsCompleted => Model.StatusBadge == "Completed";

    public bool IsTealVariant => _variantIndex % 4 == 0;
    public bool IsCoralVariant => _variantIndex % 4 == 1;
    public bool IsBlueVariant => _variantIndex % 4 == 2;
    public bool IsAmberVariant => _variantIndex % 4 == 3;
}

public sealed partial class TripsViewModel : ViewModelBase
{
    private readonly AppShellViewModel _shell;
    private readonly IWayraApiClient _api;

    [ObservableProperty]
    private string greeting = "Plan your next journey";

    [ObservableProperty]
    private string heroTotalLabel = "0 Nights";

    [ObservableProperty]
    private string heroSubPill = "0 Trips";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private string? errorMessage;

    [ObservableProperty]
    private bool isBusyDeleting;

    public ObservableCollection<TripCardItemViewModel> Trips { get; } = [];

    public TripsViewModel(AppShellViewModel shell, IWayraApiClient apiClient)
    {
        _shell = shell;
        _api = apiClient;
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShowEmptyState => !IsLoading && !HasError && Trips.Count == 0;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var screen = await _api.GetTripsScreenAsync();
            Greeting = screen.Greeting;
            Trips.Clear();

            var index = 0;
            foreach (var card in screen.Trips)
            {
                Trips.Add(new TripCardItemViewModel(card, index++));
            }

            var totalNights = screen.Trips.Sum(t => t.Nights);
            HeroTotalLabel = screen.Trips.Count == 0
                ? "0 Trips"
                : totalNights == 1 ? "1 Night" : $"{totalNights} Nights";
            HeroSubPill = screen.Trips.Count == 1 ? "1 Trip" : $"{screen.Trips.Count} Trips";
            OnPropertyChanged(nameof(ShowEmptyState));
        }
        catch (WayraApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    [RelayCommand]
    private void AddTrip()
    {
        _shell.PushAddTrip();
    }

    [RelayCommand]
    private void OpenTrip(TripCardItemViewModel? item)
    {
        if (item is null) return;
        _shell.OpenTripWorkspace(item.Id);
    }

    [RelayCommand]
    private void RequestDelete(TripCardItemViewModel? item)
    {
        if (item is null) return;
        foreach (var t in Trips)
        {
            t.IsConfirmingDelete = ReferenceEquals(t, item);
        }
    }

    [RelayCommand]
    private void CancelDelete(TripCardItemViewModel? item)
    {
        if (item is null) return;
        item.IsConfirmingDelete = false;
    }

    [RelayCommand]
    private async Task ConfirmDeleteAsync(TripCardItemViewModel? item)
    {
        if (item is null || IsBusyDeleting) return;
        IsBusyDeleting = true;
        ErrorMessage = null;
        try
        {
            await _api.DeleteTripAsync(item.Id);
            Trips.Remove(item);

            var remaining = Trips.Select(t => t.Model).ToList();
            var totalNights = remaining.Sum(t => t.Nights);
            HeroTotalLabel = remaining.Count == 0
                ? "0 Trips"
                : totalNights == 1 ? "1 Night" : $"{totalNights} Nights";
            HeroSubPill = remaining.Count == 1 ? "1 Trip" : $"{remaining.Count} Trips";

            OnPropertyChanged(nameof(ShowEmptyState));
            _ = _shell.RefreshShellSummaryAsync();
        }
        catch (WayraApiException ex)
        {
            item.IsConfirmingDelete = false;
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusyDeleting = false;
        }
    }
}
