using System.Globalization;

namespace ScreenTimeTracker.Services;

internal sealed record PrismPoint(string Label, long Runtime, long Foreground, long Active);

internal static class ActivityPrism
{
    internal static PrismPoint[] Group(IEnumerable<ActivityRow> rows, int period)
    {
        string Label(ActivityRow r) => period switch
        {
            0 => string.Create(CultureInfo.InvariantCulture, $"{r.Hour:00}:00  UTC{r.Offset / 60.0:+0.##;-0.##;0}"),
            1 or 2 => r.Day,
            3 => r.Day[..7],
            _ => r.Day[..4]
        };
        return rows.GroupBy(Label).Select(g =>
            new PrismPoint(g.Key, g.Sum(r => r.Runtime), g.Sum(r => r.Foreground), g.Sum(r => r.Active))).ToArray();
    }

    internal static PrismPoint[] ChartPoints(PrismPoint[] points, int period, string firstDay, CultureInfo culture)
    {
        if (period == 0)
            return points.Select(p => p with { Label = p.Label.Replace("  UTC", " /", StringComparison.Ordinal) }).ToArray();
        if (period != 1) return points;

        var first = DateTime.ParseExact(firstDay, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var byDay = points.ToDictionary(p => p.Label, StringComparer.Ordinal);
        return Enumerable.Range(0, 7).Select(i =>
        {
            var day = first.AddDays(i);
            var label = day.ToString("MMM d", culture);
            return byDay.TryGetValue(ActivityBatch.Day(day), out var point)
                ? point with { Label = label } : new PrismPoint(label, 0, 0, 0);
        }).ToArray();
    }
}
