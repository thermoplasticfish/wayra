using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Domain.Models;
using Wayra.Domain.Validation;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed partial class EventEditorViewModel : ViewModelBase
{
    private readonly IWayraApiClient _api;
    private readonly TripDetailDto _trip;
    private readonly Guid? _eventId;
    private readonly Action<TripEventDto> _onSaved;
    private readonly Action<CalendarSheetViewModel>? _openCalendar;
    private readonly Action? _closeCalendar;
    private readonly Action<TimePickerModalViewModel>? _openTimePicker;
    private readonly Action? _closeTimePicker;

    [ObservableProperty]
    private string title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EventDateButtonText))]
    private DateTimeOffset? eventDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartTimeLabel))]
    [NotifyPropertyChangedFor(nameof(DurationLabel))]
    private int startMinutes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndTimeLabel))]
    [NotifyPropertyChangedFor(nameof(DurationLabel))]
    private int endMinutes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActivitySelected))]
    [NotifyPropertyChangedFor(nameof(IsMealSelected))]
    private ExpenseCategory selectedCategory = ExpenseCategory.Activity;

    [ObservableProperty]
    private string costText = string.Empty;

    [ObservableProperty]
    private string location = string.Empty;

    [ObservableProperty]
    private string notes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveButtonText))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    public EventEditorViewModel(
        IWayraApiClient apiClient,
        TripDetailDto trip,
        DateOnly initialDay,
        int initialStartMinute,
        TripEventDto? existingEvent,
        Action<TripEventDto> onSaved,
        Action<CalendarSheetViewModel>? openCalendar = null,
        Action? closeCalendar = null,
        Action<TimePickerModalViewModel>? openTimePicker = null,
        Action? closeTimePicker = null)
    {
        _api = apiClient;
        _trip = trip;
        _onSaved = onSaved;
        _openCalendar = openCalendar;
        _closeCalendar = closeCalendar;
        _openTimePicker = openTimePicker;
        _closeTimePicker = closeTimePicker;

        if (existingEvent is not null)
        {
            _eventId = existingEvent.Id;
            title = existingEvent.Title;
            location = existingEvent.Location;
            notes = existingEvent.Notes;
            eventDate = new DateTimeOffset(existingEvent.EventDate.ToDateTime(TimeOnly.MinValue));
            startMinutes = Math.Clamp(existingEvent.StartMinute, 0, 1439);
            endMinutes = Math.Clamp(existingEvent.EndMinute, 1, 1440);
            selectedCategory = existingEvent.Category == ExpenseCategory.Meal
                ? ExpenseCategory.Meal
                : ExpenseCategory.Activity;
            costText = MoneyFormatHelper.FormatInputValue(existingEvent.Cost);
        }
        else
        {
            var clampedDay = initialDay < trip.StartDate ? trip.StartDate :
                initialDay > trip.EndDate ? trip.EndDate : initialDay;
            eventDate = new DateTimeOffset(clampedDay.ToDateTime(TimeOnly.MinValue));
            var startMin = Math.Clamp(initialStartMinute, 0, 1439);
            var endMin = Math.Min(1440, startMin + 60);
            startMinutes = startMin;
            endMinutes = endMin;
            selectedCategory = ExpenseCategory.Activity;
            costText = string.Empty;
        }
    }

    public bool IsEditing => _eventId is not null;
    public string ScreenTitle => IsEditing ? "Edit event" : "Add event";
    public string SaveButtonText => IsBusy ? "Saving..." : "Save event";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsActivitySelected => SelectedCategory == ExpenseCategory.Activity;
    public bool IsMealSelected => SelectedCategory == ExpenseCategory.Meal;
    public string TripDateRangeHint => $"Trip dates: {_trip.StartDate.ToString("MMM d", CultureInfo.InvariantCulture)} – {_trip.EndDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";

    public string EventDateButtonText => EventDate is null
        ? "Choose date"
        : DateOnly.FromDateTime(EventDate.Value.Date).ToString("ddd, MMM d, yyyy", CultureInfo.InvariantCulture);

    public string StartTimeLabel => TimeFormatHelper.FormatMinuteAmPm(StartMinutes);
    public string EndTimeLabel => TimeFormatHelper.FormatMinuteAmPm(EndMinutes);
    public string DurationLabel => TimeFormatHelper.FormatDuration(StartMinutes, EndMinutes);

    [RelayCommand]
    private void SelectCategory(string? categoryName)
    {
        if (IsBusy) return;
        SelectedCategory = string.Equals(categoryName, "Meal", StringComparison.OrdinalIgnoreCase)
            ? ExpenseCategory.Meal
            : ExpenseCategory.Activity;
    }

    [RelayCommand]
    private void OpenDatePicker()
    {
        if (IsBusy || _openCalendar is null) return;
        var currentDay = EventDate is not null ? DateOnly.FromDateTime(EventDate.Value.Date) : _trip.StartDate;

        var sheet = new CalendarSheetViewModel(
            CalendarSelectionMode.SingleDate,
            currentDay,
            currentDay,
            _trip.StartDate,
            _trip.EndDate,
            onSaved: (picked, _) =>
            {
                EventDate = new DateTimeOffset(picked.ToDateTime(TimeOnly.MinValue));
                _closeCalendar?.Invoke();
            },
            onCancelled: () => _closeCalendar?.Invoke());

        _openCalendar(sheet);
    }

    [RelayCommand]
    private void OpenStartTimePicker()
    {
        if (IsBusy || _openTimePicker is null) return;

        var modal = new TimePickerModalViewModel(
            "Set start time",
            StartMinutes,
            isEndTime: false,
            onSaved: pickedMinutes =>
            {
                var previousDuration = Math.Max(30, EndMinutes - StartMinutes);
                StartMinutes = Math.Clamp(pickedMinutes, 0, 1439);
                if (EndMinutes <= StartMinutes)
                {
                    EndMinutes = Math.Min(1440, StartMinutes + previousDuration);
                }

                ErrorMessage = null;
                _closeTimePicker?.Invoke();
            },
            onCancelled: () => _closeTimePicker?.Invoke());

        _openTimePicker(modal);
    }

    [RelayCommand]
    private void OpenEndTimePicker()
    {
        if (IsBusy || _openTimePicker is null) return;

        var modal = new TimePickerModalViewModel(
            "Set end time",
            EndMinutes,
            isEndTime: true,
            onSaved: pickedMinutes =>
            {
                EndMinutes = Math.Clamp(pickedMinutes, 1, 1440);
                ErrorMessage = null;
                _closeTimePicker?.Invoke();
            },
            onCancelled: () => _closeTimePicker?.Invoke());

        _openTimePicker(modal);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        if (EventDate is null)
        {
            ErrorMessage = "Choose an event date.";
            return;
        }

        if (EndMinutes <= StartMinutes)
        {
            ErrorMessage = "End time must be after start time.";
            return;
        }

        var costValidation = WayraValidation.ParseMoneyInput(CostText, "Cost");
        if (!costValidation.IsValid)
        {
            ErrorMessage = costValidation.ErrorMessage;
            return;
        }

        var date = DateOnly.FromDateTime(EventDate.Value.Date);
        var validation = WayraValidation.ValidateTripEvent(
            _trip.StartDate,
            _trip.EndDate,
            date,
            StartMinutes,
            EndMinutes,
            Title,
            Location,
            Notes,
            SelectedCategory,
            costValidation.Value);

        if (!validation.IsValid)
        {
            ErrorMessage = validation.ErrorMessage;
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var v = validation.Value!;
            var req = new UpsertTripEventRequest(
                v.EventDate,
                v.StartMinute,
                v.EndMinute,
                v.Title,
                v.Location,
                v.Notes,
                v.Category,
                v.Cost);
            var saved = _eventId is null
                ? await _api.CreateTripEventAsync(_trip.Id, req)
                : await _api.UpdateTripEventAsync(_trip.Id, _eventId.Value, req);

            _onSaved(saved);
        }
        catch (WayraApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
