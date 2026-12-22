using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using ScreenTimeTracker.Services;
using ScreenTimeTracker.Models;
using System.Globalization;
using Microsoft.UI.Xaml.Media;
using ScreenTimeTracker.Helpers;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    public sealed record Band(string Label, string Running, string Front, string Active, string Detail);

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

    private static StackPanel MetricStack(string caption, TextBlock value) => new() { Spacing = 2, Children =
        { new TextBlock { Text = caption, FontSize = 12, Opacity = .65 }, value } };

    private static async Task ResolveIdentityIconAsync(AppUsageRecord record, Image target, FontIcon fallback)
    {
        try
        {
            var icon = await IconLoader.Instance.GetIconAsync(record);
            if (icon != null) { target.Source = icon; fallback.Visibility = Visibility.Collapsed; }
        }
        catch (Exception ex) { App.LogException("Loading activity app icon failed", ex); }
    }

    private static string DisplayLabel(string app, Dictionary<string, string> names) =>
        AppNames.Get(app) ?? names.GetValueOrDefault(app) ??
        (app.Length > 0 ? char.ToUpper(app[0], CultureInfo.CurrentCulture) + app[1..] : app);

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
                button.Background = ChronaPalette.Brush(DashboardRoot.ActualTheme == ElementTheme.Dark ? 0xFF3A3A3Cu : 0xFFE9E9ECu);
                button.Foreground = ChronaPalette.Brush(ChronaPalette.Accent(DashboardRoot.ActualTheme == ElementTheme.Dark));
            }
            else
            {
                button.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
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
        var metricCards = new StackPanel { Spacing = 10 };
        var metricValues = new TextBlock[3];
        var metricTiles = new Button[3];
        bool dark = DashboardRoot.ActualTheme == ElementTheme.Dark;
        uint accent = ChronaPalette.Accent(dark);
        uint surface = dark ? 0xFF2C2C2Eu : 0xFFFFFFFFu;
        var hairline = ChronaPalette.Brush(dark ? 0xFF38383Au : 0xFFE5E5EAu);
        string[] captions = ["Runtime", "Foreground", "Non-idle"];
        for (int i = 0; i < 3; i++)
        {
            var value = new TextBlock { Text = "–", FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            metricValues[i] = value;
            var tile = new Button { Background = ChronaPalette.Brush(surface), Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(14),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, BorderThickness = new Thickness(1.5),
                BorderBrush = hairline, Content = MetricStack(captions[i], value) };
            int pick = i;
            tile.Click += (_, _) => metric.SelectedIndex = pick;
            AutomationProperties.SetName(tile, $"Show {captions[i]} graph");
            AutomationProperties.SetAutomationId(tile, $"ActivityMetric{i}");
            metricTiles[i] = tile;
            metricCards.Children.Add(tile);
        }
        var graph = new BarChart();
        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var timeline = new ListView
        {
            MaxHeight = 320, ItemTemplate = (DataTemplate)DashboardRoot.Resources["ActivityBand"],
            SelectionMode = ListViewSelectionMode.None
        };
        var itemStyle = new Style(typeof(ListViewItem));
        itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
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
        var heading = new TextBlock { Text = "Activity", FontSize = 28, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var graphPanel = new StackPanel { Spacing = 10, Padding = new Thickness(16), Children =
            {
                new TextBlock { Text = "Activity timeline", FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                graph, detail
            } };
        // A table: each row says how long the app ran, was in front and was used.
        var intervalsTitle = new TextBlock { FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var columns = new Grid { ColumnSpacing = 12, Padding = new Thickness(12, 0, 12, 0) };
        string[] headers = ["Time", "Running", "In front", "Active"];
        for (int i = 0; i < headers.Length; i++)
        {
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var header = new TextBlock { Text = headers[i], FontSize = 12, Opacity = .65,
                HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right };
            Grid.SetColumn(header, i);
            columns.Children.Add(header);
        }
        var intervalsPanel = new StackPanel { Padding = new Thickness(16), Spacing = 10, Children = { intervalsTitle, columns, timeline } };
        var ring = new Canvas { Width = 200, Height = 200 };
        var ringShare = new TextBlock { FontSize = 36, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        var activeLine = new TextBlock { FontSize = 14 };
        var inactiveLine = new TextBlock { FontSize = 14 };
        const uint inactiveColor = 0xFF8E8E93;
        StackPanel Key(uint color, TextBlock text) => new() { Orientation = Orientation.Horizontal, Spacing = 8, Children =
            { new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 9, Height = 9, Fill = ChronaPalette.Brush(color), VerticalAlignment = VerticalAlignment.Center }, text } };
        var ringLayout = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children =
            {
                new Viewbox { Width = 140, Height = 140, Child = new Grid { Width = 200, Height = 200, Children = { ring,
                    new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { ringShare,
                        new TextBlock { Text = "active", FontSize = 17, Opacity = .65, HorizontalAlignment = HorizontalAlignment.Center } } } } } },
                new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children =
                    { new TextBlock { Text = "Runtime", FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }, Key(accent, activeLine), Key(inactiveColor, inactiveLine) } }
            } };
        Border Card(UIElement child) => new() { CornerRadius = new CornerRadius(14), Background = ChronaPalette.Brush(surface),
            BorderBrush = hairline, BorderThickness = new Thickness(1), Child = child };
        var graphCard = Card(graphPanel);
        var ringCard = Card(ringLayout);
        var split = new Grid { ColumnSpacing = 14 };
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        Grid.SetColumn(metricCards, 1);
        split.Children.Add(ringCard);
        split.Children.Add(metricCards);
        var intervalCard = Card(intervalsPanel);
        var rename = Soft("Rename app");
        rename.IsEnabled = false;
        rename.VerticalAlignment = VerticalAlignment.Center;
        var identity = new Grid { ColumnSpacing = 10 };
        identity.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        identity.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(rename, 1);
        identity.Children.Add(app.View);
        identity.Children.Add(rename);
        var panel = new StackPanel
        {
            Spacing = 14, Margin = new Thickness(20, 0, 24, 24), MaxWidth = 1600, Children =
            {
                heading,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { period.View, date } },
                identity, split, summary, graphCard, intervalCard,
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
        app.View.Padding = new Thickness(14);
        app.View.CornerRadius = new CornerRadius(14);
        app.View.Background = ChronaPalette.Brush(surface);
        app.View.BorderBrush = hairline;
        app.CreateSelectedContent = index =>
        {
            var icon = index >= 0 && index < totals.Count ? AppIconElement(totals[index].App, 44)
                : new Grid { Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Background = ChronaPalette.Brush(0x33888888) };
            var labels = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = {
                new TextBlock { Text = index >= 0 ? app.SelectedLabel : "Choose an application", FontSize = 17,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = index >= 0 ? "App details · Change app" : "Select an app to explore its activity", FontSize = 12, Opacity = .7, TextTrimming = TextTrimming.CharacterEllipsis }
            }};
            var chosen = new Grid { ColumnSpacing = 14 };
            chosen.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            chosen.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            chosen.Children.Add(icon); Grid.SetColumn(labels, 1); chosen.Children.Add(labels);
            return chosen;
        };

        Band[] allBands = [];

        void Draw()
        {
            int m = metric.SelectedIndex;
            if (m < 0) return;
            bool hasApp = app.SelectedIndex >= 0 && app.SelectedIndex < totals.Count;
            rename.IsEnabled = hasApp;
            for (int i = 0; i < 3; i++) metricTiles[i].BorderBrush = i == m ? ChronaPalette.Brush(accent) : hairline;
            var row = hasApp ? totals[app.SelectedIndex] : default;
            metricValues[0].Text = hasApp ? ElapsedLabel(row.Runtime) : "—";
            metricValues[1].Text = hasApp ? ElapsedLabel(row.Foreground) : "—";
            metricValues[2].Text = hasApp ? ElapsedLabel(row.Active) : "—";
            summary.Text = "No activity recorded in this period.";
            summary.Visibility = hasApp ? Visibility.Collapsed : Visibility.Visible;
            ring.Children.Clear();
            long running = hasApp ? row.Runtime : 0;
            long active = Math.Clamp(hasApp ? row.Active : 0, 0, running);
            double activeShare = running > 0 ? (double)active / running : 0;
            ringShare.Text = running > 0 ? $"{100 * activeShare:0}%" : "—";
            activeLine.Text = running > 0 ? $"Active  {ElapsedLabel(active)}" : "Active  —";
            inactiveLine.Text = running > 0 ? $"Inactive  {ElapsedLabel(running - active)}" : "Inactive  —";
            if (running > 0)
            {
                // Grey is the whole runtime; the accent arc is the part in use.
                ring.Children.Add(RingArc(-90, 359.9, inactiveColor));
                if (activeShare > 0) ring.Children.Add(RingArc(-90, Math.Min(359.9, 360 * activeShare), accent));
            }
            string Label(ActivityRow r) => period.SelectedIndex switch
            {
                1 or 2 or 5 => r.Day,
                3 => r.Day[..7],
                _ => r.Day[..4]
            };
            bool day = period.SelectedIndex == 0;
            var points = day ? ActivityDayTimeline.Build(hourly) : hourly.GroupBy(Label).Select(g =>
                (g.Key, Values: new[] { g.Sum(r => r.Runtime), g.Sum(r => r.Foreground), g.Sum(r => r.Active) })).ToArray();
            var bands = points.Select(p => new Band(p.Key, ElapsedLabel(p.Values[0]), ElapsedLabel(p.Values[1]), ElapsedLabel(p.Values[2]),
                $"{p.Key}   ·   Runtime {ElapsedLabel(p.Values[0])}   ·   Foreground {ElapsedLabel(p.Values[1])}   ·   Non-idle {ElapsedLabel(p.Values[2])}")).ToArray();
            allBands = bands;
            // Only intervals with something recorded are worth a row.
            var recorded = bands.Where((_, i) => points[i].Values[0] > 0).ToArray();
            timeline.ItemsSource = recorded;
            intervalsTitle.Text = period.SelectedIndex switch { 0 => "By hour", 3 => "By month", 4 => "By year", _ => "By day" };
            intervalCard.Visibility = recorded.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            graph.Show(points.Select((p, i) => new ChartBar(p.Key, p.Key, p.Values[m] / 3600000d)).ToArray(), accent);
            detail.Text = hasApp && hourly.Count > 0 ? "Select a bar to compare metrics." : "No recorded intervals for this app and period.";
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
                    app.ItemsSource = totals.Select(r => DisplayLabel(r.App, names)).ToArray();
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
        graph.Selected += index =>
        {
            if (index < 0 || index >= allBands.Length) return;
            detail.Text = allBands[index].Detail;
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
