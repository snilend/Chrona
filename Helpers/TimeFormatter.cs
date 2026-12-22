namespace ScreenTimeTracker.Helpers;

public static class TimeFormatter
{
    public static string FormatClockHour(int hour, System.Globalization.CultureInfo? culture = null) =>
        new DateTime(2000, 1, 1, hour, 0, 0).ToString("t", culture ?? System.Globalization.CultureInfo.CurrentCulture);

    // For glancing: whole minutes, and seconds only under a minute.
    public static string FormatShort(TimeSpan time)
    {
        if (time.TotalMinutes < 1) return $"{time.Seconds}s";
        int hours = (int)time.TotalHours;
        if (hours == 0) return $"{time.Minutes}m";
        return time.Minutes == 0 ? $"{hours}h" : $"{hours}h {time.Minutes}m";
    }

    public static string FormatTimeSpan(TimeSpan time, bool useTotalHours = false)
    {
        if (!useTotalHours)
        {
            const int MaxReasonableDays = 365;
            if (time.TotalDays > MaxReasonableDays)
                time = TimeSpan.FromDays(MaxReasonableDays);

            int days = (int)time.TotalDays;
            if (days > 0)
                return $"{days}d {time.Hours}h {time.Minutes}m";
        }

        int hours = (int)time.TotalHours;
        if (hours > 0)
            return $"{hours}h {time.Minutes}m {time.Seconds}s";
        if (time.Minutes > 0)
            return $"{time.Minutes}m {time.Seconds}s";
        return $"{time.Seconds}s";
    }
}

public static class TimeUtil
{
    public static string FormatHoursForYAxis(double value)
    {
        var time = TimeSpan.FromHours(value);
        if (time.TotalMinutes < 1)
            return $"{time.TotalSeconds:F0}s";
        if (time.TotalHours < 1)
            return $"{time.TotalMinutes:F0}m";
        return $"{Math.Floor(time.TotalHours)}h";
    }
}
