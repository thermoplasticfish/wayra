namespace Wayra.Mobile.ViewModels;

public static class TimeFormatHelper
{
    public static (int Hour12, int Minute, bool IsPm) ToTwelveHour(int totalMinutes)
    {
        var clamped = totalMinutes == 1440 ? 0 : Math.Clamp(totalMinutes, 0, 1439);
        var hour24 = clamped / 60;
        var minute = clamped % 60;
        var isPm = hour24 >= 12;
        var hour12 = hour24 % 12;
        if (hour12 == 0)
        {
            hour12 = 12;
        }

        return (hour12, minute, isPm);
    }

    public static int FromTwelveHour(int hour12, int minute, bool isPm, bool allowEndOfDayMidnight = false)
    {
        if (allowEndOfDayMidnight && hour12 == 12 && minute == 0 && !isPm)
        {
            return 1440;
        }

        var hour24 = (hour12 % 12) + (isPm ? 12 : 0);
        return Math.Clamp(hour24 * 60 + minute, 0, 1439);
    }

    public static string FormatMinuteAmPm(int totalMinutes)
    {
        var (hour12, minute, isPm) = ToTwelveHour(totalMinutes);
        return $"{hour12}:{minute:00} {(isPm ? "PM" : "AM")}";
    }

    public static string FormatRangeAmPm(int startMinute, int endMinute)
        => $"{FormatMinuteAmPm(startMinute)} – {FormatMinuteAmPm(endMinute)}";

    public static string FormatDuration(int startMinute, int endMinute)
    {
        var diff = endMinute - startMinute;
        if (diff <= 0)
        {
            return "Invalid";
        }

        var hours = diff / 60;
        var minutes = diff % 60;
        return hours switch
        {
            0 => $"{minutes}m",
            _ when minutes == 0 => $"{hours}h",
            _ => $"{hours}h {minutes}m"
        };
    }
}
