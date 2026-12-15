using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Microsoft.UI.Xaml.Automation;
using LiveChartsCore.Kernel;
using LiveChartsCore.Kernel.Sketches;
using ScreenTimeTracker.Helpers;
using ScreenTimeTracker.Models;
using Windows.UI.ViewManagement;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    private string? _distributionKey;
    private TaskCompletionSource? _activityClosed;
    private string? _preferredApp;
    private DateTime? _preferredEnd;
    private string? _dateStripKey;
    private DashboardReport _designReport = DashboardReport.Empty;
    private DateTime _peakDay;


    private void RenderDistribution(DashboardReport report)
    {
        _designReport = report;
        var apps = report.ListedApps.Where(x => x.Duration > TimeSpan.Zero &&
            !string.Equals(x.ProcessName, "Idle / Away", StringComparison.OrdinalIgnoreCase)).ToArray();
        var top = apps.Take(4).ToArray();
        double other = apps.Skip(4).Sum(a => a.Duration.TotalSeconds);
        string key = string.Join("|", top.Select(a => $"{a.ProcessName}:{Math.Round(a.Duration.TotalMinutes)}")) + $"|{Math.Round(other / 60)}";
        RingValue.Text = apps.Length.ToString();
        TopCardNote.Text = apps.Length == 0 ? "Nothing recorded for these dates yet. Your activity will appear here automatically." : "Explore the app to see runtime, foreground and active usage.";
        DistributionLabel.Text = apps.Length == 0 ? "No recorded activity yet" :
            $"{apps.Length} {(apps.Length == 1 ? "application" : "applications")}  ·  activity breakdown";
        double sum = apps.Sum(x => x.Duration.TotalSeconds);
        double recorded = report.Summary.Total.TotalSeconds + report.Summary.IdleTotal.TotalSeconds;
        double balance = recorded > 0 ? 100 * report.Summary.Total.TotalSeconds / recorded : 0;
        double share = sum > 0 ? 100 * report.MostUsed.Duration.TotalSeconds / sum : 0;
        BalanceValue.Text = recorded > 0 ? $"{balance:0}%" : "—";
        BalanceBar.Value = balance;
        TopShareValue.Text = sum > 0 ? $"{share:0}%" : "—";
        AppCountValue.Text = apps.Length.ToString();
        TopShareBar.Value = Math.Clamp(share, 0, 100);
        TopAppButton.IsEnabled = report.MostUsed.Record != null;
        AppsInsightCard.IsEnabled = apps.Length > 0;
        RenderPeak(report);
        if (_distributionKey == key) return;
        _distributionKey = key;
        UsageDistribution.Children.Clear();
        DistributionLegend.Children.Clear();
        DistributionLegend.RowDefinitions.Clear();
        DistributionLegend.ColumnDefinitions.Clear();
        DistributionLegend.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        double angle = -90;
        foreach (var item in top)
            AddSegment(item.ProcessName, item.Duration.TotalSeconds, ChronaPalette.ForApp(item.ProcessName), item.Record.DisplayName);
        if (other > 0) AddSegment(null, other, ChronaPalette.Brush(0xFFB9B4DE), "Other apps");
        if (sum <= 0)
        {
            DistributionLegend.Children.Add(new TextBlock { Text = "No usage to compare yet. Pick another day or let Chrona record your activity.", TextWrapping = TextWrapping.Wrap, Opacity = .72, FontSize = 13 });
        }

        void AddSegment(string? name, double seconds, SolidColorBrush color, string label)
        {
            int column = DistributionLegend.RowDefinitions.Count;
            double sweep = 360 * seconds / sum;
            double gap = Math.Min(3, sweep * .15);
            double begin = angle + gap / 2;
            double length = sweep - gap;
            angle += sweep;
            Point At(double deg)
            {
                double radians = deg * Math.PI / 180;
                return new Point(100 + 77 * Math.Cos(radians), 100 + 77 * Math.Sin(radians));
            }
            var figure = new PathFigure { StartPoint = At(begin) };
            // Split a complete circle into two arcs, since equal endpoints are ambiguous.
            int count = length > 180 ? 2 : 1;
            for (int i = 1; i <= count; i++)
                figure.Segments.Add(new ArcSegment { Point = At(begin + length * i / count), Size = new Size(77, 77), SweepDirection = SweepDirection.Clockwise });
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            var c = color.Color;
            gradient.GradientStops.Add(new GradientStop { Offset = 0, Color = Windows.UI.Color.FromArgb(255,
                (byte)Math.Min(255,c.R+46),(byte)Math.Min(255,c.G+46),(byte)Math.Min(255,c.B+46)) });
            gradient.GradientStops.Add(new GradientStop { Offset = 1, Color = c });
            var arc = new Microsoft.UI.Xaml.Shapes.Path { Data = geometry, Stroke = gradient, StrokeThickness = 19,
                StrokeStartLineCap = PenLineCap.Flat, StrokeEndLineCap = PenLineCap.Flat };
            string percent = $"{100 * seconds / sum:0.#}%";
            string duration = TimeFormatter.FormatTimeSpan(TimeSpan.FromSeconds(seconds));
            string description = $"{label} · {duration} · {percent}";
            ToolTipService.SetToolTip(arc, description);
            arc.PointerEntered += (_, _) => arc.StrokeThickness = 24;
            arc.PointerExited += (_, _) => arc.StrokeThickness = 19;
            arc.PointerPressed += (_, e) => { e.Handled = true; SelectSegment(arc, name); };
            UsageDistribution.Children.Add(arc);
            var body = new Grid { ColumnSpacing = 7 };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.Children.Add(new Border { Width = 10, Height = 10, Background = gradient, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center });
            var title = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var sub = new TextBlock { Text = duration, FontSize = 11, Opacity = .70 };
            var stack = new StackPanel { Spacing = 2, Children = { title, sub } };
            Grid.SetColumn(stack, 1); body.Children.Add(stack);
            var shareText = new TextBlock { Text = percent, VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 12 };
            Grid.SetColumn(shareText, 2); body.Children.Add(shareText);
            DistributionLegend.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var legend = new Button { Content = body, Padding = new Thickness(7, 5, 7, 5), MinHeight = 38, MinWidth = 0,
                CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Windows.UI.Color.FromArgb(24,128,128,160)),
                BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Grid.SetRow(legend, column);
            AutomationProperties.SetName(legend, description);
            AutomationProperties.SetAutomationId(legend, $"UsageSegment{column}");
            ToolTipService.SetToolTip(legend, description);
            legend.Click += (_, _) => SelectSegment(legend, name);
            AttachMotion(legend, 1.018, .98);
            DistributionLegend.Children.Add(legend);
        }
    }

    private async void SelectSegment(FrameworkElement owner, string? process)
    {
        if (process != null) { OpenDetail(process); return; }
        var list = new StackPanel { Spacing = 8 };
        var result = new TaskCompletionSource<bool>();
        string? selected = null;
        foreach (var item in _designReport.ListedApps.Where(x => x.Duration > TimeSpan.Zero &&
            !string.Equals(x.ProcessName, "Idle / Away", StringComparison.OrdinalIgnoreCase)).Skip(4))
        {
            var choice = new Button { Content = item.Record.DisplayName + " · " + TimeFormatter.FormatTimeSpan(item.Duration),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(12) };
            choice.Click += (_, _) => { selected = item.ProcessName; result.TrySetResult(true); };
            list.Children.Add(choice);
        }
        if (list.Children.Count > 0 && await ShowSheetAsync("Other apps", list, result: result)) OpenDetail(selected);
    }

    private void OpenDetail(string? process)
    {
        if (_isReloading) return;
        _preferredApp = process?.ToLowerInvariant();
        _preferredEnd = _viewModel.SelectedEndDate;
        Activity_Click(this, new RoutedEventArgs());
    }
    private void TopApp_Click(object sender, RoutedEventArgs e)
    {
        if (_designReport.MostUsed.Record is { } app) OpenDetail(app.ProcessName);
    }

    private void AppsInsight_Click(object sender, RoutedEventArgs e) => OpenDetail(null);

    private async void Balance_Click(object sender, RoutedEventArgs e)
    {
        await ShowSheetAsync("Usage balance", new StackPanel { Spacing = 12, Children =
            {
                new TextBlock { Text = $"Screen time  {TimeFormatter.FormatTimeSpan(_designReport.Summary.Total)}", FontSize = 20 },
                new TextBlock { Text = $"Idle time  {TimeFormatter.FormatTimeSpan(_designReport.Summary.IdleTotal)}", FontSize = 18 },
                new TextBlock { Text = "This compares recorded screen time with idle and away time. Time while tracking was stopped is excluded.", TextWrapping = TextWrapping.Wrap }
            } }, "Done");
    }

    private void RenderPeak(DashboardReport report)
    {
        double[] values = _viewModel.SelectedEndDate.HasValue ? report.DailyHours ?? [] : report.HourlyHours ?? [];
        int index = values.Length == 0 ? -1 : Array.IndexOf(values, values.Max());
        if (index < 0 || values[index] <= 0)
        {
            PeakValue.Text = "—"; PeakDuration.Text = "No recorded activity"; PeakCard.IsEnabled = false; return;
        }
        _peakDay = _viewModel.SelectedDate.AddDays(_viewModel.SelectedEndDate.HasValue ? index : 0);
        PeakValue.Text = _viewModel.SelectedEndDate.HasValue ? _peakDay.ToString("MMM d") : DateTime.Today.AddHours(index / 2).ToString("h tt");
        PeakDuration.Text = TimeFormatter.FormatTimeSpan(TimeSpan.FromHours(values[index]));
        PeakCard.IsEnabled = true;
    }

    private async void Peak_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedEndDate.HasValue) await LoadSelectedUsageAsync(_peakDay, null);
        ChartSelection.Text = $"Peak · {PeakValue.Text} · {PeakDuration.Text}";
        ChartCard.StartBringIntoView();
        AnimateEntrance(ChartCard);
    }

    private void RenderDateStrip(DateTime start, DateTime? end)
    {
        string key = $"{start:d}|{end:d}|{DateTime.Today:d}";
        if (_dateStripKey == key) return;
        _dateStripKey = key;
        DateStrip.Children.Clear(); DateStrip.ColumnDefinitions.Clear();
        DateTime anchor = end ?? start;
        DateTime first = anchor.AddDays(-Math.Min(6, (anchor - DateTime.MinValue.Date).Days));
        for (int i = 0; i < 7; i++)
        {
            DateTime day = first.AddDays(i);
            DateStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bool highlighted = day >= start && day <= anchor;
            var button = new Button { Content = new StackPanel { Spacing = 2, Children =
                { new TextBlock { Text = day.ToString("ddd"), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center },
                  new TextBlock { Text = day.Day.ToString(), FontSize = 19, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center } } },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                IsEnabled = day <= DateTime.Today, MinWidth = 0, Padding = new Thickness(2, 7, 2, 7), CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(0) };
            if (highlighted) { button.Background = ChronaPalette.Brush(0xFF7460EB); button.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White); }
            AutomationProperties.SetName(button, day.ToString("D"));
            button.Click += async (_, _) => await LoadSelectedUsageAsync(day, null);
            AttachMotion(button, 1.04, 0.95);
            Grid.SetColumn(button, i); DateStrip.Children.Add(button);
        }
        NextDay.IsEnabled = anchor < DateTime.Today;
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

    private void OverviewGraph_DataPointerDown(IChartView chart, IEnumerable<ChartPoint> points)
    {
        var point = points.FirstOrDefault();
        if (point == null) return;
        var labels = UsageChartLive.XAxes.FirstOrDefault()?.Labels;
        int index = point.Index;
        if (labels == null || index < 0 || index >= labels.Count || point.Context.DataSource is not double hours) return;
        ChartSelection.Text = $"{labels[index]} · {TimeFormatter.FormatTimeSpan(TimeSpan.FromHours(hours))}";
        AnimateEntrance(ChartSelection);
    }

    private static void AttachMotion(Button button, double hover = 1.025, double pressed = 0.97)
    {
        if (!new UISettings().AnimationsEnabled) return;
        var scale = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
        button.RenderTransform = scale; button.RenderTransformOrigin = new Windows.Foundation.Point(.5,.5);
        Storyboard? active = null;
        void Animate(double target)
        {
            active?.Stop();
            active = new Storyboard();
            foreach (var property in new[] { "ScaleX", "ScaleY" })
            {
                var animation = new DoubleAnimation { To = target, Duration = new Duration(TimeSpan.FromMilliseconds(160)),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, EnableDependentAnimation = true };
                Storyboard.SetTarget(animation, scale); Storyboard.SetTargetProperty(animation, property);
                active.Children.Add(animation);
            }
            active.Begin();
        }
        button.PointerEntered += (_, _) => Animate(hover);
        button.PointerExited += (_, _) => Animate(1);
        button.PointerPressed += (_, _) => Animate(pressed);
        button.PointerReleased += (_, _) => Animate(hover);
        button.PointerCaptureLost += (_, _) => Animate(1);
    }

    private void HeadingGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (QuickPeriods == null) return;
        bool wide = e.NewSize.Width >= 680;
        Grid.SetRow(QuickPeriods, wide ? 0 : 1);
        Grid.SetColumn(QuickPeriods, wide ? 1 : 0);
        Grid.SetColumnSpan(QuickPeriods, wide ? 1 : 2);
        QuickPeriods.VerticalAlignment = VerticalAlignment.Center;
    }

    private bool? _wideCards;
    private void CardLayout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ScreenCard == null || TopCard == null || ChartCard == null || UsageListView == null || InsightGrid == null) return;
        bool wide = e.NewSize.Width >= 760;
        if (_wideCards == wide) return;
        _wideCards = wide;
        CardLayout.ColumnDefinitions[1].Width = new GridLength(wide ? 1 : 0, GridUnitType.Star);
        Grid.SetRow(TopCard, wide ? 0 : 1); Grid.SetColumn(TopCard, wide ? 1 : 0);
        Grid.SetRow(ChartCard, wide ? 1 : 2);
        Grid.SetRow(UsageListView, wide ? 1 : 3); Grid.SetColumn(UsageListView, wide ? 1 : 0);
        Grid.SetRow(InsightGrid, wide ? 2 : 4);
        UsageChartLive.Height = wide ? 255 : 225;
    }

    private void OverviewNav_Click(object sender, RoutedEventArgs e) => _activityClosed?.TrySetResult();

    private void UsageItem_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not AppUsageRecord record) return;
        if (string.Equals(record.ProcessName, "Idle / Away", StringComparison.OrdinalIgnoreCase)) { Balance_Click(sender, new RoutedEventArgs()); return; }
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
