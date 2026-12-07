using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Domain.Models;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed partial class EventDetailViewModel : ViewModelBase
{
    private readonly AppShellViewModel _shell;
    private readonly IWayraApiClient _api;
    private readonly TripDetailDto _trip;
    private readonly Action _onMutated;
    private readonly Action _onDeleted;

    private TripEventDto _event;

    [ObservableProperty]
    private string title = string.Empty;

    [ObservableProperty]
    private string dateLabel = string.Empty;

    [ObservableProperty]
    private string timeRangeLabel = string.Empty;

    [ObservableProperty]
    private string durationLabel = string.Empty;

    [ObservableProperty]
    private string categoryLabel = "Activity";

    [ObservableProperty]
    private string costLabel = "$0.00";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActivityCategory))]
    private bool isMealCategory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocation))]
    private string location = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    private string notes = string.Empty;

    [ObservableProperty]
    private bool isDeleting;

    [ObservableProperty]
    private bool isConfirmingDelete;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    public EventDetailViewModel(
        AppShellViewModel shell,
        IWayraApiClient apiClient,
        TripDetailDto trip,
        TripEventDto eventModel,
        Action onMutated,
        Action onDeleted)
    {
        _shell = shell;
        _api = apiClient;
        _trip = trip;
        _event = eventModel;
        _onMutated = onMutated;
        _onDeleted = onDeleted;

        ApplyEvent(eventModel);
    }

    public TripEventDto Model => _event;
    public bool IsActivityCategory => !IsMealCategory;
    public bool HasLocation => !string.IsNullOrWhiteSpace(Location);
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    [RelayCommand]
    private void EditEvent()
    {
        if (IsDeleting) return;
        _shell.PushEventEditor(_trip, _event.EventDate, _event.StartMinute, _event, updated =>
        {
            ApplyEvent(updated);
            _onMutated();
        });
    }

    [RelayCommand]
    private void RequestDelete() => IsConfirmingDelete = true;

    [RelayCommand]
    private void CancelDelete() => IsConfirmingDelete = false;

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        if (IsDeleting) return;
        IsDeleting = true;
        ErrorMessage = null;
        try
        {
            await _api.DeleteTripEventAsync(_trip.Id, _event.Id);
            _onDeleted();
        }
        catch (WayraApiException ex)
        {
            IsConfirmingDelete = false;
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsDeleting = false;
        }
    }

    private void ApplyEvent(TripEventDto ev)
    {
        _event = ev;
        Title = ev.Title;
        DateLabel = ev.EventDate.ToString("dddd, MMM d, yyyy", CultureInfo.InvariantCulture);
        TimeRangeLabel = TimeFormatHelper.FormatRangeAmPm(ev.StartMinute, ev.EndMinute);
        DurationLabel = TimeFormatHelper.FormatDuration(ev.StartMinute, ev.EndMinute);
        IsMealCategory = ev.Category == ExpenseCategory.Meal;
        CategoryLabel = MoneyFormatHelper.GetCategorySingularName(ev.Category);
        CostLabel = MoneyFormatHelper.FormatCurrency(ev.Cost);
        Location = ev.Location;
        Notes = ev.Notes;
    }
}
