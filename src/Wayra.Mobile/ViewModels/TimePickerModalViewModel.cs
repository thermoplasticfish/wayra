using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Wayra.Mobile.ViewModels;

public sealed partial class TimePickerModalViewModel : ViewModelBase
{
    private readonly bool _isEndTime;
    private readonly Action<int> _onSaved;
    private readonly Action _onCancelled;

    private int _hour12;
    private int _minute;

    [ObservableProperty]
    private string title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviousHourLabel))]
    [NotifyPropertyChangedFor(nameof(NextHourLabel))]
    private string hourText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviousMinuteLabel))]
    [NotifyPropertyChangedFor(nameof(NextMinuteLabel))]
    private string minuteText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmPmLabel))]
    [NotifyPropertyChangedFor(nameof(ShowTopAm))]
    [NotifyPropertyChangedFor(nameof(ShowBottomPm))]
    private bool isPm;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    public TimePickerModalViewModel(
        string title,
        int initialMinutes,
        bool isEndTime,
        Action<int> onSaved,
        Action onCancelled)
    {
        this.title = title;
        _isEndTime = isEndTime;
        _onSaved = onSaved;
        _onCancelled = onCancelled;

        var (hour12, minute, initialIsPm) = TimeFormatHelper.ToTwelveHour(initialMinutes);
        _hour12 = hour12;
        _minute = minute;
        hourText = $"{hour12:00}";
        minuteText = $"{minute:00}";
        isPm = initialIsPm;
    }

    public string PreviousHourLabel => $"{(_hour12 == 1 ? 12 : _hour12 - 1):00}";
    public string NextHourLabel => $"{(_hour12 == 12 ? 1 : _hour12 + 1):00}";
    public string PreviousMinuteLabel => $"{(_minute == 0 ? 59 : _minute - 1):00}";
    public string NextMinuteLabel => $"{(_minute == 59 ? 0 : _minute + 1):00}";
    public string AmPmLabel => IsPm ? "PM" : "AM";
    public bool ShowTopAm => IsPm;
    public bool ShowBottomPm => !IsPm;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    partial void OnHourTextChanged(string value)
    {
        if (TryParseHour(value, out var parsed))
        {
            _hour12 = parsed;
            ErrorMessage = null;
            OnPropertyChanged(nameof(PreviousHourLabel));
            OnPropertyChanged(nameof(NextHourLabel));
        }
    }

    partial void OnMinuteTextChanged(string value)
    {
        if (TryParseMinute(value, out var parsed))
        {
            _minute = parsed;
            ErrorMessage = null;
            OnPropertyChanged(nameof(PreviousMinuteLabel));
            OnPropertyChanged(nameof(NextMinuteLabel));
        }
    }

    [RelayCommand]
    private void DecrementHour()
    {
        _hour12 = _hour12 == 1 ? 12 : _hour12 - 1;
        HourText = $"{_hour12:00}";
        ErrorMessage = null;
    }

    [RelayCommand]
    private void IncrementHour()
    {
        _hour12 = _hour12 == 12 ? 1 : _hour12 + 1;
        HourText = $"{_hour12:00}";
        ErrorMessage = null;
    }

    [RelayCommand]
    private void DecrementMinute()
    {
        _minute = _minute == 0 ? 59 : _minute - 1;
        MinuteText = $"{_minute:00}";
        ErrorMessage = null;
    }

    [RelayCommand]
    private void IncrementMinute()
    {
        _minute = _minute == 59 ? 0 : _minute + 1;
        MinuteText = $"{_minute:00}";
        ErrorMessage = null;
    }

    [RelayCommand]
    private void SelectAm() => IsPm = false;

    [RelayCommand]
    private void SelectPm() => IsPm = true;

    [RelayCommand]
    private void ToggleAmPm() => IsPm = !IsPm;

    public void NormalizeTexts()
    {
        if (TryParseHour(HourText, out var parsedHour))
        {
            _hour12 = parsedHour;
            HourText = $"{_hour12:00}";
        }

        if (TryParseMinute(MinuteText, out var parsedMinute))
        {
            _minute = parsedMinute;
            MinuteText = $"{_minute:00}";
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (!TryParseHour(HourText, out var parsedHour) || !TryParseMinute(MinuteText, out var parsedMinute))
        {
            ErrorMessage = "Enter a valid hour (1–12) and minute (00–59).";
            return;
        }

        _hour12 = parsedHour;
        _minute = parsedMinute;
        var minutes = TimeFormatHelper.FromTwelveHour(_hour12, _minute, IsPm, allowEndOfDayMidnight: _isEndTime);
        _onSaved(minutes);
    }

    [RelayCommand]
    private void Cancel() => _onCancelled();

    private static bool TryParseHour(string? text, out int hour)
    {
        hour = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out hour)
               && hour is >= 1 and <= 12;
    }

    private static bool TryParseMinute(string? text, out int minute)
    {
        minute = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out minute)
               && minute is >= 0 and <= 59;
    }
}
