using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using ScreenTimeTracker.Services;
using System.Globalization;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    public sealed record Band(string Label, string Duration, double Percent, string Detail);

    private static string ElapsedLabel(long ms)
    {
        var t = TimeSpan.FromMilliseconds(ms);
        return ms switch
        {
            >= 3600000 => $"{(long)t.TotalHours}h {t.Minutes}m",
            >= 60000 => $"{t.Minutes}m {t.Seconds}s",
            > 0 and < 1000 => "<1s",
            _ => $"{t.Seconds}s"
        };
    }

    private async void Activity_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || _resetInProgress) return;
        var period = new ComboBox { ItemsSource = new[] { "Day", "Week", "Month", "Year", "All time" }, SelectedIndex = 1 };
        var date = new CalendarDatePicker { Date = new DateTimeOffset(_viewModel.SelectedDate), MaxDate = DateTimeOffset.Now };
        var app = new ComboBox { Header = "Application", IsTextSearchEnabled = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        var metric = new ComboBox { ItemsSource = new[] { "Runtime", "Foreground", "Non-idle" }, SelectedIndex = 2 };
        AutomationProperties.SetName(period, "Period");
        AutomationProperties.SetName(metric, "Timeline metric");
        var heroCaption = new TextBlock { Text = "Active time", FontSize = 14 };
        var heroValue = new TextBlock { Text = "—", FontSize = 34, TextWrapping = TextWrapping.Wrap };
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var hero = PrismCard(new StackPanel { Spacing = 6, Children = { heroCaption, heroValue, summary } });
        var chart = new PrismChart();
        var plot = PrismCard(chart.View);
        var mostUsed = new StackPanel { Spacing = 3 };
        var ranking = PrismCard(new StackPanel { Spacing = 8, Children =
        {
            new TextBlock { Text = "Most used", FontSize = 17 },
            new TextBlock { Text = "Ranked by active time in the selected period.", FontSize = 12 },
            mostUsed
        }});
        var heroGrid = new Grid { RowSpacing = 10, ColumnSpacing = 10 };
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        heroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        heroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        heroGrid.Children.Add(hero);
        heroGrid.Children.Add(plot);
        Grid.SetRow(plot, 1);
        heroGrid.SizeChanged += (_, e) =>
        {
            bool wide = e.NewSize.Width >= 660;
            if ((Grid.GetColumn(plot) == 1) == wide) return;
            heroGrid.ColumnDefinitions[0].Width = new GridLength(wide ? 215 : 1,
                wide ? GridUnitType.Pixel : GridUnitType.Star);
            heroGrid.ColumnDefinitions[1].Width = new GridLength(wide ? 1 : 0,
                wide ? GridUnitType.Star : GridUnitType.Pixel);
            Grid.SetRow(plot, wide ? 0 : 1);
            Grid.SetColumn(plot, wide ? 1 : 0);
        };
        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var timeline = new ListView
        {
            Height = 178, ItemTemplate = (DataTemplate)DashboardRoot.Resources["ActivityBand"],
            SingleSelectionFollowsFocus = false
        };
        var itemStyle = new Style(typeof(ListViewItem));
        itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        timeline.ItemContainerStyle = itemStyle;
        AutomationProperties.SetName(timeline, "Activity timeline");
        var keep = new ComboBox { ItemsSource = new[] { "Forever", "7 days", "30 days", "90 days", "365 days" } };
        int[] limits = [0, 7, 30, 90, 365];
        AutomationProperties.SetName(keep, "Keep history for");
        var apply = new Button { Content = "Apply", IsEnabled = false };
        var export = new Button { Content = "Export JSON" };
        var delete = new Button { Content = "Delete all data…" };
        var privacy = new StackPanel
        {
            Spacing = 8, Children =
            {
                new TextBlock { Text = "Keep history for" },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { keep, apply } },
                new TextBlock { Text = "Applying a limit permanently deletes older history. Exports are separate local files.", TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { export, delete } }
            }
        };
        var panel = new StackPanel
        {
            Spacing = 12, Width = Math.Clamp(Content.XamlRoot.Size.Width - 92, 250, 848),
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { period, date } },
                app, heroGrid, ranking,
                new Expander { Header = "Time breakdown", HorizontalAlignment = HorizontalAlignment.Stretch,
                    Content = new StackPanel { Spacing = 8, Children =
                    {
                        metric, timeline, detail,
                        new TextBlock { Text = "Runtime includes background processes. Active time counts foreground time within five minutes of input.", FontSize = 12, TextWrapping = TextWrapping.Wrap }
                    }}},
                new Expander { Header = "Privacy & data", Content = privacy, HorizontalAlignment = HorizontalAlignment.Stretch },
                status
            }
        };
        void ApplyPrismTheme() => ColorPrismCards(panel, hero, heroCaption, heroValue, plot, ranking);
        ApplyPrismTheme();
        panel.ActualThemeChanged += (_, _) => ApplyPrismTheme();
        var dialog = new ContentDialog
        {
            Title = "Activity", XamlRoot = Content.XamlRoot, CloseButtonText = "Done",
            Content = new ScrollViewer { Content = panel, MaxHeight = Math.Max(240, Content.XamlRoot.Size.Height - 200) }
        };
        dialog.Resources["ContentDialogMaxWidth"] = panel.Width + 56;
        int version = 0;
        bool changing = false, remove = false;
        string from = "", to = "";
        List<ActivityRow> totals = [], hourly = [];

        void DrawRanking()
        {
            mostUsed.Children.Clear();
            double peak = Math.Max(1L, totals.Take(5).Select(r => r.Active).DefaultIfEmpty().Max());
            foreach (var (row, index) in totals.Take(5).Select((row, index) => (row, index)))
            {
                var content = new Grid { ColumnSpacing = 10 };
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                content.Children.Add(new TextBlock { Text = row.App, MaxLines = 1,
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var bar = new ProgressBar { Maximum = 100, Value = 100d * row.Active / peak,
                    MinWidth = 28, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                AutomationProperties.SetAccessibilityView(bar, AccessibilityView.Raw);
                Grid.SetColumn(bar, 1);
                content.Children.Add(bar);
                var time = new TextBlock { Text = ElapsedLabel(row.Active), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(time, 2);
                content.Children.Add(time);
                var button = new Button
                {
                    Content = content,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                AutomationProperties.SetName(button, $"{row.App}, {ElapsedLabel(row.Active)} active");
                ToolTipService.SetToolTip(button, row.App);
                button.Click += (_, _) => app.SelectedIndex = index;
                mostUsed.Children.Add(button);
            }
            if (mostUsed.Children.Count == 0)
                mostUsed.Children.Add(new TextBlock { Text = "No apps recorded for this period." });
        }

        void DrawTimeline(PrismPoint[] points)
        {
            int m = metric.SelectedIndex;
            if (m < 0) return;
            long Value(PrismPoint p) => m switch { 0 => p.Runtime, 1 => p.Foreground, _ => p.Active };
            long peak = Math.Max(1L, points.Select(Value).DefaultIfEmpty().Max());
            timeline.ItemsSource = points.Select(p => new Band(p.Label, ElapsedLabel(Value(p)),
                100d * Value(p) / peak, $"{p.Label}   ·   Runtime {ElapsedLabel(p.Runtime)}   ·   Foreground {ElapsedLabel(p.Foreground)}   ·   Active time {ElapsedLabel(p.Active)}")).ToArray();
        }

        PrismPoint[] visiblePoints = [];
        string? renderedApp = null;
        void Draw(string selected)
        {
            if (app.SelectedIndex < 0 || app.SelectedIndex >= totals.Count) return;
            var row = totals[app.SelectedIndex];
            heroValue.Text = ElapsedLabel(row.Active);
            summary.Text = $"Runtime   {ElapsedLabel(row.Runtime)}\n" +
                $"Foreground   {ElapsedLabel(row.Foreground)}";
            visiblePoints = ActivityPrism.Group(hourly, period.SelectedIndex);
            chart.SetPoints(ActivityPrism.ChartPoints(visiblePoints, period.SelectedIndex, from, CultureInfo.CurrentCulture));
            renderedApp = selected;
            DrawTimeline(visiblePoints);
            detail.Text = "Select a time period to compare all three metrics.";
        }

        async Task Load(bool range)
        {
            int request = ++version;
            try
            {
                heroValue.Text = "—";
                plot.Opacity = 0;
                plot.IsHitTestVisible = false;
                summary.Text = "Loading activity…";
                visiblePoints = [];
                timeline.ItemsSource = null;
                detail.Text = "";
                if (range)
                {
                    mostUsed.Children.Clear();
                    var anchor = date.Date?.Date ?? DateTime.Today;
                    date.IsEnabled = period.SelectedIndex != 4;
                    var first = period.SelectedIndex switch
                    {
                        1 => anchor.AddDays(-(((int)anchor.DayOfWeek + 6) % 7)),
                        2 => new DateTime(anchor.Year, anchor.Month, 1),
                        3 => new DateTime(anchor.Year, 1, 1),
                        4 => DateTime.MinValue,
                        _ => anchor
                    };
                    var last = period.SelectedIndex switch
                    {
                        1 => first.AddDays(6),
                        2 => first.AddMonths(1).AddDays(-1),
                        3 => first.AddYears(1).AddDays(-1),
                        4 => DateTime.MaxValue,
                        _ => first
                    };
                    string start = ActivityBatch.Day(first), end = ActivityBatch.Day(last);
                    var previous = app.SelectedItem as string;
                    app.IsEnabled = false;
                    var records = await Task.Run(() => _databaseService.Activity(start, end, totals: true));
                    if (request != version) return;
                    from = start;
                    to = end;
                    totals = records;
                    changing = true;
                    app.ItemsSource = totals.Select(r => r.App).ToArray();
                    app.SelectedIndex = totals.Count == 0 ? -1 : Math.Max(0, totals.FindIndex(r => r.App == previous));
                    changing = false;
                    app.IsEnabled = totals.Count > 0;
                    DrawRanking();
                }
                if (app.SelectedItem is not string selected)
                {
                    chart.SetPoints([]);
                    renderedApp = null;
                    summary.Text = "No activity recorded in this period.";
                    plot.Opacity = 1;
                    plot.IsHitTestVisible = true;
                    return;
                }
                var rows = await Task.Run(() => _databaseService.Activity(from, to, selected));
                if (request != version) return;
                hourly = rows;
                Draw(selected);
                plot.Opacity = 1;
                plot.IsHitTestVisible = true;
            }
            catch (Exception ex)
            {
                if (request != version) return;
                chart.SetPoints([]);
                renderedApp = null;
                summary.Text = "No activity to show.";
                plot.Opacity = 1;
                plot.IsHitTestVisible = true;
                App.LogException("Reading activity failed", ex);
                status.Text = "Couldn’t load activity. Reopen to retry.";
            }
        }

        timeline.SelectionChanged += (_, _) => { if (timeline.SelectedItem is Band band) detail.Text = band.Detail; };
        period.SelectionChanged += async (_, _) => await Load(true);
        date.DateChanged += async (_, _) => await Load(true);
        app.SelectionChanged += async (_, _) => { if (!changing) await Load(false); };
        metric.SelectionChanged += (_, _) =>
        {
            if (renderedApp is not null && Equals(app.SelectedItem, renderedApp))
                DrawTimeline(visiblePoints);
        };
        bool confirmPrune = false;
        keep.SelectionChanged += (_, _) =>
        {
            confirmPrune = false;
            apply.Content = "Apply";
            apply.IsEnabled = keep.SelectedIndex >= 0;
        };
        apply.Click += async (_, _) =>
        {
            int days = limits[keep.SelectedIndex];
            if (days > 0 && !confirmPrune)
            {
                confirmPrune = true;
                apply.Content = "Delete older data";
                status.Text = $"Keep only the last {days} days? This cannot be undone.";
                return;
            }
            confirmPrune = false;
            apply.Content = "Apply";
            apply.IsEnabled = keep.IsEnabled = false;
            try
            {
                await Task.Run(() => _activity.ChangeRetention(days));
                status.Text = "Retention saved.";
                await LoadSelectedUsageAsync(_viewModel.SelectedDate, _viewModel.SelectedEndDate);
                await Load(true);
            }
            catch (Exception ex) { App.LogException("Retention failed", ex); status.Text = "Retention could not be saved."; }
            finally { keep.IsEnabled = apply.IsEnabled = true; }
        };
        export.Click += async (_, _) =>
        {
            export.IsEnabled = false;
            try
            {
                status.Text = "Saved to " + await Task.Run(() =>
                {
                    _activity.Checkpoint();
                    if (_activity.Delayed) throw new IOException("Activity is waiting to save.");
                    return _databaseService.ExportActivity();
                });
                status.IsTextSelectionEnabled = true;
            }
            catch (Exception ex) { App.LogException("Export failed", ex); status.Text = "Couldn’t export history."; }
            finally { export.IsEnabled = true; }
        };
        delete.Click += (_, _) => { remove = true; dialog.Hide(); };
        try
        {
            keep.SelectedIndex = Array.IndexOf(limits, await Task.Run(() =>
            {
                _activity.Checkpoint();
                return _databaseService.Retention();
            }));
            if (_activity.Delayed || _activity.Incomplete) status.Text = "Some activity may be missing or waiting to save.";
            await Load(true);
            if (!_disposed) await dialog.ShowAsync();
            ++version;
            if (remove) OnResetDataRequested(this, EventArgs.Empty);
        }
        catch (Exception ex) { App.LogException("Opening activity failed", ex); }
    }
}
