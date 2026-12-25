using Microsoft.Data.Sqlite;
using ScreenTimeTracker.Models;
using ScreenTimeTracker.Services;

namespace ScreenTimeTracker.Tests;

[TestClass]
public sealed class StorageAndCleanupTests
{
    private string _root = "";
    private string Home => Path.Combine(_root, "home");
    private string Install => Path.Combine(_root, "install");
    private string Beside => Path.Combine(Install, "Data");

    [TestInitialize]
    public void Create() => _root = Directory.CreateTempSubdirectory("chrona-storage-").FullName;

    [TestCleanup]
    public void Delete()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    private static void Seed(string folder, params (string Day, string App)[] rows)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, AppStorage.DatabaseName);
        using (var database = new DatabaseService(path)) Assert.IsTrue(database.IsDatabaseInitialized());
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        foreach (var (day, app) in rows)
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO app_usage(date,process_name,app_name,start_time,end_time,duration) VALUES($d,$a,$a,$d||'T10:00:00',$d||'T10:05:00',300000);
                INSERT INTO activity VALUES($d,10,0,lower($a),1000,500,100,'batch');
                """;
            command.Parameters.AddWithValue("$d", day);
            command.Parameters.AddWithValue("$a", app);
            command.ExecuteNonQuery();
        }
    }

    private static long Count(string folder)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(folder, AppStorage.DatabaseName)};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM app_usage) + (SELECT COUNT(*) FROM activity)";
        return (long)command.ExecuteScalar()!;
    }

    [TestMethod]
    public void RenamedSettingsFolderBringsFallbackHistoryAndItsPointer()
    {
        string legacy = Path.Combine(Path.GetDirectoryName(Home)!, "legacy");
        Seed(legacy, ("2026-01-01", "Code"));
        File.WriteAllText(Path.Combine(legacy, "storage.json"),
            System.Text.Json.JsonSerializer.Serialize(new { Folder = legacy, MoveTo = (string?)null }));

        var storage = AppStorage.Open(Install, Home, legacyHome: legacy);

        Assert.AreEqual(Beside, storage.Folder);
        Assert.AreEqual(2, Count(Beside));
        Assert.IsFalse(Directory.Exists(legacy));
        Assert.AreEqual(Beside, AppStorage.Open(Install, Home, legacyHome: legacy).Folder);
    }

    [TestMethod]
    public void RenamedSettingsFolderKeepsAChosenHistoryFolder()
    {
        string legacy = Path.Combine(Path.GetDirectoryName(Home)!, "legacy");
        string chosen = Path.Combine(Path.GetDirectoryName(Home)!, "chosen");
        Seed(chosen, ("2026-01-01", "Code"));
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "storage.json"),
            System.Text.Json.JsonSerializer.Serialize(new { Folder = chosen, MoveTo = (string?)null }));

        Assert.AreEqual(chosen, AppStorage.Open(Install, Home, legacyHome: legacy).Folder);
        Assert.AreEqual(2, Count(chosen));
        Assert.IsFalse(Directory.Exists(legacy));
    }

    [TestMethod]
    public void FirstStartMovesExistingHistoryBesideTheApp()
    {
        Seed(Home, ("2026-01-01", "Code"));
        var storage = AppStorage.Open(Install, Home);
        Assert.AreEqual(Beside, storage.Folder);
        Assert.AreEqual(2, Count(Beside));
        Assert.IsFalse(File.Exists(Path.Combine(Home, AppStorage.DatabaseName)));
        Assert.AreEqual(Beside, AppStorage.Open(Install, Home).Folder);
    }

    [TestMethod]
    public void ChosenFolderTakesHistoryNamesAndExportsOnRestart()
    {
        Seed(Home, ("2026-01-01", "Code"));
        var storage = AppStorage.Open(Install, Home);
        File.WriteAllText(Path.Combine(Beside, AppNames.FileName), "{}");
        Directory.CreateDirectory(Path.Combine(Beside, "Exports"));
        File.WriteAllText(Path.Combine(Beside, "Exports", "a.json"), "{}");
        string chosen = Path.Combine(_root, "chosen");
        storage.ScheduleMove(chosen);
        Assert.AreEqual(Beside, storage.Folder);

        var moved = AppStorage.Open(Install, Home);
        Assert.AreEqual(chosen, moved.Folder);
        Assert.IsFalse(moved.MoveFailed);
        Assert.AreEqual(2, Count(chosen));
        Assert.IsTrue(File.Exists(Path.Combine(chosen, AppNames.FileName)));
        Assert.IsTrue(File.Exists(Path.Combine(chosen, "Exports", "a.json")));
        Assert.IsFalse(File.Exists(Path.Combine(Beside, AppStorage.DatabaseName)));
    }

    [TestMethod]
    public void FolderWithOtherHistoryIsNeverOverwritten()
    {
        Seed(Home, ("2026-01-01", "Code"));
        var storage = AppStorage.Open(Install, Home);
        string other = Path.Combine(_root, "other");
        Seed(other, ("2026-01-02", "Other"), ("2026-01-03", "Other"));
        Assert.ThrowsExactly<InvalidOperationException>(() => storage.ScheduleMove(other));

        string late = Path.Combine(_root, "late");
        storage.ScheduleMove(late);
        Seed(late, ("2026-01-02", "Other"), ("2026-01-03", "Other"));
        var reopened = AppStorage.Open(Install, Home);
        Assert.IsTrue(reopened.MoveFailed);
        Assert.AreEqual(Beside, reopened.Folder);
        Assert.AreEqual(2, Count(Beside));
        Assert.AreEqual(4, Count(late));
    }

    [TestMethod]
    public void DeletingOneAppOrPeriodLeavesTheRest()
    {
        string folder = Path.Combine(_root, "data");
        Seed(folder, ("2026-01-01", "Code"), ("2026-02-01", "Code"), ("2026-01-01", "Edge"));
        using var database = new DatabaseService(Path.Combine(folder, AppStorage.DatabaseName));
        var all = database.DataUsage(DateTime.MinValue, DateTime.MaxValue);
        Assert.AreEqual(4, all.Single(a => a.App == "Code").Records);
        Assert.IsGreaterThan(0, all.Single(a => a.App == "Edge").Bytes);
        Assert.IsGreaterThan(0, database.StoredBytes());

        database.DeleteData("code", new(2026, 1, 1), new(2026, 1, 31));
        Assert.AreEqual(4, Count(folder));
        database.DeleteData(null, new(2026, 1, 1), new(2026, 1, 31));
        Assert.AreEqual("Code", database.DataUsage(DateTime.MinValue, DateTime.MaxValue).Single().App);
    }

    [TestMethod]
    public void CustomNamesPersistAndCanBeCleared()
    {
        AppNames.Load(_root);
        try
        {
            var record = new AppUsageRecord { ProcessName = "code", ApplicationName = "Visual Studio Code" };
            AppNames.Set("Code", "  Editor  ");
            AppNames.Load(_root);
            Assert.AreEqual("Editor", record.DisplayName);
            AppNames.Set("code", "");
            Assert.AreEqual("Visual Studio Code", record.DisplayName);
        }
        finally { AppNames.Load(Path.Combine(_root, "none")); }
    }
}
