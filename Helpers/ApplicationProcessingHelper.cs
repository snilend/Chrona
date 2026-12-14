using System.ComponentModel;
using System.Diagnostics;
using ScreenTimeTracker.Models;

namespace ScreenTimeTracker.Helpers;

public static class ApplicationNameNormalizer
{
    public static string NormalizeProcessName(string processName) =>
        string.IsNullOrEmpty(processName)
            ? processName
            : processName.Replace(" (x86)", "").Replace(" (x64)", "").Trim();
}

public static class AppIconIdentity
{
    public static string CreateProcessCacheKey(AppUsageRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return ApplicationNameNormalizer.NormalizeProcessName(record.ProcessName).Trim().ToLowerInvariant();
    }
}

internal static class ExecutableFilePath
{
    internal static DriveType? GetDriveType(string path, Func<string, DriveType>? readDriveType = null)
    {
        if (path.Length < 3 || path[1] != ':' || path[2] != '\\')
            return null;

        var root = path[..3];
        return readDriveType is null ? new DriveInfo(root).DriveType : readDriveType(root);
    }
}

public static class ApplicationProcessingHelper
{
    private const string GenericWindowsProductName = "Microsoft® Windows® Operating System";

    public static void ProcessApplicationRecord(AppUsageRecord record)
        => ProcessApplicationRecord(record, GetModulePath, ReadVersionNames);

    internal static void ProcessApplicationRecord(
        AppUsageRecord record,
        Func<int, string?> getModulePath,
        Func<string, (string? ProductName, string? FileDescription)> readVersionNames,
        Func<string, DriveType>? readDriveType = null)
    {
        if (record == null) return;

        var stableProcessName = ApplicationNameNormalizer.NormalizeProcessName(record.ProcessName);
        try
        {
            if (record.ProcessId > 0 && getModulePath(record.ProcessId) is { } modulePath &&
                ResolveFriendlyName(modulePath, readVersionNames, readDriveType) is { } name)
                record.ApplicationName = name;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or FileNotFoundException) { }

        record.ProcessName = stableProcessName;
        if (string.IsNullOrWhiteSpace(record.ApplicationName))
            record.ApplicationName = stableProcessName;
    }

    internal static string? ResolveFriendlyName(
        string executablePath,
        Func<string, (string? ProductName, string? FileDescription)>? readVersionNames = null,
        Func<string, DriveType>? readDriveType = null)
    {
        try
        {
            if (ExecutableFilePath.GetDriveType(executablePath, readDriveType) is not
                (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
                return null;

            var (productName, fileDescription) = (readVersionNames ?? ReadVersionNames)(executablePath);
            return FriendlyName(productName, fileDescription);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or FileNotFoundException)
        {
            return null;
        }
    }

    private static string? GetModulePath(int processId)
    {
        using var process = Process.GetProcessById(processId);
        return process.MainModule?.FileName;
    }

    private static (string? ProductName, string? FileDescription) ReadVersionNames(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return (info.ProductName, info.FileDescription);
    }

    internal static bool IsDistinctFriendlyName(string processName, string? label) =>
        !string.IsNullOrWhiteSpace(label) &&
        !string.Equals(ApplicationNameNormalizer.NormalizeProcessName(processName), label.Trim(), StringComparison.OrdinalIgnoreCase);

    internal static string? TryGetRunningFriendlyName(string processName)
    {
        Process[] processes;
        try { processes = Process.GetProcessesByName(processName); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
        try
        {
            foreach (var process in processes)
            {
                var record = new AppUsageRecord { ProcessId = process.Id, ProcessName = processName };
                ProcessApplicationRecord(record);
                if (IsDistinctFriendlyName(processName, record.ApplicationName)) return record.ApplicationName;
            }
            return null;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    internal static string? TryGetRunningSpelling(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try { return processes.Length > 0 ? processes[0].ProcessName : null; }
        catch (InvalidOperationException) { return null; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    internal static string? FriendlyName(string? productName, string? fileDescription) =>
        !string.IsNullOrWhiteSpace(productName) && productName != GenericWindowsProductName ? productName
        : !string.IsNullOrWhiteSpace(fileDescription) ? fileDescription
        : null;
}
