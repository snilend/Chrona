using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Automation;
using Windows.Foundation;
using ScreenTimeTracker.Helpers;
using ScreenTimeTracker.Models;
using Windows.UI.ViewManagement;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    private TaskCompletionSource? _activityClosed;
    private string? _preferredApp;
    private DateTime? _preferredEnd;
    private DashboardReport _designReport = DashboardReport.Empty;
    private IReadOnlyList<ChartBar> _chartBars = [];
    private string? _ringKey;

    // Ring of the four longest apps; everything else shares one grey segment.
    private void RenderRing(DashboardReport report)
    {
        bool dark = DashboardRoot.ActualTheme == ElementTheme.Dark;
        var apps = report.ListedApps.Where(x => x.Duration > TimeSpan.Zero && !x.Record.IsIdle).ToArray();
        var top = apps.Take(4).ToArray();
        double other = apps.Skip(4).Sum(a => a.Duration.TotalSeconds);
        double sum = apps.Sum(a => a.Duration.TotalSeconds);
        string key = dark + "|" + string.Join("|", top.Select(a => $"{a.ProcessName}:{a.Record.DisplayName}:{Math.Round(a.Duration.TotalMinutes)}")) + $"|{apps.Length}:{Math.Round(other / 60)}";
        if (_ringKey == key) return;
        _ringKey = key;
        RingValue.Text = apps.Length.ToString();
        UsageDistribution.Children.Clear();
        DistributionLegend.Children.Clear();
        if (sum <= 0) return;

        uint[] colors = [ChronaPalette.Accent(dark), 0xFF30B0C7, 0xFF5856D6, 0xFFFF9500];
        double angle = -90;
        for (int i = 0; i < top.Length; i++)
            AddSegment(top[i].ProcessName, top[i].Record.DisplayName, top[i].Duration.TotalSeconds, colors[i]);
        if (other > 0) AddSegment(null, "Other apps", other, 0xFF8E8E93);

        void AddSegment(string? process, string label, double seconds, uint color)
        {
            double sweep = 360 * seconds / sum;
            // A small gap between neighbours; a lone segment stays a full ring.
            double gap = sweep >= 359.9 ? 0.1 : Math.Min(2.5, sweep * .15);
            double begin = angle + gap / 2, length = sweep - gap;
            angle += sweep;
            string percent = $"{100 * seconds / sum:0}%";
            string description = $"{label} · {TimeFormatter.FormatShort(TimeSpan.FromSeconds(seconds))} · {percent}";
            var arc = RingArc(begin, length, color);
            ToolTipService.SetToolTip(arc, description);
            arc.PointerEntered += (_, _) => arc.StrokeThickness = 24;
            arc.PointerExited += (_, _) => arc.StrokeThickness = 20;
            arc.PointerPressed += (_, e) => { e.Handled = true; SelectSegment(process); };
            UsageDistribution.Children.Add(arc);

            var line = new Grid { ColumnSpacing = 8 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = ChronaPalette.Brush(color), VerticalAlignment = VerticalAlignment.Center });
            var name = new TextBlock { Text = label, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            var share = new TextBlock { Text = percent, FontSize = 12, Opacity = .65 };
            Grid.SetColumn(name, 1); Grid.SetColumn(share, 2);
            line.Children.Add(name); line.Children.Add(share);
            var legend = new Button { Content = line, Padding = new Thickness(6, 3, 6, 3), MinHeight = 0, MinWidth = 0,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(legend, description);
            AutomationProperties.SetAutomationId(legend, $"UsageSegment{DistributionLegend.Children.Count}");
            legend.Click += (_, _) => SelectSegment(process);
            DistributionLegend.Children.Add(legend);
        }
    }

    // Part of a ring of radius 80 around (100,100), from an angle in degrees.
    private static Microsoft.UI.Xaml.Shapes.Path RingArc(double begin, double length, uint color)
    {
        Point At(double degrees) => new(100 + 80 * Math.Cos(degrees * Math.PI / 180), 100 + 80 * Math.Sin(degrees * Math.PI / 180));
        var figure = new PathFigure { StartPoint = At(begin) };
        // Two arcs for a large part, since nearly equal endpoints are ambiguous.
        int parts = length > 180 ? 2 : 1;
        for (int i = 1; i <= parts; i++)
            figure.Segments.Add(new ArcSegment { Point = At(begin + length * i / parts), Size = new Size(80, 80), SweepDirection = SweepDirection.Clockwise });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return new Microsoft.UI.Xaml.Shapes.Path { Data = geometry, Stroke = ChronaPalette.Brush(color), StrokeThickness = 20 };
    }

    private async void SelectSegment(string? process)
    {
        if (process != null) { OpenDetail(process); return; }
        var list = new StackPanel { Spacing = 6 };
        var result = new TaskCompletionSource<bool>();
        string? selected = null;
        foreach (var item in _designReport.ListedApps.Where(x => x.Duration > TimeSpan.Zero && !x.Record.IsIdle).Skip(4))
        {
            var choice = new Button { Content = item.Record.DisplayName + " · " + TimeFormatter.FormatShort(item.Duration),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(8) };
            choice.Click += (_, _) => { selected = item.ProcessName; result.TrySetResult(true); };
            list.Children.Add(choice);
        }
        if (list.Children.Count > 0 && await ShowSheetAsync("Other apps", list, result: result)) OpenDetail(selected);
    }

    // A narrow window keeps the ring and drops its legend.
    private void ChartRow_SizeChanged(object sender, SizeChangedEventArgs e) =>
        DistributionLegend.Visibility = e.NewSize.Width >= 720 ? Visibility.Visible : Visibility.Collapsed;

    // Each row's bar is measured against the longest one in the list.
    private void UpdateShares()
    {
        var rows = _viewModel.ListedRecords;
        double longest = rows.Count == 0 ? 0 : rows.Max(r => r.Duration.TotalSeconds);
        foreach (var row in rows)
            row.Share = longest > 0 ? row.Duration.TotalSeconds / longest : 0;
    }

    private void OpenDetail(string? process)
    {
        if (_isReloading) return;
        _preferredApp = process?.ToLowerInvariant();
        _preferredEnd = _viewModel.SelectedEndDate;
        Activity_Click(this, new RoutedEventArgs());
    }
    private void RenderPeriodSelection(DateTime start, DateTime? end)
    {
        var today = DateTime.Today;
        string? selected = end is not DateTime last ? (start == today ? "day" : null)
            : last != today ? null
            : start == new DateTime(today.Year, today.Month, 1) ? "month"
            : start == new DateTime(today.Year, 1, 1) ? "year"
            : start == today.AddDays(-6) ? "week" : null;
        foreach (var button in QuickPeriods.Children.OfType<Button>())
        {
            if ((string)button.Tag == selected)
                button.Background = ChronaPalette.Brush(DashboardRoot.ActualTheme == ElementTheme.Dark ? 0xFF636366u : 0xFFFFFFFFu);
            else
                button.ClearValue(Control.BackgroundProperty);
        }
        NextDay.IsEnabled = (end ?? start) < today;
    }

    private async void PreviousDay_Click(object sender, RoutedEventArgs e) => await ShiftPeriod(-1);
    private async void NextDay_Click(object sender, RoutedEventArgs e) => await ShiftPeriod(1);
    private async Task ShiftPeriod(int sign)
    {
        var start = _viewModel.SelectedDate;
        var end = _viewModel.SelectedEndDate;
        int days = end is DateTime last ? (last.Date - start.Date).Days + 1 : 1;
        var shifted = start.AddDays(days * sign);
        if (shifted > DateTime.Today || shifted < new DateTime(1900,1,1)) return;
        await LoadSelectedUsageAsync(shifted, end.HasValue ? (end.Value.AddDays(days * sign) < DateTime.Today ? end.Value.AddDays(days * sign) : DateTime.Today) : null);
    }

    private async void Period_Click(object sender, RoutedEventArgs e)
    {
        var today = DateTime.Today;
        var mode = (sender as Button)?.Tag as string;
        await LoadSelectedUsageAsync(mode switch
        {
            "week" => today.AddDays(-6), "month" => new DateTime(today.Year, today.Month, 1),
            "year" => new DateTime(today.Year, 1, 1), _ => today
        }, mode == "day" ? null : today);
    }

    private void UsageChart_Selected(int index)
    {
        if (index < 0 || index >= _chartBars.Count) return;
        var bar = _chartBars[index];
        ChartSelection.Text = $"{bar.Name} · {TimeFormatter.FormatShort(TimeSpan.FromHours(bar.Hours))}";
        AnimateEntrance(ChartSelection);
    }

    // The period controls sit beside the total, or under it in a narrow window.
    private void HeadingGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool wide = e.NewSize.Width >= 600;
        Grid.SetRow(PeriodControls, wide ? 0 : 1);
        Grid.SetColumn(PeriodControls, wide ? 1 : 0);
        Grid.SetColumnSpan(PeriodControls, wide ? 1 : 2);
    }

    // Below this height the page scrolls instead of squeezing the app list away.
    private const double OverviewMinimumHeight = 520;

    private void HistoryDashboard_SizeChanged(object sender, SizeChangedEventArgs e) =>
        OverviewContent.Height = Math.Max(OverviewMinimumHeight, e.NewSize.Height);

    private void OverviewNav_Click(object sender, RoutedEventArgs e)
    {
        _nextPage = null;
        _activityClosed?.TrySetResult();
    }

    private void UsageItem_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not AppUsageRecord record) return;
        if (record.IsIdle) return;
        OpenDetail(record.ProcessName);
    }

    private static void AnimateEntrance(UIElement element)
    {
        if (!new UISettings().AnimationsEnabled) return;
        var translate = new TranslateTransform { Y = 12 };
        element.RenderTransform = translate;
        var fade = new DoubleAnimation { From = 0, To = 1, Duration = new Duration(TimeSpan.FromMilliseconds(240)), EnableDependentAnimation = true };
        var slide = new DoubleAnimation { From = 12, To = 0, Duration = new Duration(TimeSpan.FromMilliseconds(300)), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, EnableDependentAnimation = true };
        var story = new Storyboard();
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        Storyboard.SetTarget(slide, translate);
        Storyboard.SetTargetProperty(slide, "Y");
        story.Children.Add(fade);
        story.Children.Add(slide);
        story.Begin();
    }
}
