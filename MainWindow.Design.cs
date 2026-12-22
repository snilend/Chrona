using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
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
        ChartSelection.Text = $"{bar.Name} · {TimeFormatter.FormatTimeSpan(TimeSpan.FromHours(bar.Hours))}";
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
