#if !UNIT_TEST
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.UI.Xaml;
using SkiaSharp;
#endif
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
        private static SKColor GetSeriesColor() => new(119, 97, 220);

        private static TimeSpan ChartMotion() => new Windows.UI.ViewManagement.UISettings().AnimationsEnabled
            ? TimeSpan.FromMilliseconds(350) : TimeSpan.Zero;

        private static SolidColorPaint CreateSeparatorPaint() => new(SKColors.LightGray.WithAlpha(100));

        private static Axis[] CreateXAxes(IList<string> labels, double rotation, double minStep) =>
        [
            new Axis
            {
                Labels = labels,
                LabelsRotation = rotation,
                ForceStepToMin = true,
                MinStep = minStep,
                TextSize = 11,
                SeparatorsPaint = CreateSeparatorPaint()
            }
        ];

        private static Axis[] CreateYAxes(double maxLimit, double minStep) =>
        [
            new Axis
            {
                Name = string.Empty,
                NamePaint = null,
                NameTextSize = 12,
                TextSize = 11,
                MinLimit = 0,
                MaxLimit = maxLimit,
                ForceStepToMin = true,
                MinStep = minStep,
                Labeler = TimeUtil.FormatHoursForYAxis,
                SeparatorsPaint = CreateSeparatorPaint()
            }
        ];

        private static ColumnSeries<double> CreateColumnSeries(List<double> values, SKColor seriesColor) =>
            new()
            {
                Values = values,
                Fill = new SolidColorPaint(seriesColor),
                Rx = 6, Ry = 6,
                MaxBarWidth = 42,
                AnimationsSpeed = ChartMotion(),
                Stroke = null,
                Name = "Usage"
            };

        private static void ApplySeries(LiveChartsCore.SkiaSharpView.WinUI.CartesianChart chart, List<double> values, SKColor color, int mode)
        {
            {
                if (chart.Series?.FirstOrDefault() is ColumnSeries<double> bars) { bars.Values = values; return; }
                var series = CreateColumnSeries(values, color);
                series.Padding = 5;
                chart.Series = [series];
                return;
            }
        }

        internal static void UpdateUsageChart(
            LiveChartsCore.SkiaSharpView.WinUI.CartesianChart chart,
            DashboardReport report,
            DateTime selectedDate,
            DateTime? selectedEndDate = null, int mode = 0)
        {
            if (chart == null || report == null) return;

            var now = DateTime.Now;
            if (selectedEndDate is not { })
            {
                var hourlySlots = report.HourlyHours is { Length: 48 } h ? (double[])h.Clone() : new double[48];
                var hasSlot = report.HasHourlySlot is { Length: 48 } s ? (bool[])s.Clone() : new bool[48];
                ApplyHourlyChart(chart, hourlySlots, hasSlot, selectedDate, now, mode);
            }
            else
            {
                var rangeStartDate = selectedDate.Date;
                int daysToShow = Math.Max(1, (selectedEndDate.Value.Date - rangeStartDate).Days + 1);
                var dailyHours = report.DailyHours is { Length: var len } d && len == daysToShow ? d : new double[daysToShow];
                ApplyDailyChart(chart, dailyHours, rangeStartDate, now, mode);
            }
        }

        private static void ApplyHourlyChart(
            LiveChartsCore.SkiaSharpView.WinUI.CartesianChart chart,
            double[] hourlySlots,
            bool[] hasSlot,
            DateTime selectedDate,
            DateTime now, int mode)
        {
            var seriesColor = GetSeriesColor();
            var today = now.Date;
            var accessibleBars = new List<(string Hour, string Duration)>();
            {
                var values = new List<double>(25);
                var labels = new List<string>(25);
                for (int hr = 0; hr < 24; hr++)
                {
                    string hour = TimeFormatter.FormatClockHour(hr);
                    int firstIdx = hr << 1;
                    int secondIdx = firstIdx | 1;
                    bool repeated = hasSlot[secondIdx];
                    AddBar(hourlySlots[firstIdx], repeated ? $"{hour} (1)" : hour,
                        repeated ? $"{hour} (first occurrence)" : hour);
                    if (repeated)
                        AddBar(hourlySlots[secondIdx], $"{hour} (2)", $"{hour} (second occurrence)");
                }

                void AddBar(double hours, string axisLabel, string hour)
                {
                    values.Add(hours);
                    labels.Add(axisLabel);
                    var duration = TimeSpan.FromTicks((long)Math.Round(hours * TimeSpan.TicksPerHour));
                    accessibleBars.Add((hour, TimeFormatter.FormatTimeSpan(duration)));
                }

                ApplySeries(chart, values, seriesColor, mode);
                chart.AnimationsSpeed = ChartMotion();
                chart.XAxes = CreateXAxes(labels, 0, 3);
                chart.YAxes = CreateYAxes(1, 0.25);
            }

            chart.LegendPosition = LiveChartsCore.Measure.LegendPosition.Hidden;

            if (chart.Parent is HourlyChartHost host)
                host.SetBars(accessibleBars);
        }

        private static void ApplyDailyChart(
            LiveChartsCore.SkiaSharpView.WinUI.CartesianChart chart,
            double[] dailyHours,
            DateTime rangeStartDate,
            DateTime now, int mode)
        {
            var seriesColor = GetSeriesColor();
            var today = now.Date;
            var yesterday = today.AddDays(-1);
            var culture = CultureInfo.CurrentCulture;
            int daysToShow = dailyHours.Length;
            {
                var values = new List<double>(daysToShow);
                var labels = new List<string>(daysToShow);
                bool allZero = true;
                double maxValue = 0;
                int todayIndex = -1;

                for (int i = 0; i < daysToShow; i++)
                {
                    var date = rangeStartDate.AddDays(i);
                    double hours = dailyHours[i];
                    values.Add(hours);
                    if (hours >= 0.0001) allZero = false;
                    if (hours > maxValue) maxValue = hours;

                    if (date == today)
                    {
                        todayIndex = i;
                        labels.Add("Today");
                    }
                    else if (date == yesterday)
                    {
                        labels.Add("Yesterday");
                    }
                    else
                    {
                        labels.Add(date.ToString("MMM d", culture));
                    }
                }

                if (allZero || maxValue < 0.001)
                {
                    maxValue = 0.001;
                }

                double yAxisMax = Math.Ceiling((maxValue switch
                {
                    < 0.005 => 0.01,
                    < 0.05 => 0.1,
                    < 0.5 => 1,
                    _ => Math.Ceiling(maxValue * 1.2)
                }) / 2) * 2;

                bool rotateDateLabels = labels.Count > 12;
                double minStep = Math.Max(1, Math.Ceiling(labels.Count / 12.0));

                const double baseHourStep = 2;
                const int standardMaxYAxisIntervals = 6;
                double yAxisStep = baseHourStep;
                if (yAxisMax > baseHourStep * standardMaxYAxisIntervals)
                {
                    int maxYAxisIntervals = rotateDateLabels ? 4 : standardMaxYAxisIntervals;
                    yAxisStep = baseHourStep * Math.Ceiling(yAxisMax / (baseHourStep * maxYAxisIntervals));
                }

                ApplySeries(chart, values, seriesColor, mode);
                chart.XAxes = CreateXAxes(labels, rotateDateLabels ? 45 : 0, minStep);
                chart.YAxes = CreateYAxes(yAxisMax, yAxisStep);
            }

            chart.LegendPosition = LiveChartsCore.Measure.LegendPosition.Hidden;

            if (chart.Parent is HourlyChartHost host)
                host.SetBars([]);
        }
#endif
    }
}
