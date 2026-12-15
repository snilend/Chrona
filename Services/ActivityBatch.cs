namespace ScreenTimeTracker.Services;

internal readonly record struct ActivityRow(string App, string Day, int Hour, int Offset,
    long Runtime, long Foreground, long Active);

// A wall-clock day never compresses empty hours. Repeated hours retain separate
// UTC offsets, so the autumn clock change cannot silently merge observations.
internal static class ActivityDayTimeline
{
    internal static (string Key, long[] Values)[] Build(IEnumerable<ActivityRow> rows, System.Globalization.CultureInfo? culture = null)
    {
        var byHour = rows.ToLookup(r => r.Hour);
        var points = new List<(string Key, long[] Values)>(25);
        for (int hour = 0; hour < 24; hour++)
        {
            string label = Helpers.TimeFormatter.FormatClockHour(hour, culture);
            var offsets = byHour[hour].GroupBy(r => r.Offset).OrderByDescending(g => g.Key).ToArray();
            if (offsets.Length == 0) points.Add((label, new long[3]));
            else foreach (var group in offsets)
                points.Add((offsets.Length == 1 ? label : $"{label} (UTC{group.Key / 60.0:+0.##;-0.##;0})",
                    [group.Sum(r => r.Runtime), group.Sum(r => r.Foreground), group.Sum(r => r.Active)]));
        }
        return points.ToArray();
    }
}

// Each batch covers disjoint time from the previous checkpoint. Within one batch
// runtime is the union of all process lifetimes and observed foreground visits.
internal sealed class ActivityBatch
{
    internal readonly Guid Id = Guid.NewGuid();
    private readonly Dictionary<(string App, DateTimeOffset Hour), Bucket> _hours = new();

    private sealed class Bucket
    {
        public readonly List<(long Start, long End)> Spans = [];
        public long Focus;
        public long Active;

        public long Runtime()
        {
            Spans.Sort();
            long total = 0, end = long.MinValue;
            foreach (var span in Spans)
            {
                total += Math.Max(0, span.End - Math.Max(span.Start, end));
                end = Math.Max(end, span.End);
            }
            return total;
        }
    }

    // A previous input can keep the beginning active. A fresh input after
    // idle can also cover the end. Never count the gap or double-count overlap.
    internal void AddFocus(string app, DateTimeOffset start, DateTimeOffset end,
        long? previousAge, long? currentAge)
    {
        long length = end.ToUnixTimeMilliseconds() - start.ToUnixTimeMilliseconds();
        if (length <= 0) return;
        long prefix = Math.Clamp(300000L - (previousAge ?? 300000), 0, length);
        if (currentAge is long age && age >= 0 && age < length && age < 300000)
        {
            var resumed = end.AddMilliseconds(-age);
            Add(app, start, resumed, true, prefix);
            Add(app, resumed, end, true, age);
        }
        else Add(app, start, end, true, prefix);
    }

    internal void Add(string app, DateTimeOffset start, DateTimeOffset end,
        bool focused = false, long activeMs = 0)
    {
        app = app.ToLowerInvariant();
        while (start < end)
        {
            var hour = new DateTimeOffset(start.Date.AddHours(start.Hour), start.Offset);
            var stop = end < hour.AddHours(1) ? end.ToOffset(start.Offset) : hour.AddHours(1);
            long a = start.ToUnixTimeMilliseconds(), b = stop.ToUnixTimeMilliseconds();
            if (b > a)
            {
                if (!_hours.TryGetValue((app, hour), out var bucket))
                    _hours[(app, hour)] = bucket = new();
                bucket.Spans.Add((a, b));
                if (focused)
                {
                    bucket.Focus += b - a;
                    long used = Math.Clamp(activeMs, 0, b - a);
                    bucket.Active += used;
                    activeMs -= used;
                }
            }
            start = stop;
        }
    }

    internal IEnumerable<ActivityRow> Rows()
    {
        foreach (var ((app, hour), bucket) in _hours)
            yield return new(app, Day(hour.Date), hour.Hour, (int)hour.Offset.TotalMinutes,
                bucket.Runtime(), bucket.Focus, bucket.Active);
    }

    internal static string Day(DateTime date) =>
        date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
