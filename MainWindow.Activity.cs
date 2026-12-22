using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using ScreenTimeTracker.Services;
using ScreenTimeTracker.Models;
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

    private static Grid MetricRow(string caption, TextBlock value)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = caption, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        return row;
    }

    private static async Task ResolveIdentityIconAsync(string process, Image target, FontIcon fallback)
    {
        try
        {
            var icon = await IconLoader.Instance.GetIconAsync(new AppUsageRecord { ProcessName = process });
            if (icon != null) { target.Source = icon; fallback.Visibility = Visibility.Collapsed; }
        }
        catch (Exception ex) { App.LogException("Loading activity app icon failed", ex); }
    }

    private Button? _openPage;
    private Action? _nextPage;

    private void SwitchPage(Action open)
    {
        _nextPage = open;
        _activityClosed?.TrySetResult();
    }

    private void SelectNav(Button selected)
    {
        foreach (var button in new[] { OverviewNav, ActivityNav, DataNav, UpdatesNav })
        {
            if (button == selected)
            {
                button.Background = ChronaPalette.Brush(0xFF7460EB);
                button.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
            }
            else
            {
                button.ClearValue(Control.BackgroundProperty);
                button.ClearValue(Control.ForegroundProperty);
            }
        }
    }

    private void ShowPage(Button nav, StackPanel panel)
    {
        _openPage = nav;
        ActivityPage.Children.Clear();
        ActivityPage.Children.Add(new ScrollViewer { Content = new Grid { Children = { panel } }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        ActivityPage.Visibility = Visibility.Visible;
        // Keep keyboard focus off the dashboard hidden underneath.
        HistoryDashboard.IsEnabled = false;
        SelectNav(nav);
        AnimateEntrance(panel);
    }

    private void ClosePage()
    {
        _openPage = null;
        _activityClosed = null;
        ActivityPage.Visibility = Visibility.Collapsed;
        ActivityPage.Children.Clear();
        HistoryDashboard.IsEnabled = true;
        SelectNav(OverviewNav);
        var next = _nextPage;
        _nextPage = null;
        if (_disposed) return;
        if (next != null) next();
        else AnimateEntrance(OverviewContent);
    }

    private async void Activity_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || _resetInProgress || _openPage == ActivityNav) return;
        if (_activityClosed != null) { SwitchPage(() => Activity_Click(sender, args)); return; }
        var closed = new TaskCompletionSource();
        _activityClosed = closed;
        string? preferred = _preferredApp;
        _preferredApp = null;
        DateTime anchorDate = _viewModel.SelectedDate;
        DateTime? customEnd = _preferredEnd ?? _viewModel.SelectedEndDate;
        _preferredEnd = null;
        var period = new InAppChoice(this, "Period", ["Day", "Week", "Month", "Year", "All time", "Selected range"], customEnd.HasValue ? 5 : 0);
        var date = new Button { Content = DatePickerPopup.FormatPeriod(anchorDate, customEnd), CornerRadius = new CornerRadius(12), Padding = new Thickness(12,8,12,8) };
        AutomationProperties.SetName(date, "Choose date in Chrona");
        var app = new InAppChoice(this, "Application", search: true);
        var metric = new InAppChoice(this, "Timeline metric", ["Runtime", "Foreground", "Non-idle"], 2);
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 16 };
        var metricCards = new StackPanel { Spacing = 8 };
        var metricValues = new TextBlock[3];
        uint[] colors = [0xFF7057D0, 0xFF087F8B, 0xFFC04976];
        string[] captions = ["Runtime", "Foreground", "Non-idle"];
        for (int i = 0; i < 3; i++)
        {
            var value = new TextBlock { Text = "–", FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), TextWrapping = TextWrapping.Wrap };
            metricValues[i] = value;
            var tile = new Button { Background = ChronaPalette.Brush(colors[i]), Padding = new Thickness(16, 8, 16, 8), CornerRadius = new CornerRadius(16),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, BorderThickness = new Thickness(0),
                Content = MetricRow(captions[i], value) };
            int pick = i;
            tile.Click += (_, _) => metric.SelectedIndex = pick;
            AttachMotion(tile, 1.025, .97);
            AutomationProperties.SetName(tile, $"Show {captions[i]} graph");
            AutomationProperties.SetAutomationId(tile, $"ActivityMetric{i}");
            metricCards.Children.Add(tile);
        }
        var graph = new LiveChartsCore.SkiaSharpView.WinUI.CartesianChart { Height = 300, AnimationsSpeed = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled ? TimeSpan.FromMilliseconds(350) : TimeSpan.Zero };

        var viewport = new TimelineViewport(graph, "ActivityTimeline");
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
        var keep = new InAppChoice(this, "Keep history for", ["Forever", "7 days", "30 days", "90 days", "365 days"]);
        int[] limits = [0, 7, 30, 90, 365];
        var apply = new Button { Content = "Apply", IsEnabled = false };
        var export = new Button { Content = "Export JSON" };
        var delete = new Button { Content = "Delete all data…" };
        var exit = new Button { Content = "Quit Chrona" };
        exit.Click += (_, _) => TrayIcon_ExitClicked(this, EventArgs.Empty);
        var privacy = new StackPanel
        {
            Spacing = 8, Children =
            {
                new TextBlock { Text = "Keep history for" },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { keep.View, apply } },
                new TextBlock { Text = "Applying a limit permanently deletes older history. Exports are separate local files.", TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { export, delete, exit } }
            }
        };
        var heading = new TextBlock { Text = "Activity explorer", FontSize = 34, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var intro = new TextBlock { Text = "Understand when and how you use each app.", Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
        var graphPanel = new StackPanel { Spacing = 10, Padding = new Thickness(16), Children =
            {
                new TextBlock { Text = "Activity timeline", FontSize = 23, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { metric.View } },
                graph, viewport.View, detail
            } };
        var intervalsPanel = new StackPanel { Padding = new Thickness(16), Spacing = 10, Children =
            {
                new TextBlock { Text = "Recorded intervals", FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                timeline
            } };
        var surface = DashboardRoot.ActualTheme == ElementTheme.Dark ? 0xFF202131u : 0xFFFFFFFFu;
        var graphCard = new Border { CornerRadius = new CornerRadius(22), Background = ChronaPalette.Brush(surface), Child = graphPanel };
        var intervalCard = new Border { CornerRadius = new CornerRadius(22), Background = ChronaPalette.Brush(surface), Child = intervalsPanel };
        graph.Height = Math.Clamp(DashboardRoot.ActualHeight * .32, 240, 360);
        var rename = Soft("Rename app");
        rename.IsEnabled = false;
        var panel = new StackPanel
        {
            Spacing = 14, Margin = new Thickness(24, 4, 24, 24), MaxWidth = 720, Children =
            {
                heading, intro,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { period.View, date } },
                app.View, rename, metricCards, summary, graphCard, intervalCard,
                new TextBlock { Text = "Runtime includes background processes. Non-idle counts foreground time within five minutes of input.", FontSize = 12, TextWrapping = TextWrapping.Wrap },
                new Expander { Header = "Privacy & data", Content = privacy, HorizontalAlignment = HorizontalAlignment.Stretch },
                status
            }
        };
        ShowPage(ActivityNav, panel);
        int version = 0;
        bool changing = false, remove = false;
        string from = "", to = "";
        List<ActivityRow> totals = [], hourly = [];
        app.View.MinHeight = 96;
        app.View.Padding = new Thickness(16);
        app.View.CornerRadius = new CornerRadius(22);
        var identityGradient = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        bool dark = DashboardRoot.ActualTheme == ElementTheme.Dark;
        identityGradient.GradientStops.Add(new GradientStop { Offset = 0, Color = ChronaPalette.Brush(dark ? 0xFF373358u : 0xFFEDE8FFu).Color });
        identityGradient.GradientStops.Add(new GradientStop { Offset = 1, Color = ChronaPalette.Brush(dark ? 0xFF253B4Cu : 0xFFE2F4F6u).Color });
        app.View.Background = identityGradient;
        app.CreateSelectedContent = index =>
        {
            var icon = new Grid { Width = 64, Height = 64, CornerRadius = new CornerRadius(18), Background = ChronaPalette.Brush(0x557761DC) };
            var placeholder = new FontIcon { Glyph = "\uECAA", FontSize = 28, Opacity = .75 };
            var image = new Image { Width = 48, Height = 48, Stretch = Stretch.Uniform };
            icon.Children.Add(placeholder); icon.Children.Add(image);
            var labels = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = {
                new TextBlock { Text = index >= 0 ? app.SelectedLabel : "Choose an application", FontSize = 23,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = index >= 0 ? "App details · Change app" : "Select an app to explore its activity", FontSize = 12, Opacity = .7, TextTrimming = TextTrimming.CharacterEllipsis }
            }};
            var identity = new Grid { ColumnSpacing = 14 };
            identity.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            identity.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            identity.Children.Add(icon); Grid.SetColumn(labels, 1); identity.Children.Add(labels);
            if (index >= 0 && index < totals.Count) _ = ResolveIdentityIconAsync(totals[index].App, image, placeholder);
            return identity;
        };

        void Draw()
        {
            int m = metric.SelectedIndex;
            if (m < 0) return;
            bool hasApp = app.SelectedIndex >= 0 && app.SelectedIndex < totals.Count;
            rename.IsEnabled = hasApp;
            var row = hasApp ? totals[app.SelectedIndex] : default;
            metricValues[0].Text = hasApp ? ElapsedLabel(row.Runtime) : "—";
            metricValues[1].Text = hasApp ? ElapsedLabel(row.Foreground) : "—";
            metricValues[2].Text = hasApp ? ElapsedLabel(row.Active) : "—";
            summary.Text = hasApp ? $"Background  {ElapsedLabel(row.Runtime-row.Foreground)}" : "No activity recorded in this period.";
            string Label(ActivityRow r) => period.SelectedIndex switch
            {
                1 or 2 or 5 => r.Day,
                3 => r.Day[..7],
                _ => r.Day[..4]
            };
            bool day = period.SelectedIndex == 0;
            var points = day ? ActivityDayTimeline.Build(hourly) : hourly.GroupBy(Label).Select(g =>
                (g.Key, Values: new[] { g.Sum(r => r.Runtime), g.Sum(r => r.Foreground), g.Sum(r => r.Active) })).ToArray();
            long peak = Math.Max(1L, points.Select(p => p.Values[m]).DefaultIfEmpty().Max());
            timeline.ItemsSource = points.Select(p => new Band(p.Key, ElapsedLabel(p.Values[m]),
                100d * p.Values[m] / peak, $"{p.Key}   ·   Runtime {ElapsedLabel(p.Values[0])}   ·   Foreground {ElapsedLabel(p.Values[1])}   ·   Non-idle {ElapsedLabel(p.Values[2])}", ChronaPalette.Brush(colors[m]))).ToArray();
            var ink = DashboardRoot.ActualTheme == ElementTheme.Dark ? new SKColor(208,210,230) : new SKColor(91,94,120);
            var selected = colors[m];
            var chartColor = new SKColor((byte)(selected >> 16), (byte)(selected >> 8), (byte)selected);
            var values = points.Select(p => p.Values[m] / 3600000d).ToArray();
            if (graph.Series?.FirstOrDefault() is ColumnSeries<double> bars)
            {
                bars.Values = values;
                bars.Name = captions[m];
                bars.Fill = new SolidColorPaint(chartColor);
            }
            else graph.Series = [new ColumnSeries<double> { Values = values, Name = captions[m], Fill = new SolidColorPaint(chartColor), Stroke = null, Rx = 6, Ry = 6, MaxBarWidth = 38 }];
            graph.XAxes = [new Axis { Labels = points.Select(p => p.Key).ToArray(), TextSize = 11, LabelsPaint = new SolidColorPaint(ink), MinStep = Math.Max(1, points.Length / 7), SeparatorsPaint = null }];
            graph.YAxes = [new Axis { MinLimit = 0, LabelsPaint = new SolidColorPaint(ink), TextSize = 11, Labeler = h => $"{h:0.#}h" }];
            viewport.Configure(day);
            detail.Text = hasApp && hourly.Count > 0 ? "Select a bar or hour to compare metrics." : "No recorded intervals for this app and period.";
        }

        async Task Load(bool range)
        {
            int request = ++version;
            try
            {
                if (range)
                {
                    var anchor = anchorDate;
                    date.IsEnabled = period.SelectedIndex != 4;
                    var first = period.SelectedIndex switch
                    {
                        1 => anchor.AddDays(-(((int)anchor.DayOfWeek + 6) % 7)),
                        2 => new DateTime(anchor.Year, anchor.Month, 1),
                        3 => new DateTime(anchor.Year, 1, 1),
                        4 => DateTime.MinValue,
                        5 => anchorDate,
                        _ => anchor
                    };
                    var last = period.SelectedIndex switch
                    {
                        1 => first.AddDays(6),
                        2 => first.AddMonths(1).AddDays(-1),
                        3 => first.AddYears(1).AddDays(-1),
                        4 => DateTime.MaxValue,
                        5 => customEnd ?? anchorDate,
                        _ => first
                    };
                    string start = ActivityBatch.Day(first), end = ActivityBatch.Day(last);
                    var previous = app.SelectedIndex >= 0 && app.SelectedIndex < totals.Count ? totals[app.SelectedIndex].App : preferred;
                    app.IsEnabled = false;
                    var (records, names) = await Task.Run(() =>
                    {
                        var data = _databaseService.Activity(start, end, totals: true);
                        return (data, _databaseService.ActivityDisplayNames(data.Select(r => r.App)));
                    });
                    if (request != version) return;
                    from = start;
                    to = end;
                    totals = records;
                    changing = true;
                    app.ItemsSource = totals.Select(r => AppNames.Get(r.App) ?? names.GetValueOrDefault(r.App) ?? r.App).ToArray();
                    app.SelectedIndex = totals.Count == 0 ? -1 : Math.Max(0, totals.FindIndex(r => string.Equals(r.App, previous, StringComparison.OrdinalIgnoreCase)));
                    preferred = null;
                    changing = false;
                    app.IsEnabled = totals.Count > 0;
                }
                if (app.SelectedIndex < 0 || app.SelectedIndex >= totals.Count)
                {
                    hourly = [];
                    Draw();
                    return;
                }
                var selected = totals[app.SelectedIndex].App;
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

        rename.Click += async (_, _) =>
        {
            if (app.SelectedIndex < 0 || app.SelectedIndex >= totals.Count) return;
            if (await RenameAppAsync(totals[app.SelectedIndex].App, app.SelectedLabel)) await Load(true);
        };
        timeline.SelectionChanged += (_, _) => { if (timeline.SelectedItem is Band band) detail.Text = band.Detail; };
        period.SelectionChanged += async (_, _) => await Load(true);
        date.Click += async (_, _) =>
        {
            var dates = await ChooseChronaDateAsync(anchorDate, customEnd, true);
            if (dates is not { } selection) return;
            anchorDate = selection.Start; customEnd = selection.End;
            date.Content = DatePickerPopup.FormatPeriod(anchorDate, customEnd);
            int desired = customEnd.HasValue ? 5 : period.SelectedIndex == 5 ? 0 : period.SelectedIndex;
            if (period.SelectedIndex != desired) period.SelectedIndex = desired; else await Load(true);
        };
        graph.DataPointerDown += (_, points) =>
        {
            var hit = points.FirstOrDefault();
            if (hit == null || timeline.ItemsSource is not Band[] bands) return;
            int index = hit.Index;
            if (index < 0 || index >= bands.Length) return;
            timeline.SelectedIndex = index;
            detail.Text = bands[index].Detail;
            AnimateEntrance(detail);
        };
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
            ClosePage();
        }
    }
}
