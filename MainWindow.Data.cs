// Apps and data: rename applications, clear history and choose where it is kept.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ScreenTimeTracker.Helpers;
using ScreenTimeTracker.Models;
using ScreenTimeTracker.Services;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    private bool _restartAfterExit;

    private static string SizeLabel(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.#} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.#} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes} B"
    };

    private Border PageCard(params UIElement[] children)
    {
        var stack = new StackPanel { Spacing = 10 };
        foreach (var child in children) stack.Children.Add(child);
        bool dark = DashboardRoot.ActualTheme == ElementTheme.Dark;
        return new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(18), Child = stack,
            BorderThickness = new Thickness(1), BorderBrush = ChronaPalette.Brush(dark ? 0xFF38383Au : 0xFFE5E5EAu),
            Background = ChronaPalette.Brush(dark ? 0xFF2C2C2Eu : 0xFFFFFFFFu) };
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private static TextBlock Note(string text = "") => new() { Text = text, FontSize = 13, Opacity = .75, TextWrapping = TextWrapping.Wrap };
    private static Button Soft(string text) => new() { Content = text, CornerRadius = new CornerRadius(8) };

    private async Task<bool> RenameAppAsync(string process, string current)
    {
        var box = new TextBox { Text = current, MaxLength = AppNames.MaximumLength, PlaceholderText = "Original name" };
        AutomationProperties.SetName(box, "Application name");
        box.SelectAll();
        var content = new StackPanel { Spacing = 10, MinWidth = 280, Children =
            { Note($"Executable: {process}. Leave the field empty to restore the original name."), box } };
        if (!await ShowSheetAsync("Rename app", content, primary: SheetPrimary("Save"))) return false;
        try
        {
            if (box.Text.Trim() == current) return false;
            AppNames.Set(process, box.Text);
        }
        catch (Exception ex)
        {
            App.LogException("Renaming an app failed", ex);
            await ShowDialogAsync("Rename failed", "Chrona couldn't save the new name.");
            return false;
        }
        await ReloadUsageAsync();
        return true;
    }

    private async Task ReloadUsageAsync()
    {
        _viewModel.Records.Clear();
        _viewModel.RankedApps.Clear();
        await LoadSelectedUsageAsync(_viewModel.SelectedDate, _viewModel.SelectedEndDate);
    }

    // Stops collection and flushes both writers first, so nothing queued can
    // bring deleted history back.
    private async Task<bool> DeleteHistoryAsync(string? app, DateTime from, DateTime through)
    {
        if (_disposed || _resetInProgress || (_trackingPauseReasons & TrackingPauseReason.Exiting) != 0) return false;
        _resetInProgress = true;
        try
        {
            try
            {
                SetTrackingPauseReason(TrackingPauseReason.Resetting, true);
                await Task.Run(_activity.Checkpoint);
                if (!await _sliceWriter.WaitForDrainAsync() || _activity.Delayed) return false;
                await Task.Run(() => _databaseService.DeleteData(app, from, through));
            }
            finally { SetTrackingPauseReason(TrackingPauseReason.Resetting, false); }
            await ReloadUsageAsync();
            return true;
        }
        catch (Exception ex)
        {
            App.LogException("Deleting selected history failed", ex);
            return false;
        }
        finally { _resetInProgress = false; }
    }

    private async void Data_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || _resetInProgress) return;
        if (_openPage == DataNav) return;
        if (_activityClosed != null) { SwitchPage(() => Data_Click(sender, args)); return; }
        var closed = new TaskCompletionSource();
        _activityClosed = closed;
        int version = 0;

        var today = DateTime.Today;
        DateTime from = DateTime.MinValue, through = DateTime.MaxValue;
        var period = new InAppChoice(this, "Period", ["All time", "Today", "Last 7 days", "Older than 30 days", "Older than 90 days", "Chosen dates…"], 0);
        var total = new TextBlock { FontSize = 30, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Text = "—" };
        var selection = Note();
        var changeDates = Soft("Change dates");
        changeDates.Visibility = Visibility.Collapsed;
        var clearPeriod = Soft("Delete this period…");
        var apps = new StackPanel { Spacing = 8 };
        var status = Note();
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        var storage = AppStorage.Current;
        var folder = Note(storage.Folder);
        folder.IsTextSelectionEnabled = true;
        var change = Soft("Choose folder…");
        var reset = Soft("Use app folder");
        reset.IsEnabled = !string.Equals(storage.Folder, storage.DefaultFolder, StringComparison.OrdinalIgnoreCase);

        var panel = new StackPanel
        {
            Spacing = 14, Margin = new Thickness(20, 0, 24, 24), MaxWidth = 1600, Children =
            {
                new TextBlock { Text = "Apps & data", FontSize = 28, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                TwoColumns(
                    new StackPanel { Spacing = 14, Children = {
                        PageCard(Heading("Stored on this PC"), total, Note("History folder"), folder,
                            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { change, reset } },
                            Note("History is moved to the new folder when Chrona restarts.")),
                        PageCard(Heading("Clear history"), period.View, changeDates, selection, clearPeriod, status) } },
                    PageCard(Heading("Applications"), Note("Sizes are estimates for the selected period."), apps))
            }
        };
        if (storage.MoveFailed) status.Text = "History couldn’t be moved and is still in the folder shown above.";

        async Task Load()
        {
            int request = ++version;
            try
            {
                var (rows, names, bytes) = await Task.Run(() =>
                {
                    var data = _databaseService.DataUsage(from, through);
                    return (data, _databaseService.ActivityDisplayNames(data.Select(r => r.App)), _databaseService.StoredBytes());
                });
                if (request != version) return;
                total.Text = SizeLabel(bytes);
                selection.Text = rows.Count == 0 ? "No history in this period."
                    : $"Selected: {rows.Sum(r => r.Records)} records · about {SizeLabel(rows.Sum(r => r.Bytes))}";
                clearPeriod.IsEnabled = rows.Count > 0;
                apps.Children.Clear();
                foreach (var row in rows)
                {
                    bool idle = string.Equals(row.App, AppUsageRecord.IdleProcessName, StringComparison.OrdinalIgnoreCase);
                    string label = idle ? "Idle time" : DisplayLabel(row.App, names);
                    var rename = Soft("Rename");
                    rename.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
                    var remove = Soft("Delete…");
                    AutomationProperties.SetName(rename, $"Rename {label}");
                    AutomationProperties.SetName(remove, $"Delete history of {label}");
                    rename.Click += async (_, _) => { if (await RenameAppAsync(row.App, label)) await Load(); };
                    remove.Click += async (_, _) => await Remove(row.App, label, row.Records, row.Bytes);
                    var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children =
                        { new TextBlock { Text = label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                          Note($"{SizeLabel(row.Bytes)} · {row.Records} records") } };
                    var line = new Grid { ColumnSpacing = 8 };
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    line.ColumnDefinitions.Insert(0, new ColumnDefinition { Width = GridLength.Auto });
                    var icon = AppIconElement(idle ? AppUsageRecord.IdleProcessName : row.App, 36);
                    Grid.SetColumn(text, 1); Grid.SetColumn(rename, 2); Grid.SetColumn(remove, 3);
                    line.Children.Add(icon); line.Children.Add(text); line.Children.Add(rename); line.Children.Add(remove);
                    apps.Children.Add(line);
                }
            }
            catch (Exception ex)
            {
                App.LogException("Reading stored data failed", ex);
                status.Text = "Couldn’t read history. Reopen to retry.";
                clearPeriod.IsEnabled = false;
            }
        }

        async Task Remove(string? app, string label, long records, long bytes)
        {
            string dates = period.SelectedLabel == "Chosen dates…"
                ? DatePickerPopup.FormatPeriod(from, through == from ? null : through) : period.SelectedLabel;
            var answer = await ShowDialogAsync("Delete history?",
                $"{label} · {dates}\n{records} records, about {SizeLabel(bytes)}. You can't undo this. Exported files are kept.",
                "Cancel", "Delete");
            if (answer != ContentDialogResult.Primary) return;
            status.Text = "Deleting…";
            status.Text = await DeleteHistoryAsync(app, from, through) ? "Deleted."
                : "Couldn’t delete. Chrona may still be saving; try again.";
            await Load();
        }

        clearPeriod.Click += async (_, _) =>
        {
            try
            {
                var rows = await Task.Run(() => _databaseService.DataUsage(from, through));
                await Remove(null, "All applications", rows.Sum(r => r.Records), rows.Sum(r => r.Bytes));
            }
            catch (Exception ex) { App.LogException("Deleting a period failed", ex); status.Text = "Couldn’t read history."; }
        };
        async Task<bool> PickDates()
        {
            if (await ChooseChronaDateAsync(through == DateTime.MaxValue ? today : through, null, true) is not { } chosen) return false;
            (from, through) = (chosen.Start, chosen.End ?? chosen.Start);
            return true;
        }
        changeDates.Click += async (_, _) => { if (await PickDates()) await Load(); };
        period.SelectionChanged += async (_, _) =>
        {
            (from, through) = period.SelectedIndex switch
            {
                1 => (today, today),
                2 => (today.AddDays(-6), today),
                3 => (DateTime.MinValue, today.AddDays(-30)),
                4 => (DateTime.MinValue, today.AddDays(-90)),
                5 => (from, through),
                _ => (DateTime.MinValue, DateTime.MaxValue)
            };
            changeDates.Visibility = period.SelectedIndex == 5 ? Visibility.Visible : Visibility.Collapsed;
            if (period.SelectedIndex == 5 && !await PickDates()) { period.SelectedIndex = 0; return; }
            await Load();
        };
        change.Click += async (_, _) =>
        {
            try
            {
                var picker = new Microsoft.Windows.Storage.Pickers.FolderPicker(AppWindow.Id);
                var picked = await picker.PickSingleFolderAsync();
                if (picked != null) await MoveHistoryAsync(picked.Path, status);
            }
            catch (Exception ex) { App.LogException("Choosing a history folder failed", ex); status.Text = "Couldn’t choose a folder."; }
        };
        reset.Click += async (_, _) => await MoveHistoryAsync(storage.DefaultFolder, status);

        try
        {
            ShowPage(DataNav, panel);
            await Load();
            if (!_disposed) await closed.Task;
        }
        catch (Exception ex) { App.LogException("Opening apps and data failed", ex); }
        finally
        {
            ++version;
            ClosePage();
        }
    }

    private async Task MoveHistoryAsync(string target, TextBlock status)
    {
        try { AppStorage.Current.ScheduleMove(target); }
        catch (InvalidOperationException ex) { status.Text = ex.Message; return; }
        catch (Exception ex) { App.LogException("Saving the history folder failed", ex); status.Text = "Couldn’t use this folder."; return; }

        status.Text = "History will move when Chrona restarts.";
        if (await ShowDialogAsync("Restart Chrona?", $"History will be moved to:\n{target}", "Later", "Restart now")
            != ContentDialogResult.Primary) return;
        _restartAfterExit = true;
        TrayIcon_ExitClicked(this, EventArgs.Empty);
    }
}
