// Modified for Chrona, December 2026.
using System.Diagnostics;
using System.Text;
using Microsoft.UI.Xaml;
using ScreenTimeTracker.Services;
using ScreenTimeTracker.Helpers;
using ScreenTimeTracker.Models;
using SQLitePCL;

namespace ScreenTimeTracker;

public partial class App : Application
{
    private const int MaxLogBytes = 1024 * 1024;
    private const string LogFileName = "app_log.txt";

    private Window? m_window;
    private bool _showOnRelaunch;
    private readonly Action? _onExitCommitted;

    public static bool StartedFromWindowsStartup { get; private set; }

    internal App(bool startupRequested, Action? onExitCommitted = null)
    {
        _onExitCommitted = onExitCommitted;
        StartedFromWindowsStartup = startupRequested;
        WriteToLog($"Application starting (startup={startupRequested})");

        try
        {
            try
            {
                Batteries_V2.Init();
            }
            catch (Exception ex)
            {
                LogException("SQLite initialization error", ex);
            }

            UnhandledException += App_UnhandledException;
            InitializeComponent();
        }
        catch (Exception ex)
        {
            ShowErrorAndExit("App initialization failed", "The application failed to initialize properly.", ex);
        }
    }

    internal bool TryAcceptRelaunch()
    {
        if (m_window is MainWindow window)
            return window.TryShowFromRelaunch();

        _showOnRelaunch = true;
        return true;
    }

    private static bool IsFirstRun()
    {
        try
        {
            string markerPath = Path.Combine(AppStorage.HomeFolder, ".firstrun");
            string oldFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AdvancedScreenyFirstRun");
            string oldMarker = Path.Combine(oldFolder, ".firstrun");

            if (File.Exists(markerPath))
                return false;

            bool ranBefore = File.Exists(oldMarker);
            Directory.CreateDirectory(Path.GetDirectoryName(markerPath)!);
            File.WriteAllText(markerPath, DateTime.Now.ToString());
            if (ranBefore)
            {
                File.Delete(oldMarker);
                if (!Directory.EnumerateFileSystemEntries(oldFolder).Any()) Directory.Delete(oldFolder);
            }
            return !ranBefore;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogException("Error checking first run", ex);
            return false;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            var mainWindow = new MainWindow(_onExitCommitted);
            m_window = mainWindow;
            mainWindow.EnsureStartupInitialized();

            bool isFirstRun = IsFirstRun();
            if (_showOnRelaunch || StartupLaunchPolicy.ShouldShowWindow(StartedFromWindowsStartup, isFirstRun))
                m_window.Activate();
        }
        catch (Exception ex)
        {
            ShowErrorAndExit("Application launch failed", "The application failed to start properly.", ex);
        }
    }

    internal static bool LogException(string eventName, Exception ex)
    {
        string entry = $"{eventName}: {ex.GetType().Name} (0x{ex.HResult:X8})";
        if (ex.InnerException is Exception cause)
            entry += $"; caused by {cause.GetType().Name} (0x{cause.HResult:X8})";
        return WriteToLog(entry);
    }

    private static string LogStatus(bool logged) =>
        logged ? $"See {LogFileName} in local app data for details." : "No diagnostic entry was saved.";

    internal static void ShowLaunchError() =>
        Win32Interop.ShowErrorMessageBox(
            "Chrona couldn't open. Try opening it again.\n\nIf it's already running, select the Chrona icon in the notification area.",
            "Chrona", setForeground: true);

    private static void ShowErrorAndExit(string eventName, string message, Exception ex)
    {
        bool logged = LogException(eventName, ex);
        if (eventName == "Application launch failed" && ex.GetType().Name == "XamlParseException" &&
            Environment.GetEnvironmentVariable("CHRONA_UI_TEST") == "1")
            WriteToLog(ex.Message);
        Win32Interop.ShowErrorMessageBox($"{message}\n\nError code: 0x{ex.HResult:X8}\n\n{LogStatus(logged)}",
            "Critical Application Error");
        Environment.Exit(1);
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        bool logged = LogException("Unhandled UI exception", e.Exception);
        e.Handled = true;
        Win32Interop.ShowErrorMessageBox($"A critical error occurred.\n\n{LogStatus(logged)}",
            "Application Error");
    }

    internal static bool WriteToLog(string message)
    {
        try
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData)) return false;

            string logEntry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}\n";
            Debug.WriteLine(logEntry);
            byte[] entry = Encoding.UTF8.GetBytes(logEntry);

            string logFolder = Path.Combine(localAppData, "Chrona");
            Directory.CreateDirectory(logFolder);
            string logPath = Path.Combine(logFolder, LogFileName);
            string oldLog = Path.Combine(localAppData, "AdvancedScreeny", LogFileName);
            if (!File.Exists(logPath) && File.Exists(oldLog)) File.Move(oldLog, logPath);
            using var log = new FileStream(logPath, FileMode.Append,
                FileAccess.Write, FileShare.Read);
            if (log.Length > MaxLogBytes - entry.Length) return false;

            log.Write(entry);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogException("Unobserved task exception", e.Exception);
        e.SetObserved();
    }
}
