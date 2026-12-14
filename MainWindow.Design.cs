using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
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
    private int _overviewGraphMode;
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
        UsageDistribution.ColumnDefinitions.Clear();
        DistributionLegend.Children.Clear();
        DistributionLegend.ColumnDefinitions.Clear();
        DistributionLegend.RowDefinitions.Clear();
        for (int i = 0; i < 2; i++)
            DistributionLegend.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 3; i++)
            DistributionLegend.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        foreach (var item in top)
            AddSegment(item.ProcessName, item.Duration.TotalSeconds, ChronaPalette.ForApp(item.ProcessName), item.Record.DisplayName);
        if (other > 0) AddSegment(null, other, ChronaPalette.Brush(0xFFB9B4DE), "Other apps");

        void AddSegment(string? name, double seconds, Brush color, string label)
        {
            int column = UsageDistribution.ColumnDefinitions.Count;
            UsageDistribution.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(seconds, GridUnitType.Star) });
            string percent = sum > 0 ? $"{100 * seconds / sum:0.#}%" : "0%";
            string description = $"{label} · {TimeFormatter.FormatTimeSpan(TimeSpan.FromSeconds(seconds))} · {percent}";
            var bar = new Button { Background = color, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                MinWidth = 0, MinHeight = 0, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 0, 2, 0) };
            AutomationProperties.SetName(bar, description);
            AutomationProperties.SetAutomationId(bar, $"UsageSegment{column}");
            Grid.SetColumn(bar, column);
            ToolTipService.SetToolTip(bar, description);
            bar.Click += (_, _) => SelectSegment(bar, name);
            AttachMotion(bar, 1.07, 0.96);
            UsageDistribution.Children.Add(bar);
            var title = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            var percentText = new TextBlock { Text = percent, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var legendBody = new Grid { ColumnSpacing = 6 };
            legendBody.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            legendBody.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            legendBody.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            legendBody.Children.Add(new Border { Width = 9, Height = 9, Background = color, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(title, 1); legendBody.Children.Add(title);
            Grid.SetColumn(percentText, 2); legendBody.Children.Add(percentText);
            var legend = new Button { Content = legendBody, Padding = new Thickness(7, 4, 7, 4), MinHeight = 29, MinWidth = 0,
                CornerRadius = new CornerRadius(9), Background = ChronaPalette.Brush(0x25FFFFFF),
                BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Grid.SetRow(legend, column / 2); Grid.SetColumn(legend, column % 2);
            legend.Click += (_, _) => SelectSegment(legend, name);
            AutomationProperties.SetName(legend, description);
            AutomationProperties.SetAutomationId(legend, $"UsageLegend{column}");
            ToolTipService.SetToolTip(legend, description);
            AttachMotion(legend, 1.025, 0.97);
            DistributionLegend.Children.Add(legend);
        }
    }

    private void SelectSegment(FrameworkElement owner, string? process)
    {
        if (process != null) { OpenDetail(process); return; }
        var menu = new MenuFlyout();
        foreach (var item in _designReport.ListedApps.Where(x => x.Duration > TimeSpan.Zero &&
            !string.Equals(x.ProcessName, "Idle / Away", StringComparison.OrdinalIgnoreCase)).Skip(4))
        {
            var choice = new MenuFlyoutItem { Text = item.Record.DisplayName + " · " + TimeFormatter.FormatTimeSpan(item.Duration) };
            choice.Click += (_, _) => OpenDetail(item.ProcessName);
            menu.Items.Add(choice);
        }
        if (menu.Items.Count > 0) menu.ShowAt(owner);
    }

    private void OpenDetail(string? process)
    {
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
        await new ContentDialog
        {
            Title = "Usage balance", XamlRoot = DashboardRoot.XamlRoot, CloseButtonText = "Done",
            Content = new StackPanel { Spacing = 12, Children =
            {
                new TextBlock { Text = $"Screen time  {TimeFormatter.FormatTimeSpan(_designReport.Summary.Total)}", FontSize = 20 },
                new TextBlock { Text = $"Idle time  {TimeFormatter.FormatTimeSpan(_designReport.Summary.IdleTotal)}", FontSize = 18 },
                new TextBlock { Text = "This compares recorded screen time with idle and away time. Time while tracking was stopped is excluded.", TextWrapping = TextWrapping.Wrap }
            } }
        }.ShowAsync();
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

    private void GraphMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !int.TryParse(button.Tag?.ToString(), out _overviewGraphMode)) return;
        foreach (var b in new[] { BarsButton, AreaButton, LineButton })
        {
            b.ClearValue(Control.BackgroundProperty); b.ClearValue(Control.ForegroundProperty);
        }
        button.Background = ChronaPalette.Brush(0xFF7460EB); button.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
        ChartSelection.Text = "Select a point to inspect its duration";
        UpdateUsageChart();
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

    private void LowerGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (UsageListView == null || UsageChartLive == null) return;
        bool wide = e.NewSize.Width >= 880;
        UsageChartLive.Height = Math.Clamp(DashboardRoot.ActualHeight * .30, 235, 420);
        UsageListView.MaxHeight = Math.Clamp(DashboardRoot.ActualHeight * .43, 330, 600);
        LowerGrid.ColumnDefinitions[0].Width = new GridLength(wide ? 1.45 : 1, GridUnitType.Star);
        LowerGrid.ColumnDefinitions[1].Width = new GridLength(wide ? 1 : 0, GridUnitType.Star);
        Grid.SetColumn(UsageListView, wide ? 1 : 0);
        Grid.SetRow(UsageListView, wide ? 0 : 1);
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
