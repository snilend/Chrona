using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ScreenTimeTracker.Services;

// Where history, app names and exports live. The pointer to that folder stays in
// local app data so it survives moving the folder and upgrading the app.
internal sealed class AppStorage
{
    internal const string DatabaseName = "screentime.db";
    private const string ConfigName = "storage.json";

    private static readonly string[] Subfolders = ["Exports", "Icons"];

    private sealed record Config(string? Folder, string? MoveTo);

    private readonly string _home;
    internal string DefaultFolder { get; }
    internal string Folder { get; private set; }
    internal bool MoveFailed { get; private set; }
    internal string DatabasePath => Path.Combine(Folder, DatabaseName);

    private static AppStorage? _current;
    internal static AppStorage Current => _current ??= Open(AppContext.BaseDirectory, HomeFolder,
        Environment.GetEnvironmentVariable("CHRONA_DATA_DIR"));

    private static string HomeFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AdvancedScreeny");

    private AppStorage(string home, string defaultFolder)
    {
        _home = home;
        DefaultFolder = defaultFolder;
        Folder = home;
    }

    // Must run while this process owns the profile, before the database is opened.
    internal static AppStorage Open(string appFolder, string home, string? overrideFolder = null)
    {
        home = Normalize(home);
        Directory.CreateDirectory(home);
        string beside = Normalize(Path.Combine(appFolder, "Data"));
        // A packaged install cannot write next to itself.
        var storage = new AppStorage(home, CanWrite(beside) ? beside : home);
        if (!string.IsNullOrWhiteSpace(overrideFolder))
        {
            storage.Folder = Normalize(Environment.ExpandEnvironmentVariables(overrideFolder));
            return storage;
        }

        var config = storage.ReadConfig();
        if (config?.Folder is not { Length: > 0 } folder)
        {
            // First start with a configurable folder: bring existing history along,
            // unless an earlier installation already left history at the default.
            string target = storage.DefaultFolder;
            if (File.Exists(Path.Combine(target, DatabaseName))) storage.Adopt(target);
            else storage.Relocate(home, target);
        }
        else if (config.MoveTo is { Length: > 0 } moveTo)
            storage.Relocate(Normalize(folder), Normalize(moveTo));
        else
            storage.Folder = Normalize(folder);
        return storage;
    }

    // Takes effect on the next start, when nothing has the database open.
    internal void ScheduleMove(string target)
    {
        target = Normalize(target);
        if (Same(target, Folder)) throw new InvalidOperationException("History is already stored in this folder.");
        if (File.Exists(Path.Combine(target, DatabaseName)))
            throw new InvalidOperationException("This folder already contains Chrona history. Choose an empty folder.");
        if (!CanWrite(target)) throw new InvalidOperationException("Chrona can't write to this folder.");
        WriteConfig(new(Folder, target));
    }

    private void Adopt(string folder)
    {
        Folder = folder;
        WriteConfig(new(folder, null));
    }

    private void Relocate(string source, string target)
    {
        Folder = source;
        try
        {
            if (Same(source, target)) { Adopt(source); return; }
            Directory.CreateDirectory(target);
            string from = Path.Combine(source, DatabaseName);
            string to = Path.Combine(target, DatabaseName);
            bool hasHistory = File.Exists(from);
            if (hasHistory)
            {
                if (File.Exists(to)) throw new IOException("The target folder already contains history.");
                CopyDatabase(from, to);
                CopyFiles(source, target);
            }
            Adopt(target);
            // Only drop the originals once the pointer refers to the verified copy.
            if (hasHistory) DeleteOriginals(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException)
        {
            App.LogException("Moving usage history failed", ex);
            MoveFailed = true;
            if (!Same(Folder, target)) Adopt(source);
        }
    }

    private static void CopyDatabase(string from, string to)
    {
        string partial = to + ".partial";
        File.Delete(partial);
        try
        {
            using (var source = new SqliteConnection(ConnectionText(from, SqliteOpenMode.ReadWrite)))
            using (var target = new SqliteConnection(ConnectionText(partial, SqliteOpenMode.ReadWriteCreate)))
            {
                source.Open();
                target.Open();
                source.BackupDatabase(target);
                using var check = target.CreateCommand();
                check.CommandText = "PRAGMA integrity_check(1);";
                if (check.ExecuteScalar() as string != "ok") throw new InvalidDataException("The copied history failed verification.");
            }
            File.Move(partial, to);
        }
        finally { File.Delete(partial); }
    }

    private static string ConnectionText(string path, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString();

    internal static string IconPath(string folder, string app)
    {
        string name = string.Concat(app.ToLowerInvariant().Split(Path.GetInvalidFileNameChars()));
        return Path.Combine(folder, "Icons", name + ".png");
    }

    private static void CopyFiles(string source, string target)
    {
        string names = Path.Combine(source, AppNames.FileName);
        if (File.Exists(names)) File.Copy(names, Path.Combine(target, AppNames.FileName), overwrite: true);
        foreach (string name in Subfolders)
        {
            string folder = Path.Combine(source, name);
            if (!Directory.Exists(folder)) continue;
            string copies = Directory.CreateDirectory(Path.Combine(target, name)).FullName;
            foreach (string file in Directory.GetFiles(folder))
                File.Copy(file, Path.Combine(copies, Path.GetFileName(file)), overwrite: true);
        }
    }

    private static void DeleteOriginals(string source)
    {
        try
        {
            foreach (string suffix in new[] { "", "-wal", "-shm", "-journal" })
                File.Delete(Path.Combine(source, DatabaseName + suffix));
            File.Delete(Path.Combine(source, AppNames.FileName));
            foreach (string name in Subfolders)
                if (Directory.Exists(Path.Combine(source, name))) Directory.Delete(Path.Combine(source, name), recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.LogException("Removing the old history copy failed", ex);
        }
    }

    private Config? ReadConfig()
    {
        string path = Path.Combine(_home, ConfigName);
        if (!File.Exists(path)) return null;
        // A damaged pointer must not silently start an empty history elsewhere.
        return JsonSerializer.Deserialize<Config>(File.ReadAllText(path))
            ?? throw new InvalidDataException("The storage settings file is empty.");
    }

    private void WriteConfig(Config config)
    {
        string path = Path.Combine(_home, ConfigName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(config));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, $".write-{Guid.NewGuid():N}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static bool Same(string a, string b) => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
}
