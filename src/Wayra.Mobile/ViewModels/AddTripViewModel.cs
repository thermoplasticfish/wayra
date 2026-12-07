using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Domain.Validation;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed partial class AddTripViewModel : ViewModelBase
{
    private readonly IWayraApiClient _api;
    private readonly Action<Guid> _onCreated;
    private readonly Action<CalendarSheetViewModel>? _openCalendar;
    private readonly Action? _closeCalendar;

    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    private string destination = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NightsSummary))]
    [NotifyPropertyChangedFor(nameof(DateRangeButtonText))]
    private DateTimeOffset? startDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NightsSummary))]
    [NotifyPropertyChangedFor(nameof(DateRangeButtonText))]
    private DateTimeOffset? endDate;

    [ObservableProperty]
    private string notes = string.Empty;

    [ObservableProperty]
    private string budgetText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveButtonText))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    public AddTripViewModel(
        IWayraApiClient apiClient,
        Action<Guid> onCreated,
        Action<CalendarSheetViewModel>? openCalendar = null,
        Action? closeCalendar = null)
    {
        _api = apiClient;
        _onCreated = onCreated;
        _openCalendar = openCalendar;
        _closeCalendar = closeCalendar;

        var today = DateOnly.FromDateTime(DateTime.Today);
        startDate = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue));
        endDate = new DateTimeOffset(today.AddDays(3).ToDateTime(TimeOnly.MinValue));
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool CanSave => !IsBusy;
    public string SaveButtonText => IsBusy ? "Saving..." : "Save trip";

    public string DateRangeButtonText
    {
        get
        {
            if (StartDate is null || EndDate is null) return "Select travel dates";
            var start = DateOnly.FromDateTime(StartDate.Value.Date);
            var end = DateOnly.FromDateTime(EndDate.Value.Date);
            if (start == end) return start.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
            if (start.Year == end.Year)
            {
                return $"{start.ToString("MMM d", CultureInfo.InvariantCulture)} – {end.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
            }
            return $"{start.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} – {end.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        }
    }

    public string NightsSummary
    {
        get
        {
            if (StartDate is null || EndDate is null) return "Pick start and end dates";
            var start = DateOnly.FromDateTime(StartDate.Value.Date);
            var end = DateOnly.FromDateTime(EndDate.Value.Date);
            var nights = end.DayNumber - start.DayNumber;
            if (nights < 0) return "End date must be on or after start date";
            return nights == 0 ? "Same-day trip" : $"{nights} {(nights == 1 ? "night" : "nights")} · {nights + 1} days";
        }
    }

    [RelayCommand]
    private void OpenDatePicker()
    {
        if (IsBusy || _openCalendar is null) return;

        var initialStart = StartDate is not null ? DateOnly.FromDateTime(StartDate.Value.Date) : (DateOnly?)null;
        var initialEnd = EndDate is not null ? DateOnly.FromDateTime(EndDate.Value.Date) : (DateOnly?)null;

        var sheet = new CalendarSheetViewModel(
            CalendarSelectionMode.Range,
            initialStart,
            initialEnd,
            minDate: null,
            maxDate: null,
            onSaved: (start, end) =>
            {
                StartDate = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue));
                EndDate = new DateTimeOffset(end.ToDateTime(TimeOnly.MinValue));
                _closeCalendar?.Invoke();
            },
            onCancelled: () => _closeCalendar?.Invoke());

        _openCalendar(sheet);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        if (StartDate is null || EndDate is null)
        {
            ErrorMessage = "Pick your travel dates.";
            return;
        }

        var budgetValidation = WayraValidation.ParseMoneyInput(BudgetText, "Budget");
        if (!budgetValidation.IsValid)
        {
            ErrorMessage = budgetValidation.ErrorMessage;
            return;
        }

        var start = DateOnly.FromDateTime(StartDate.Value.Date);
        var end = DateOnly.FromDateTime(EndDate.Value.Date);
        var validation = WayraValidation.ValidateTrip(Name, Destination, start, end, Notes, budgetValidation.Value);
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
            var created = await _api.CreateTripAsync(new CreateTripRequest(v.Name, v.Destination, v.StartDate, v.EndDate, v.Notes, v.Budget));
            _onCreated(created.Id);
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
