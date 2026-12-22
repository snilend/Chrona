using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using ScreenTimeTracker.Helpers;
using ScreenTimeTracker.Services;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    private string? _installerAfterExit;

    // Only the installed copy can be replaced by the setup program.
    private static bool IsInstalledCopy => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    private async void Updates_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || _resetInProgress || _openPage == UpdatesNav) return;
        if (_activityClosed != null) { SwitchPage(() => Updates_Click(sender, args)); return; }
        var closed = new TaskCompletionSource();
        _activityClosed = closed;

        var status = Note("Chrona goes online only when you check for updates.");
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var check = SheetPrimary("Check for updates");
        var install = SheetPrimary("Download and install");
        install.Visibility = Visibility.Collapsed;
        var progress = new ProgressBar { Maximum = 100, Visibility = Visibility.Collapsed };
        var page = new HyperlinkButton { Content = "All releases on GitHub", NavigateUri = UpdateChecker.ReleasesPage, Padding = new Thickness(0) };
        AppRelease? release = null;

        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            install.Visibility = Visibility.Collapsed;
            status.Text = "Checking…";
            try
            {
                release = await UpdateChecker.CheckAsync();
                status.Text = release == null ? "You have the latest version."
                    : IsInstalledCopy ? $"Version {release.Version} is available."
                    : $"Version {release.Version} is available. This copy wasn't installed by setup, so download it from GitHub.";
                if (release != null && IsInstalledCopy) install.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                App.LogException("Checking for updates failed", ex);
                status.Text = "Couldn’t reach GitHub. Try again later.";
            }
            finally { check.IsEnabled = true; }
        };
        install.Click += async (_, _) =>
        {
            if (release == null) return;
            check.IsEnabled = install.IsEnabled = false;
            progress.Value = 0;
            progress.Visibility = Visibility.Visible;
            status.Text = "Downloading…";
            try
            {
                string installer = await UpdateChecker.DownloadAsync(release, new Progress<int>(p => progress.Value = p));
                if (_disposed) return;
                status.Text = "Installing. Chrona will reopen.";
                _installerAfterExit = installer;
                TrayIcon_ExitClicked(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                App.LogException("Downloading the update failed", ex);
                status.Text = "Couldn’t download a verified installer. Nothing was changed.";
                progress.Visibility = Visibility.Collapsed;
            }
            finally { check.IsEnabled = install.IsEnabled = true; }
        };

        var panel = new StackPanel
        {
            Spacing = 14, Margin = new Thickness(24, 4, 24, 24), MaxWidth = 720, Children =
            {
                new TextBlock { Text = "Updates", FontSize = 34, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                PageCard(Heading($"Version {UpdateChecker.CurrentVersion}"), status, check, install, progress, page)
            }
        };
        try
        {
            ShowPage(UpdatesNav, panel);
            if (!_disposed) await closed.Task;
        }
        catch (Exception ex) { App.LogException("Opening updates failed", ex); }
        finally { ClosePage(); }
    }
}
