using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Wayra.Mobile.ViewModels;

public enum CalendarSelectionMode
{
    Range,
    SingleDate
}

public sealed partial class CalendarDayCellViewModel : ObservableObject
{
    public DateOnly Date { get; }
    public string DayText { get; }
    public bool IsCurrentMonth { get; }
    public bool IsSelectable { get; }
    public bool IsDimmed => !IsCurrentMonth || !IsSelectable;
    public bool IsToday { get; }
    public IRelayCommand<CalendarDayCellViewModel> SelectDayCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTodayRing))]
    [NotifyPropertyChangedFor(nameof(ShowDimmedText))]
    private bool isSelectedEndpoint;

    [ObservableProperty]
    private bool showFullRangeBand;

    [ObservableProperty]
    private bool showRightHalfBand;

    [ObservableProperty]
    private bool showLeftHalfBand;

    public bool ShowTodayRing => IsToday && !IsSelectedEndpoint;
    public bool ShowDimmedText => IsDimmed && !IsSelectedEndpoint;

    public CalendarDayCellViewModel(
        DateOnly date,
        bool isCurrentMonth,
        bool isSelectable,
        bool isToday,
        IRelayCommand<CalendarDayCellViewModel> selectDayCommand)
    {
        Date = date;
        IsCurrentMonth = isCurrentMonth;
        DayText = date.Day.ToString(CultureInfo.InvariantCulture);
        IsSelectable = isSelectable;
        IsToday = isToday;
        SelectDayCommand = selectDayCommand;
    }
}

public sealed partial class CalendarSheetViewModel : ViewModelBase
{
    private readonly CalendarSelectionMode _mode;
    private readonly DateOnly? _minDate;
    private readonly DateOnly? _maxDate;
    private readonly Action<DateOnly, DateOnly> _onSaved;
    private readonly Action _onCancelled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeadlineText))]
    [NotifyPropertyChangedFor(nameof(SubheadBadgeText))]
    [NotifyPropertyChangedFor(nameof(HasSubheadBadge))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private DateOnly? startDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeadlineText))]
    [NotifyPropertyChangedFor(nameof(SubheadBadgeText))]
    [NotifyPropertyChangedFor(nameof(HasSubheadBadge))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private DateOnly? endDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedMonthTitle))]
    private DateOnly displayedMonth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWeekendPreset))]
    [NotifyPropertyChangedFor(nameof(IsFiveNightsPreset))]
    [NotifyPropertyChangedFor(nameof(IsOneWeekPreset))]
    [NotifyPropertyChangedFor(nameof(IsTwoWeeksPreset))]
    [NotifyPropertyChangedFor(nameof(IsSameDayPreset))]
    [NotifyPropertyChangedFor(nameof(IsCustomPreset))]
    private string activePreset = "Custom";

    public ObservableCollection<CalendarDayCellViewModel> DisplayedCells { get; } = [];

    public CalendarSheetViewModel(
        CalendarSelectionMode mode,
        DateOnly? initialStart,
        DateOnly? initialEnd,
        DateOnly? minDate,
        DateOnly? maxDate,
        Action<DateOnly, DateOnly> onSaved,
        Action onCancelled)
    {
        _mode = mode;
        _minDate = minDate;
        _maxDate = maxDate;
        _onSaved = onSaved;
        _onCancelled = onCancelled;

        if (mode == CalendarSelectionMode.SingleDate)
        {
            startDate = initialStart;
            endDate = initialStart;
        }
        else
        {
            startDate = initialStart;
            endDate = initialEnd is not null && initialStart is not null && initialEnd >= initialStart
                ? initialEnd
                : initialStart;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var anchor = initialStart ?? minDate ?? today;
        displayedMonth = new DateOnly(anchor.Year, anchor.Month, 1);

        BuildDisplayedCells();
        RefreshSelectionStates();
    }

    public bool IsRangeMode => _mode == CalendarSelectionMode.Range;
    public string PeriodLabel => _mode == CalendarSelectionMode.Range ? "Date period" : "Event date";
    public string DisplayedMonthTitle => DisplayedMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
    public bool HasSubheadBadge => !string.IsNullOrWhiteSpace(SubheadBadgeText);

    public bool IsWeekendPreset => ActivePreset == "Weekend";
    public bool IsFiveNightsPreset => ActivePreset == "5N";
    public bool IsOneWeekPreset => ActivePreset == "1W";
    public bool IsTwoWeeksPreset => ActivePreset == "2W";
    public bool IsSameDayPreset => ActivePreset == "SameDay";
    public bool IsCustomPreset => ActivePreset == "Custom";

    public string HeadlineText
    {
        get
        {
            if (_mode == CalendarSelectionMode.SingleDate)
            {
                return StartDate is not null
                    ? StartDate.Value.ToString("ddd, MMM d, yyyy", CultureInfo.InvariantCulture)
                    : "Choose a date";
            }

            if (StartDate is null)
            {
                return "Select dates";
            }

            if (EndDate is null)
            {
                return $"{StartDate.Value.ToString("MMM d", CultureInfo.InvariantCulture)} – ?";
            }

            if (StartDate.Value == EndDate.Value)
            {
                return StartDate.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
            }

            if (StartDate.Value.Year == EndDate.Value.Year && StartDate.Value.Month == EndDate.Value.Month)
            {
                return $"{StartDate.Value.ToString("MMM d", CultureInfo.InvariantCulture)} – {EndDate.Value.Day}";
            }

            if (StartDate.Value.Year == EndDate.Value.Year)
            {
                return $"{StartDate.Value.ToString("MMM d", CultureInfo.InvariantCulture)} – {EndDate.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
            }

            return $"{StartDate.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} – {EndDate.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        }
    }

    public string SubheadBadgeText
    {
        get
        {
            if (_mode != CalendarSelectionMode.Range || StartDate is null || EndDate is null)
            {
                return string.Empty;
            }

            var nights = EndDate.Value.DayNumber - StartDate.Value.DayNumber;
            if (nights < 0) return string.Empty;
            return nights == 0 ? "Same-day trip" : $"{nights} {(nights == 1 ? "night" : "nights")}";
        }
    }

    public bool CanSave => _mode == CalendarSelectionMode.SingleDate
        ? StartDate is not null && IsWithinBounds(StartDate.Value)
        : StartDate is not null && EndDate is not null && EndDate >= StartDate && IsWithinBounds(StartDate.Value) && IsWithinBounds(EndDate.Value);

    [RelayCommand]
    private void SelectDay(CalendarDayCellViewModel? cell)
    {
        if (cell is null || !cell.IsSelectable)
        {
            return;
        }

        ActivePreset = "Custom";
        var picked = cell.Date;
        if (_mode == CalendarSelectionMode.SingleDate)
        {
            StartDate = picked;
            EndDate = picked;
        }
        else if (StartDate is null || EndDate is not null)
        {
            StartDate = picked;
            EndDate = null;
        }
        else if (picked < StartDate.Value)
        {
            StartDate = picked;
            EndDate = null;
        }
        else
        {
            EndDate = picked;
        }

        if (!cell.IsCurrentMonth)
        {
            DisplayedMonth = new DateOnly(picked.Year, picked.Month, 1);
            BuildDisplayedCells();
        }

        RefreshSelectionStates();
    }

    [RelayCommand]
    private void ApplyPreset(string? presetKey)
    {
        if (_mode != CalendarSelectionMode.Range || string.IsNullOrWhiteSpace(presetKey))
        {
            return;
        }

        ActivePreset = presetKey;
        if (presetKey == "Custom")
        {
            return;
        }

        var anchor = StartDate ?? DateOnly.FromDateTime(DateTime.Today);
        var nights = presetKey switch
        {
            "Weekend" => 2,
            "5N" => 5,
            "1W" => 7,
            "2W" => 14,
            "SameDay" => 0,
            _ => 3
        };

        StartDate = anchor;
        EndDate = anchor.AddDays(nights);
        DisplayedMonth = new DateOnly(anchor.Year, anchor.Month, 1);
        BuildDisplayedCells();
        RefreshSelectionStates();
    }

    [RelayCommand]
    private void PreviousMonth()
    {
        DisplayedMonth = DisplayedMonth.AddMonths(-1);
        BuildDisplayedCells();
        RefreshSelectionStates();
    }

    [RelayCommand]
    private void NextMonth()
    {
        DisplayedMonth = DisplayedMonth.AddMonths(1);
        BuildDisplayedCells();
        RefreshSelectionStates();
    }

    [RelayCommand]
    private void Save()
    {
        if (!CanSave || StartDate is null)
        {
            return;
        }

        var end = _mode == CalendarSelectionMode.SingleDate ? StartDate.Value : EndDate!.Value;
        _onSaved(StartDate.Value, end);
    }

    [RelayCommand]
    private void Cancel() => _onCancelled();

    private bool IsWithinBounds(DateOnly date)
    {
        if (_minDate is not null && date < _minDate.Value) return false;
        if (_maxDate is not null && date > _maxDate.Value) return false;
        return true;
    }

    private void BuildDisplayedCells()
    {
        DisplayedCells.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var leadingDays = (int)DisplayedMonth.DayOfWeek; // Sunday = 0 .. Saturday = 6
        var gridStart = DisplayedMonth.AddDays(-leadingDays);

        for (var i = 0; i < 42; i++)
        {
            var date = gridStart.AddDays(i);
            var isCurrentMonth = date.Year == DisplayedMonth.Year && date.Month == DisplayedMonth.Month;
            DisplayedCells.Add(new CalendarDayCellViewModel(
                date,
                isCurrentMonth,
                IsWithinBounds(date),
                date == today,
                SelectDayCommand));
        }
    }

    private void RefreshSelectionStates()
    {
        var hasSpan = _mode == CalendarSelectionMode.Range
                      && StartDate is not null
                      && EndDate is not null
                      && EndDate.Value > StartDate.Value;

        foreach (var cell in DisplayedCells)
        {
            var d = cell.Date;
            var isStart = StartDate is not null && d == StartDate.Value;
            var isEnd = EndDate is not null && d == EndDate.Value;

            cell.IsSelectedEndpoint = isStart || isEnd;
            cell.ShowFullRangeBand = hasSpan && d > StartDate!.Value && d < EndDate!.Value;
            cell.ShowRightHalfBand = hasSpan && isStart;
            cell.ShowLeftHalfBand = hasSpan && isEnd;
        }
    }
}
