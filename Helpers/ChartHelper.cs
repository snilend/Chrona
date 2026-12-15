#if !UNIT_TEST
using System.Globalization;

namespace ScreenTimeTracker.Helpers
{
    public class ChartHelper
    {
        // Bars for the overview: hours of one day, or days of a range.
        internal static List<ChartBar> Bars(DashboardReport report, DateTime selectedDate, DateTime? selectedEndDate)
        {
            var bars = new List<ChartBar>();
            if (selectedEndDate is not { } end)
            {
                var slots = report.HourlyHours is { Length: 48 } h ? h : new double[48];
                var hasSlot = report.HasHourlySlot is { Length: 48 } s ? s : new bool[48];
                for (int hr = 0; hr < 24; hr++)
                {
                    string hour = TimeFormatter.FormatClockHour(hr);
                    bool repeated = hasSlot[hr * 2 + 1];
                    bars.Add(new(hour, repeated ? $"{hour} (first occurrence)" : hour, slots[hr * 2]));
                    if (repeated) bars.Add(new(hour, $"{hour} (second occurrence)", slots[hr * 2 + 1]));
                }
                return bars;
            }

            int days = Math.Max(1, (end.Date - selectedDate.Date).Days + 1);
            var daily = report.DailyHours is { } d && d.Length == days ? d : new double[days];
            var culture = CultureInfo.CurrentCulture;
            for (int i = 0; i < days; i++)
            {
                var date = selectedDate.Date.AddDays(i);
                string label = date.ToString("MMM d", culture);
                bars.Add(new(label, label, daily[i]));
            }
            return bars;
        }
    }
}
#endif
