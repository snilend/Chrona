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
    private string? _distributionKey;
    private TaskCompletionSource? _activityClosed;
    private string? _preferredApp;

    private void RenderDistribution(DashboardReport report)
    {
        var apps = report.ListedApps.Where(x => x.Duration > TimeSpan.Zero &&
            !string.Equals(x.ProcessName, "Idle / Away", StringComparison.OrdinalIgnoreCase)).ToArray();
        var top = apps.Take(5).ToArray();
        double other = apps.Skip(5).Sum(a => a.Duration.TotalSeconds);
        string key = string.Join("|", top.Select(a => $"{a.ProcessName}:{Math.Round(a.Duration.TotalMinutes)}")) + $"|{Math.Round(other / 60)}";
        DistributionLabel.Text = apps.Length == 0 ? "No recorded activity yet" :
            $"{apps.Length} {(apps.Length == 1 ? "application" : "applications")}  ·  activity breakdown";
        if (_distributionKey == key) return;
        _distributionKey = key;
        UsageDistribution.Children.Clear();
        UsageDistribution.ColumnDefinitions.Clear();
        foreach (var item in top)
            AddSegment(item.ProcessName, item.Duration.TotalSeconds, ChronaPalette.ForApp(item.ProcessName), item.Record.DisplayName);
        if (other > 0) AddSegment("Other apps", other, ChronaPalette.Brush(0xFFB9B4DE), "Other apps");

        void AddSegment(string name, double seconds, Brush color, string label)
        {
            int column = UsageDistribution.ColumnDefinitions.Count;
            UsageDistribution.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(seconds, GridUnitType.Star) });
            var bar = new Border { Background = color, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 2, 0) };
            Grid.SetColumn(bar, column);
            ToolTipService.SetToolTip(bar, $"{label} • {TimeFormatter.FormatTimeSpan(TimeSpan.FromSeconds(seconds))}");
            UsageDistribution.Children.Add(bar);
        }
    }

    private void LowerGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool wide = e.NewSize.Width >= 880;
        LowerGrid.ColumnDefinitions[0].Width = new GridLength(wide ? 1.45 : 1, GridUnitType.Star);
        LowerGrid.ColumnDefinitions[1].Width = new GridLength(wide ? 1 : 0, GridUnitType.Star);
        Grid.SetColumn(UsageListView, wide ? 1 : 0);
        Grid.SetRow(UsageListView, wide ? 0 : 1);
    }

    private void OverviewNav_Click(object sender, RoutedEventArgs e) => _activityClosed?.TrySetResult();

    private void UsageItem_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not AppUsageRecord record) return;
        _preferredApp = record.ProcessName.ToLowerInvariant();
        Activity_Click(sender, new RoutedEventArgs());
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
