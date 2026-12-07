using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Domain.Models;
using Wayra.Domain.Validation;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed record TripDayOptionViewModel(
    int DayNumber,
    DateOnly Date,
    string DayHeading,
    string DateSubheading,
    int EventCount);

public sealed class DayEventFeedItemViewModel
{
    public TripEventDto Model { get; }
    public IRelayCommand<TripEventDto> OpenCommand { get; }
    public string Title => Model.Title;
    public string TimeRangeLabel { get; }
    public string DurationLabel { get; }
    public string Location => Model.Location;
    public bool HasLocation => !string.IsNullOrWhiteSpace(Model.Location);
    public bool IsMealCategory => Model.Category == ExpenseCategory.Meal;
    public bool IsActivityCategory => !IsMealCategory;
    public string CategoryBadgeLabel { get; }

    public DayEventFeedItemViewModel(TripEventDto model, IRelayCommand<TripEventDto> openCommand)
    {
        Model = model;
        OpenCommand = openCommand;
        TimeRangeLabel = TimeFormatHelper.FormatRangeAmPm(model.StartMinute, model.EndMinute);
        DurationLabel = TimeFormatHelper.FormatDuration(model.StartMinute, model.EndMinute);
        var categoryName = MoneyFormatHelper.GetCategorySingularName(model.Category);
        CategoryBadgeLabel = model.Cost > 0m
            ? $"{categoryName} · {MoneyFormatHelper.FormatCurrency(model.Cost)}"
            : categoryName;
    }
}

public sealed partial class TripWorkspaceViewModel : ViewModelBase
{
    private readonly AppShellViewModel _shell;
    private readonly IWayraApiClient _api;
    private readonly Guid _tripId;
    private readonly Action _onTripDeleted;
    private readonly Action _onTripMutated;

    private TripDetailDto? _trip;
    private List<TripEventDto> _allEvents = [];
    private DateOnly? _preservedSelectedDate;
    private bool _isSyncingDayText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsItineraryTab))]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab))]
    [NotifyPropertyChangedFor(nameof(ShowItineraryContent))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsContent))]
    private int selectedWorkspaceTab;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowItineraryContent))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsContent))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyDayState))]
    private bool isLoading = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(ShowItineraryContent))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsContent))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyDayState))]
    private string? errorMessage;

    [ObservableProperty]
    private string tripTitle = string.Empty;

    [ObservableProperty]
    private string dateSummary = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyDayState))]
    [NotifyPropertyChangedFor(nameof(CanGoPreviousDay))]
    [NotifyPropertyChangedFor(nameof(CanGoNextDay))]
    private TripDayOptionViewModel? selectedDay;

    [ObservableProperty]
    private string dayNumberText = "1";

    [ObservableProperty]
    private string selectedDayHeading = string.Empty;

    [ObservableProperty]
    private string selectedDayDateSubheading = string.Empty;

    [ObservableProperty]
    private string selectedDayEventCountLabel = "0 events";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutOfRangeEvents))]
    private string outOfRangeSummary = string.Empty;

    // Details tab fields
    [ObservableProperty]
    private string editName = string.Empty;

    [ObservableProperty]
    private string editDestination = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditDateRangeText))]
    private DateTimeOffset? editStartDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditDateRangeText))]
    private DateTimeOffset? editEndDate;

    [ObservableProperty]
    private string editNotes = string.Empty;

    [ObservableProperty]
    private string editBudgetText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveDetailsButtonText))]
    private bool isSavingDetails;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailsError))]
    private string? detailsError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailsSuccess))]
    private string? detailsSuccessMessage;

    [ObservableProperty]
    private bool isConfirmingDeleteTrip;

    public ObservableCollection<TripDayOptionViewModel> DayOptions { get; } = [];
    public ObservableCollection<DayEventFeedItemViewModel> SelectedDayEvents { get; } = [];
    public ObservableCollection<TripEventDto> OutOfRangeEvents { get; } = [];

    public TripWorkspaceViewModel(
        AppShellViewModel shell,
        IWayraApiClient apiClient,
        Guid tripId,
        Action onTripDeleted,
        Action onTripMutated)
    {
        _shell = shell;
        _api = apiClient;
        _tripId = tripId;
        _onTripDeleted = onTripDeleted;
        _onTripMutated = onTripMutated;
    }

    public bool IsItineraryTab => SelectedWorkspaceTab == 0;
    public bool IsDetailsTab => SelectedWorkspaceTab == 1;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShowItineraryContent => !IsLoading && !HasError && SelectedWorkspaceTab == 0;
    public bool ShowDetailsContent => !IsLoading && !HasError && SelectedWorkspaceTab == 1;
    public bool HasSelectedDayEvents => SelectedDayEvents.Count > 0;
    public bool ShowEmptyDayState => !IsLoading && !HasError && SelectedDay is not null && SelectedDayEvents.Count == 0;
    public bool HasOutOfRangeEvents => OutOfRangeEvents.Count > 0;
    public bool HasDetailsError => !string.IsNullOrWhiteSpace(DetailsError);
    public bool HasDetailsSuccess => !string.IsNullOrWhiteSpace(DetailsSuccessMessage);
    public bool CanGoPreviousDay => SelectedDay is not null && SelectedDay.DayNumber > 1;
    public bool CanGoNextDay => SelectedDay is not null && SelectedDay.DayNumber < DayOptions.Count;
    public string SaveDetailsButtonText => IsSavingDetails ? "Saving..." : "Save changes";

    public string EditDateRangeText
    {
        get
        {
            if (EditStartDate is null || EditEndDate is null) return "Select travel dates";
            var start = DateOnly.FromDateTime(EditStartDate.Value.Date);
            var end = DateOnly.FromDateTime(EditEndDate.Value.Date);
            if (start == end) return start.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
            if (start.Year == end.Year)
            {
                return $"{start.ToString("MMM d", CultureInfo.InvariantCulture)} – {end.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
            }
            return $"{start.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} – {end.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        }
    }

    partial void OnSelectedDayChanged(TripDayOptionViewModel? value)
    {
        if (value is not null)
        {
            _preservedSelectedDate = value.Date;
        }

        _isSyncingDayText = true;
        DayNumberText = (value?.DayNumber ?? 1).ToString(CultureInfo.InvariantCulture);
        _isSyncingDayText = false;

        PreviousDayCommand.NotifyCanExecuteChanged();
        NextDayCommand.NotifyCanExecuteChanged();
        RebuildSelectedDayFeed();
    }

    partial void OnDayNumberTextChanged(string value)
    {
        if (_isSyncingDayText || DayOptions.Count == 0)
        {
            return;
        }

        var trimmed = (value ?? string.Empty).Trim();
        if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var dayNum) &&
            dayNum >= 1 &&
            dayNum <= DayOptions.Count)
        {
            var target = DayOptions[dayNum - 1];
            if (!ReferenceEquals(SelectedDay, target))
            {
                SelectedDay = target;
            }
        }
    }

    public void CommitDayNumberInput()
    {
        if (DayOptions.Count == 0)
        {
            _isSyncingDayText = true;
            DayNumberText = "1";
            _isSyncingDayText = false;
            return;
        }

        var trimmed = (DayNumberText ?? string.Empty).Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            var clamped = Math.Clamp(parsed, 1, DayOptions.Count);
            SelectedDay = DayOptions[clamped - 1];
        }

        _isSyncingDayText = true;
        DayNumberText = (SelectedDay?.DayNumber ?? 1).ToString(CultureInfo.InvariantCulture);
        _isSyncingDayText = false;
    }

    [RelayCommand(CanExecute = nameof(CanGoPreviousDay))]
    private void PreviousDay()
    {
        if (SelectedDay is null || SelectedDay.DayNumber <= 1) return;
        SelectedDay = DayOptions[SelectedDay.DayNumber - 2];
    }

    [RelayCommand(CanExecute = nameof(CanGoNextDay))]
    private void NextDay()
    {
        if (SelectedDay is null || SelectedDay.DayNumber >= DayOptions.Count) return;
        SelectedDay = DayOptions[SelectedDay.DayNumber];
    }

    [RelayCommand]
    private void OpenEditDatePicker()
    {
        if (IsSavingDetails) return;
        var initialStart = EditStartDate is not null ? DateOnly.FromDateTime(EditStartDate.Value.Date) : (DateOnly?)null;
        var initialEnd = EditEndDate is not null ? DateOnly.FromDateTime(EditEndDate.Value.Date) : (DateOnly?)null;

        var sheet = new CalendarSheetViewModel(
            CalendarSelectionMode.Range,
            initialStart,
            initialEnd,
            minDate: null,
            maxDate: null,
            onSaved: (start, end) =>
            {
                EditStartDate = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue));
                EditEndDate = new DateTimeOffset(end.ToDateTime(TimeOnly.MinValue));
                _shell.CloseModalSheet();
            },
            onCancelled: _shell.CloseModalSheet);

        _shell.OpenCalendarSheet(sheet);
    }

    [RelayCommand]
    private void SelectTab(string indexText)
    {
        if (int.TryParse(indexText, out var idx) && idx is 0 or 1)
        {
            SelectedWorkspaceTab = idx;
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var workspace = await _api.GetTripWorkspaceScreenAsync(_tripId);
            ApplyWorkspace(workspace);
        }
        catch (WayraApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(ShowEmptyDayState));
        }
    }

    [RelayCommand]
    private void AddEvent()
    {
        if (_trip is null) return;
        var targetDay = SelectedDay?.Date ?? _trip.StartDate;
        _shell.PushEventEditor(_trip, targetDay, 540, null, created =>
        {
            _preservedSelectedDate = created.EventDate;
            _ = LoadAsync();
        });
    }

    [RelayCommand]
    private void OpenEvent(TripEventDto? ev)
    {
        if (ev is null || _trip is null) return;
        _shell.PushEventDetails(
            _trip,
            ev,
            onMutated: () =>
            {
                _ = LoadAsync();
            },
            onDeleted: () =>
            {
                _ = LoadAsync();
            });
    }

    [RelayCommand]
    private void ResolveOutOfRange()
    {
        if (_trip is null || OutOfRangeEvents.Count == 0) return;
        var first = OutOfRangeEvents[0];
        _shell.PushEventEditor(_trip, _trip.StartDate, first.StartMinute, first, saved =>
        {
            _preservedSelectedDate = saved.EventDate;
            _ = LoadAsync();
        });
    }

    [RelayCommand]
    private async Task SaveDetailsAsync()
    {
        if (IsSavingDetails || _trip is null) return;
        if (EditStartDate is null || EditEndDate is null)
        {
            DetailsError = "Choose start and end dates.";
            return;
        }

        var budgetValidation = WayraValidation.ParseMoneyInput(EditBudgetText, "Budget");
        if (!budgetValidation.IsValid)
        {
            DetailsError = budgetValidation.ErrorMessage;
            DetailsSuccessMessage = null;
            return;
        }

        var start = DateOnly.FromDateTime(EditStartDate.Value.Date);
        var end = DateOnly.FromDateTime(EditEndDate.Value.Date);
        var validation = WayraValidation.ValidateTrip(EditName, EditDestination, start, end, EditNotes, budgetValidation.Value);
        if (!validation.IsValid)
        {
            DetailsError = validation.ErrorMessage;
            DetailsSuccessMessage = null;
            return;
        }

        if (_allEvents.Any(e => e.EventDate < start || e.EventDate > end))
        {
            DetailsError = "Move or delete events outside the trip dates before saving.";
            DetailsSuccessMessage = null;
            return;
        }

        IsSavingDetails = true;
        DetailsError = null;
        DetailsSuccessMessage = null;
        try
        {
            var v = validation.Value!;
            var updated = await _api.UpdateTripAsync(
                _trip.Id,
                new UpdateTripRequest(v.Name, v.Destination, v.StartDate, v.EndDate, v.Notes, v.Budget));

            _trip = updated;
            TripTitle = updated.Name;
            DateSummary = $"{updated.Destination} · {updated.StartDate:MMM d} – {updated.EndDate:MMM d, yyyy} · {updated.Nights} {(updated.Nights == 1 ? "night" : "nights")}";
            _shell.UpdateWorkspaceTitle(updated.Name);
            if (_preservedSelectedDate is not null &&
                (_preservedSelectedDate.Value < updated.StartDate || _preservedSelectedDate.Value > updated.EndDate))
            {
                _preservedSelectedDate = null;
            }
            RebuildDayOptions();
            DetailsSuccessMessage = "Trip saved.";
            _onTripMutated();
        }
        catch (WayraApiException ex)
        {
            DetailsError = ex.Message;
        }
        finally
        {
            IsSavingDetails = false;
        }
    }

    [RelayCommand]
    private void RequestDeleteTrip() => IsConfirmingDeleteTrip = true;

    [RelayCommand]
    private void CancelDeleteTrip() => IsConfirmingDeleteTrip = false;

    [RelayCommand]
    private async Task ConfirmDeleteTripAsync()
    {
        if (IsSavingDetails || _trip is null) return;
        IsSavingDetails = true;
        DetailsError = null;
        try
        {
            await _api.DeleteTripAsync(_trip.Id);
            _onTripDeleted();
        }
        catch (WayraApiException ex)
        {
            IsConfirmingDeleteTrip = false;
            DetailsError = ex.Message;
        }
        finally
        {
            IsSavingDetails = false;
        }
    }

    private void ApplyWorkspace(TripWorkspaceScreenDto workspace)
    {
        _trip = workspace.Trip;
        _allEvents = workspace.Events.ToList();

        TripTitle = _trip.Name;
        DateSummary = $"{_trip.Destination} · {_trip.StartDate:MMM d} – {_trip.EndDate:MMM d, yyyy} · {_trip.Nights} {(_trip.Nights == 1 ? "night" : "nights")}";
        _shell.UpdateWorkspaceTitle(_trip.Name);

        OutOfRangeEvents.Clear();
        foreach (var ev in workspace.OutOfRangeEvents)
        {
            OutOfRangeEvents.Add(ev);
        }
        OutOfRangeSummary = OutOfRangeEvents.Count > 0
            ? $"{OutOfRangeEvents.Count} event(s) outside trip dates. Tap to resolve."
            : string.Empty;

        EditName = _trip.Name;
        EditDestination = _trip.Destination;
        EditStartDate = new DateTimeOffset(_trip.StartDate.ToDateTime(TimeOnly.MinValue));
        EditEndDate = new DateTimeOffset(_trip.EndDate.ToDateTime(TimeOnly.MinValue));
        EditNotes = _trip.Notes;
        EditBudgetText = MoneyFormatHelper.FormatInputValue(_trip.Budget);

        RebuildDayOptions();
    }

    private void RebuildDayOptions()
    {
        DayOptions.Clear();
        if (_trip is null)
        {
            SelectedDay = null;
            return;
        }

        var totalDays = _trip.Nights + 1;
        for (var i = 0; i < totalDays; i++)
        {
            var date = _trip.StartDate.AddDays(i);
            var dayNumber = i + 1;
            var eventCount = _allEvents.Count(e => e.EventDate == date);
            var dayHeading = $"Day {dayNumber}, {date.ToString("dddd", CultureInfo.InvariantCulture)}";
            var dateSubheading = date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

            DayOptions.Add(new TripDayOptionViewModel(
                dayNumber,
                date,
                dayHeading,
                dateSubheading,
                eventCount));
        }

        var match = _preservedSelectedDate is not null
            ? DayOptions.FirstOrDefault(d => d.Date == _preservedSelectedDate.Value)
            : null;

        SelectedDay = match ?? DayOptions.FirstOrDefault();
        OnPropertyChanged(nameof(CanGoPreviousDay));
        OnPropertyChanged(nameof(CanGoNextDay));
        PreviousDayCommand.NotifyCanExecuteChanged();
        NextDayCommand.NotifyCanExecuteChanged();
        RebuildSelectedDayFeed();
    }

    private void RebuildSelectedDayFeed()
    {
        SelectedDayEvents.Clear();

        if (SelectedDay is null)
        {
            SelectedDayHeading = string.Empty;
            SelectedDayDateSubheading = string.Empty;
            SelectedDayEventCountLabel = "0 events";
            OnPropertyChanged(nameof(HasSelectedDayEvents));
            OnPropertyChanged(nameof(ShowEmptyDayState));
            return;
        }

        SelectedDayHeading = SelectedDay.DayHeading;
        SelectedDayDateSubheading = SelectedDay.DateSubheading;

        var dayEvents = _allEvents
            .Where(e => e.EventDate == SelectedDay.Date)
            .OrderBy(e => e.StartMinute)
            .ThenBy(e => e.EndMinute)
            .ToList();

        foreach (var ev in dayEvents)
        {
            SelectedDayEvents.Add(new DayEventFeedItemViewModel(ev, OpenEventCommand));
        }

        SelectedDayEventCountLabel = dayEvents.Count == 1 ? "1 event" : $"{dayEvents.Count} events";
        OnPropertyChanged(nameof(HasSelectedDayEvents));
        OnPropertyChanged(nameof(ShowEmptyDayState));
    }
}
