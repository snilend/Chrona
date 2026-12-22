using System.Text.Json;
using ScreenTimeTracker.Helpers;

namespace ScreenTimeTracker.Services;

// User-chosen display names. History keeps the process identity and the recorded
// name, so clearing a custom name restores the original.
internal static class AppNames
{
    internal const string FileName = "app-names.json";
    internal const int MaximumLength = 80;
    private static readonly object Gate = new();
    private static Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private static string? _path;

    internal static void Load(string folder)
    {
        lock (Gate)
        {
            _path = Path.Combine(folder, FileName);
            _names = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(_path)) return;
                foreach (var (app, name) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) ?? [])
                    if (!string.IsNullOrWhiteSpace(name)) _names[app] = name;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                App.LogException("Reading app names failed", ex);
            }
        }
    }

    internal static string? Get(string processName)
    {
        lock (Gate)
        {
            if (_names.Count == 0 || string.IsNullOrEmpty(processName)) return null;
            return _names.GetValueOrDefault(ApplicationNameNormalizer.NormalizeProcessName(processName));
        }
    }

    internal static void Set(string processName, string? name)
    {
        lock (Gate)
        {
            if (_path == null) throw new InvalidOperationException("App names are not loaded.");
            var next = new Dictionary<string, string>(_names, StringComparer.OrdinalIgnoreCase);
            string key = ApplicationNameNormalizer.NormalizeProcessName(processName);
            name = name?.Trim();
            if (string.IsNullOrEmpty(name)) next.Remove(key);
            else next[key] = name.Length > MaximumLength ? name[..MaximumLength] : name;
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(next));
            File.Move(_path + ".tmp", _path, overwrite: true);
            _names = next;
        }
    }
}
