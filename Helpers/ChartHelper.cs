using ScreenTimeTracker.Models;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ScreenTimeTracker.Helpers
{
    public class ChartHelper
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ReadOnlySpan<AppUsageRecord> AsSpan(IEnumerable<AppUsageRecord> records) =>
            records switch
            {
                List<AppUsageRecord> list => CollectionsMarshal.AsSpan(list),
                AppUsageRecord[] array => array,
                _ => CollectionsMarshal.AsSpan(records.ToList())
            };

        internal static double[] CalculateDailyHours(
            IEnumerable<AppUsageRecord> usageRecords,
            DateTime rangeStartDate,
            int daysToShow,
            DateTime now)
        {
            var values = new double[daysToShow];
            if (daysToShow <= 0) return values;

            long rangeStartTicks = rangeStartDate.Date.Ticks;
            long rangeEndTicks = rangeStartTicks + (long)daysToShow * TimeSpan.TicksPerDay;
            ComputeDailyFromSpan(AsSpan(usageRecords), rangeStartTicks, rangeEndTicks, now.Ticks, values);
            return values;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryExtractDailyInterval(
            AppUsageRecord record,
            long rangeStartTicks,
            long rangeEndTicks,
            long nowTicks,
            out long rawDayTicks,
            out long startTicks,
            out long endTicks,
            out bool isCaptured)
        {
            if (record.CapturedInterval is { } captured)
            {
                rawDayTicks = record.Date != default ? record.Date.Ticks : captured.Start.Date.Ticks;
                if (rawDayTicks < rangeStartTicks || rawDayTicks >= rangeEndTicks)
                {
                    startTicks = 0;
                    endTicks = 0;
                    isCaptured = true;
                    return false;
                }

                startTicks = captured.Start.UtcTicks;
                endTicks = captured.End.UtcTicks;
                if (endTicks <= startTicks)
                {
                    isCaptured = true;
                    return false;
                }

                long durTicks = record.Duration.Ticks;
                if (durTicks > 0 && endTicks - startTicks > durTicks)
                    endTicks = startTicks + durTicks;

                isCaptured = true;
                return true;
            }

            rawDayTicks = record.Date != default ? record.Date.Ticks : record.StartTime.Ticks;
            if (rawDayTicks < rangeStartTicks || rawDayTicks >= rangeEndTicks)
            {
                startTicks = 0;
                endTicks = 0;
                isCaptured = false;
                return false;
            }

            startTicks = record.StartTime.Ticks;
            long wallDurTicks = record.Duration.Ticks;
            if (record.EndTime is { } end)
                endTicks = wallDurTicks > 0 ? startTicks + wallDurTicks : end.Ticks;
            else if (record.IsFocused)
                endTicks = nowTicks > startTicks ? nowTicks : startTicks + wallDurTicks;
            else
                endTicks = startTicks + wallDurTicks;

            isCaptured = false;
            return endTicks > startTicks;
        }

        private static void ComputeDailyFromSpan(
            ReadOnlySpan<AppUsageRecord> records,
            long rangeStartTicks,
            long rangeEndTicks,
            long nowTicks,
            double[] values)
        {
            int daysToShow = values.Length;
            var capturedSlots = new UsageIntervalEngine.IntervalSlot[daysToShow];
            UsageIntervalEngine.IntervalSlot[]? wallSlots = null;
            bool anyOutOfOrder = false;
            long cachedDayStart = long.MinValue;
            long cachedDayEnd = long.MinValue;
            int cachedDayIndex = -1;

            for (int i = 0; i < records.Length; i++)
            {
                if (!TryExtractDailyInterval(records[i], rangeStartTicks, rangeEndTicks, nowTicks,
                        out long rawDayTicks, out long startTicks, out long endTicks, out bool isCaptured))
                    continue;

                int dayIndex;
                if (rawDayTicks >= cachedDayStart && rawDayTicks < cachedDayEnd)
                {
                    dayIndex = cachedDayIndex;
                }
                else
                {
                    dayIndex = (int)((rawDayTicks - rangeStartTicks) / TimeSpan.TicksPerDay);
                    cachedDayIndex = dayIndex;
                    cachedDayStart = rangeStartTicks + dayIndex * TimeSpan.TicksPerDay;
                    cachedDayEnd = cachedDayStart + TimeSpan.TicksPerDay;
                }

                if (isCaptured)
                {
                    if (!UsageIntervalEngine.TryAppendMonotonic(ref capturedSlots[dayIndex], startTicks, endTicks))
                        anyOutOfOrder = true;
                }
                else
                {
                    wallSlots ??= new UsageIntervalEngine.IntervalSlot[daysToShow];
                    if (!UsageIntervalEngine.TryAppendMonotonic(ref wallSlots[dayIndex], startTicks, endTicks))
                        anyOutOfOrder = true;
                }
            }

            if (!anyOutOfOrder)
            {
                for (int i = 0; i < daysToShow; i++)
                {
                    long totalTicks = UsageIntervalEngine.FinalizeSlotTicks(in capturedSlots[i]);
                    if (wallSlots != null) totalTicks += UsageIntervalEngine.FinalizeSlotTicks(in wallSlots[i]);
                    if (totalTicks > 0)
                        values[i] = Math.Min(24.0, totalTicks / (double)TimeSpan.TicksPerHour);
                }
                return;
            }

            int bucketCount = wallSlots != null ? daysToShow * 2 : daysToShow;
            int totalOutOfOrder = 0;
            var offsets = ArrayPool<int>.Shared.Rent(bucketCount);
            var cursors = ArrayPool<int>.Shared.Rent(bucketCount);
            UsageIntervalEngine.AssignOutOfOrderOffsets(capturedSlots, 0, offsets, cursors, ref totalOutOfOrder);
            if (wallSlots != null)
                UsageIntervalEngine.AssignOutOfOrderOffsets(wallSlots, daysToShow, offsets, cursors, ref totalOutOfOrder);

            var startBuf = ArrayPool<long>.Shared.Rent(totalOutOfOrder);
            var endBuf = ArrayPool<long>.Shared.Rent(totalOutOfOrder);
            try
            {
                cachedDayStart = long.MinValue;
                cachedDayEnd = long.MinValue;
                cachedDayIndex = -1;
                for (int i = 0; i < records.Length; i++)
                {
                    if (!TryExtractDailyInterval(records[i], rangeStartTicks, rangeEndTicks, nowTicks,
                            out long rawDayTicks, out long startTicks, out long endTicks, out bool isCaptured))
                        continue;

                    int dayIndex;
                    if (rawDayTicks >= cachedDayStart && rawDayTicks < cachedDayEnd)
                    {
                        dayIndex = cachedDayIndex;
                    }
                    else
                    {
                        dayIndex = (int)((rawDayTicks - rangeStartTicks) / TimeSpan.TicksPerDay);
                        cachedDayIndex = dayIndex;
                        cachedDayStart = rangeStartTicks + dayIndex * TimeSpan.TicksPerDay;
                        cachedDayEnd = cachedDayStart + TimeSpan.TicksPerDay;
                    }

                    int bucket;
                    if (isCaptured)
                    {
                        if (!capturedSlots[dayIndex].OutOfOrder) continue;
                        bucket = dayIndex;
                    }
                    else
                    {
                        if (!wallSlots![dayIndex].OutOfOrder) continue;
                        bucket = daysToShow + dayIndex;
                    }

                    int pos = cursors[bucket]++;
                    startBuf[pos] = startTicks;
                    endBuf[pos] = endTicks;
                }

                for (int i = 0; i < daysToShow; i++)
                {
                    long totalTicks = UsageIntervalEngine.ResolveSlotTicks(in capturedSlots[i], i, offsets, startBuf, endBuf);
                    if (wallSlots != null)
                        totalTicks += UsageIntervalEngine.ResolveSlotTicks(in wallSlots[i], daysToShow + i, offsets, startBuf, endBuf);
                    if (totalTicks > 0)
                        values[i] = Math.Min(24.0, totalTicks / (double)TimeSpan.TicksPerHour);
                }
            }
            finally
            {
                ArrayPool<long>.Shared.Return(startBuf);
                ArrayPool<long>.Shared.Return(endBuf);
                ArrayPool<int>.Shared.Return(offsets);
                ArrayPool<int>.Shared.Return(cursors);
            }
        }

        internal static double[] CalculateHourlyHours(
            IEnumerable<AppUsageRecord> records,
            TimeZoneInfo zone,
            DateTime now,
            out bool[] hasSlot)
        {
            long nowTicks = now.Ticks;
            var span = AsSpan(records);
            using var acc = new UsageIntervalEngine.HourlyIntervalAccumulator(zone);
            for (int i = 0; i < span.Length; i++)
            {
                var record = span[i];
                if (record.CapturedInterval is { } captured)
                {
                    acc.AddCaptured(captured.Start, captured.End);
                }
                else
                {
                    long wallStartTicks = record.StartTime.Ticks;
                    long wallEndTicks = record.EndTime is { } we
                        ? we.Ticks
                        : (record.IsFocused ? nowTicks : wallStartTicks + record.Duration.Ticks);
                    acc.AddWall(wallStartTicks, wallEndTicks);
                }
            }
            return acc.Finish(out hasSlot);
        }

#if !UNIT_TEST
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
#endif
    }
}
