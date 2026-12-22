using Microsoft.Data.Sqlite;
using ScreenTimeTracker.Helpers;

namespace ScreenTimeTracker.Services;

// Bytes is an estimate of the space the app's rows and index entries take.
internal sealed record AppDataUsage(string App, long Records, long Bytes);

public partial class DatabaseService
{
    internal List<AppDataUsage> DataUsage(DateTime from, DateTime through)
    {
        var totals = new Dictionary<string, (long Records, long Bytes)>(StringComparer.OrdinalIgnoreCase);
        using var connection = OpenActivity();
        using var cmd = connection.CreateCommand();
        cmd.Parameters.AddWithValue("$from", ActivityBatch.Day(from));
        cmd.Parameters.AddWithValue("$to", ActivityBatch.Day(through));
        // Visit rows are also held by three indexes; hourly rows are their own index.
        cmd.CommandText = """
            SELECT process_name, COUNT(*), SUM(
                3 * length(CAST(date AS BLOB)) + 3 * length(CAST(process_name AS BLOB))
                + length(CAST(ifnull(app_name,'') AS BLOB))
                + 2 * length(start_time) + 2 * length(ifnull(end_time,''))
                + length(ifnull(last_updated,'')) + 40)
            FROM app_usage WHERE date BETWEEN $from AND $to GROUP BY process_name
            UNION ALL
            SELECT app, COUNT(*), SUM(length(day) + length(CAST(app AS BLOB)) + length(batch) + 24)
            FROM activity WHERE day BETWEEN $from AND $to GROUP BY app
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            // Visit rows come first, so their spelling of the name is the one shown.
            string app = ApplicationNameNormalizer.NormalizeProcessName(reader.GetString(0));
            var total = totals.GetValueOrDefault(app);
            totals[app] = (total.Records + reader.GetInt64(1), total.Bytes + reader.GetInt64(2));
        }
        return totals.Select(p => new AppDataUsage(p.Key, p.Value.Records, p.Value.Bytes))
            .OrderByDescending(p => p.Bytes).ThenBy(p => p.App, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Deletes one application, or every application when app is null, within the days.
    // The caller must have stopped tracking and drained both writers.
    internal void DeleteData(string? app, DateTime from, DateTime through)
    {
        using (var connection = OpenActivity())
        {
            using (var tx = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$from", ActivityBatch.Day(from));
                cmd.Parameters.AddWithValue("$to", ActivityBatch.Day(through));
                if (app == null)
                {
                    cmd.CommandText = """
                        DELETE FROM app_usage WHERE date BETWEEN $from AND $to;
                        DELETE FROM activity WHERE day BETWEEN $from AND $to;
                        """;
                    cmd.ExecuteNonQuery();
                }
                else
                {
                    // SQLite only folds ASCII case, so match the stored spellings here.
                    var spellings = new List<(string Table, string Column, string Day, string Value)>();
                    foreach (var (table, column, day) in new[] { ("app_usage", "process_name", "date"), ("activity", "app", "day") })
                    {
                        cmd.CommandText = $"SELECT DISTINCT {column} FROM {table}";
                        using var reader = cmd.ExecuteReader();
                        while (reader.Read())
                        {
                            string stored = reader.GetString(0);
                            if (string.Equals(ApplicationNameNormalizer.NormalizeProcessName(stored), app, StringComparison.OrdinalIgnoreCase))
                                spellings.Add((table, column, day, stored));
                        }
                    }
                    var value = cmd.Parameters.Add("$app", SqliteType.Text);
                    foreach (var match in spellings)
                    {
                        cmd.CommandText = $"DELETE FROM {match.Table} WHERE {match.Column} = $app AND {match.Day} BETWEEN $from AND $to";
                        value.Value = match.Value;
                        cmd.ExecuteNonQuery();
                    }
                }
                tx.Commit();
            }

            // An app with no history left needs no saved icon.
            if (app != null && DataUsage(DateTime.MinValue, DateTime.MaxValue).All(a => !string.Equals(a.App, app, StringComparison.OrdinalIgnoreCase)))
                File.Delete(AppStorage.IconPath(Path.GetDirectoryName(_dbPath)!, app));

            lock (_readLock)
            {
                CloseReadConnectionLocked();
                _dayCache.Clear();
                _hasCachedDays = false;
            }

            try
            {
                using var compact = connection.CreateCommand();
                compact.CommandText = "VACUUM; PRAGMA wal_checkpoint(TRUNCATE);";
                compact.ExecuteNonQuery();
            }
            catch (SqliteException ex) { App.LogException("Usage data deleted, but database compaction failed", ex); }
        }
    }

    // Everything Chrona keeps in the data folder, as currently on disk.
    internal long StoredBytes()
    {
        string folder = Path.GetDirectoryName(_dbPath)!;
        var files = new[] { "", "-wal", "-shm" }.Select(suffix => _dbPath + suffix)
            .Append(Path.Combine(folder, AppNames.FileName));
        foreach (string name in new[] { "Exports", "Icons" })
            if (Directory.Exists(Path.Combine(folder, name))) files = files.Concat(Directory.GetFiles(Path.Combine(folder, name)));
        return files.Select(f => new FileInfo(f)).Where(f => f.Exists).Sum(f => f.Length);
    }
}
