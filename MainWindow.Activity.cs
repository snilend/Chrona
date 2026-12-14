using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using ScreenTimeTracker.Services;
using System.Globalization;
using Microsoft.UI.Xaml.Media;
using ScreenTimeTracker.Helpers;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    public sealed record Band(string Label, string Duration, double Percent, string Detail, Brush Color);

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
        if (_disposed || _resetInProgress || _activityClosed != null) return;
        var closed = new TaskCompletionSource();
        _activityClosed = closed;
        string? preferred = _preferredApp;
        _preferredApp = null;
        var period = new ComboBox { ItemsSource = new[] { "Day", "Week", "Month", "Year", "All time" }, SelectedIndex = 0 };
        var date = new CalendarDatePicker { Date = new DateTimeOffset(_viewModel.SelectedDate), MaxDate = DateTimeOffset.Now };
        var app = new ComboBox { Header = "Application", IsTextSearchEnabled = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        var metric = new ComboBox { ItemsSource = new[] { "Runtime", "Foreground", "Non-idle" }, SelectedIndex = 2 };
        AutomationProperties.SetName(period, "Period");
        AutomationProperties.SetName(metric, "Timeline metric");
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 16 };
        var metricCards = new Grid { ColumnSpacing = 12 };
        var metricValues = new TextBlock[3];
        uint[] colors = [0xFF7057D0, 0xFF087F8B, 0xFFC04976];
        string[] captions = ["Runtime", "Foreground", "Non-idle"];
        for (int i = 0; i < 3; i++)
        {
            metricCards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var value = new TextBlock { Text = "–", FontSize = 26, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), TextWrapping = TextWrapping.Wrap };
            metricValues[i] = value;
            var tile = new Border { Background = ChronaPalette.Brush(colors[i]), Padding = new Thickness(16), CornerRadius = new CornerRadius(19),
                Child = new StackPanel { Spacing = 7, Children = { new TextBlock { Text = captions[i], Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }, value } } };
            Grid.SetColumn(tile, i);
            metricCards.Children.Add(tile);
        }
        var graph = new LiveChartsCore.SkiaSharpView.WinUI.CartesianChart { Height = 208, AnimationsSpeed = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled ? TimeSpan.FromMilliseconds(350) : TimeSpan.Zero };

        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var timeline = new ListView
        {
            MaxHeight = 300, ItemTemplate = (DataTemplate)DashboardRoot.Resources["ActivityBand"],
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
        var heading = new TextBlock { Text = "Activity explorer", FontSize = 34, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var intro = new TextBlock { Text = "Understand when and how you use each app.", Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel
        {
            Spacing = 16, Margin = new Thickness(24, 4, 24, 24), Children =
            {
                heading, intro,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { period, date } },
                app, metricCards, summary,
                new TextBlock { Text = "Activity timeline", FontSize = 23, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                metric, graph, timeline, detail,
                new TextBlock { Text = "Runtime includes background processes. Non-idle counts foreground time within five minutes of input.", FontSize = 12, TextWrapping = TextWrapping.Wrap },
                new Expander { Header = "Privacy & data", Content = privacy, HorizontalAlignment = HorizontalAlignment.Stretch },
                status
            }
        };
        ActivityPage.Children.Clear();
        ActivityPage.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled });
        ActivityPage.Visibility = Visibility.Visible;
        DatePickerButton.Visibility = Visibility.Collapsed;
        OverviewNav.ClearValue(Control.BackgroundProperty);
        OverviewNav.ClearValue(Control.ForegroundProperty);
        ActivityNav.Background = ChronaPalette.Brush(0xFF7460EB);
        ActivityNav.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
        AnimateEntrance(panel);
        int version = 0;
        bool changing = false, remove = false;
        string from = "", to = "";
        List<ActivityRow> totals = [], hourly = [];

        void Draw()
        {
            int m = metric.SelectedIndex;
            if (m < 0 || app.SelectedIndex < 0 || app.SelectedIndex >= totals.Count) return;
            var row = totals[app.SelectedIndex];
            metricValues[0].Text = ElapsedLabel(row.Runtime);
            metricValues[1].Text = ElapsedLabel(row.Foreground);
            metricValues[2].Text = ElapsedLabel(row.Active);
            summary.Text = $"Background  {ElapsedLabel(row.Runtime-row.Foreground)}";
            string Label(ActivityRow r) => period.SelectedIndex switch
            {
                0 => $"{r.Hour:00}:00  UTC{r.Offset / 60.0:+0.##;-0.##;0}",
                1 or 2 => r.Day,
                3 => r.Day[..7],
                _ => r.Day[..4]
            };
            var points = hourly.GroupBy(Label).Select(g =>
                (g.Key, Values: new[] { g.Sum(r => r.Runtime), g.Sum(r => r.Foreground), g.Sum(r => r.Active) })).ToArray();
            long peak = Math.Max(1L, points.Select(p => p.Values[m]).DefaultIfEmpty().Max());
            timeline.ItemsSource = points.Select(p => new Band(p.Key, ElapsedLabel(p.Values[m]),
                100d * p.Values[m] / peak, $"{p.Key}   ·   Runtime {ElapsedLabel(p.Values[0])}   ·   Foreground {ElapsedLabel(p.Values[1])}   ·   Non-idle {ElapsedLabel(p.Values[2])}", ChronaPalette.Brush(colors[m]))).ToArray();
            var ink = DashboardRoot.ActualTheme == ElementTheme.Dark ? new SKColor(208,210,230) : new SKColor(91,94,120);
            var selected = colors[m];
            var chartColor = new SKColor((byte)(selected >> 16), (byte)(selected >> 8), (byte)selected);
            graph.Series = [new ColumnSeries<double> { Values = points.Select(p => p.Values[m] / 3600000d).ToArray(),
                Name = captions[m], Fill = new SolidColorPaint(chartColor), Stroke = null, Rx = 6, Ry = 6, MaxBarWidth = 38 }];
            graph.XAxes = [new Axis { Labels = points.Select(p => p.Key.Split(' ')[0]).ToArray(), TextSize = 11, LabelsPaint = new SolidColorPaint(ink), MinStep = Math.Max(1, points.Length / 7), SeparatorsPaint = null }];
            graph.YAxes = [new Axis { MinLimit = 0, LabelsPaint = new SolidColorPaint(ink), TextSize = 11, Labeler = h => $"{h:0.#}h" }];
            detail.Text = "Select a time period to compare all three metrics.";
        }

        async Task Load(bool range)
        {
            int request = ++version;
            try
            {
                if (range)
                {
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
                    var previous = (app.SelectedItem as string) ?? preferred;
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
                }
                timeline.ItemsSource = null;
                graph.Series = Array.Empty<ISeries>();
                foreach (var value in metricValues) value.Text = "–";
                detail.Text = "";
                summary.Text = "No activity recorded in this period.";
                if (app.SelectedItem is not string selected) return;
                var rows = await Task.Run(() => _databaseService.Activity(from, to, selected));
                if (request != version) return;
                hourly = rows;
                Draw();
            }
            catch (Exception ex)
            {
                App.LogException("Reading activity failed", ex);
                status.Text = "Couldn’t load activity. Reopen to retry.";
            }
        }

        timeline.SelectionChanged += (_, _) => { if (timeline.SelectedItem is Band band) detail.Text = band.Detail; };
        period.SelectionChanged += async (_, _) => await Load(true);
        date.DateChanged += async (_, _) => await Load(true);
        app.SelectionChanged += async (_, _) => { if (!changing) await Load(false); };
        metric.SelectionChanged += (_, _) => Draw();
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
        delete.Click += (_, _) => { remove = true; closed.TrySetResult(); };
        try
        {
            keep.SelectedIndex = Array.IndexOf(limits, await Task.Run(() =>
            {
                _activity.Checkpoint();
                return _databaseService.Retention();
            }));
            if (_activity.Delayed || _activity.Incomplete) status.Text = "Some activity may be missing or waiting to save.";
            await Load(true);
            if (!_disposed) await closed.Task;
            ++version;
            if (remove) OnResetDataRequested(this, EventArgs.Empty);
        }
        catch (Exception ex) { App.LogException("Opening activity failed", ex); }
        finally
        {
            ++version;
            _activityClosed = null;
            ActivityPage.Visibility = Visibility.Collapsed;
            ActivityPage.Children.Clear();
            ActivityNav.ClearValue(Control.BackgroundProperty);
            ActivityNav.ClearValue(Control.ForegroundProperty);
            OverviewNav.Background = ChronaPalette.Brush(0xFF7460EB);
            OverviewNav.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
            DatePickerButton.Visibility = Visibility.Visible;
        }
    }
}
