using Microsoft.Data.Sqlite;

namespace ScreenTimeTracker.Services;

public partial class DatabaseService
{
    private const string ActivitySchema = """
        CREATE TABLE activity (
            day TEXT NOT NULL, hour INTEGER NOT NULL, offset_minutes INTEGER NOT NULL,
            app TEXT NOT NULL, runtime INTEGER NOT NULL, foreground INTEGER NOT NULL,
            active INTEGER NOT NULL, batch TEXT NOT NULL,
            PRIMARY KEY(day,hour,offset_minutes,app),
            CHECK(runtime >= foreground AND foreground >= active AND active >= 0)
        ) WITHOUT ROWID
        """;
    private const string SettingsSchema = """
        CREATE TABLE activity_settings (id INTEGER PRIMARY KEY CHECK(id=1), days INTEGER NOT NULL)
        """;

    private SqliteConnection OpenActivity()
    {
        if (!_initializedSuccessfully) throw new IOException("History unavailable.");
        var connection = CreateConnection();
        try
        {
            connection.DefaultTimeout = 1;
            OpenConnection(connection, 250);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    // One FIFO writer. A retry of an ambiguously committed batch must not add
    // the same duration twice. Never advance to the next batch before success.
    internal void SaveActivity(ActivityBatch batch)
    {
        using var connection = OpenActivity();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO activity VALUES ($d,$h,$o,$a,$r,$f,$n,$id)
            ON CONFLICT(day,hour,offset_minutes,app) DO UPDATE SET
                runtime=runtime+excluded.runtime, foreground=foreground+excluded.foreground,
                active=active+excluded.active, batch=excluded.batch WHERE batch<>excluded.batch
            """;
        cmd.Parameters.AddWithValue("$id", batch.Id.ToString("N"));
        var day = cmd.Parameters.Add("$d", SqliteType.Text);
        var hour = cmd.Parameters.Add("$h", SqliteType.Integer);
        var offset = cmd.Parameters.Add("$o", SqliteType.Integer);
        var app = cmd.Parameters.Add("$a", SqliteType.Text);
        var runtime = cmd.Parameters.Add("$r", SqliteType.Integer);
        var focus = cmd.Parameters.Add("$f", SqliteType.Integer);
        var active = cmd.Parameters.Add("$n", SqliteType.Integer);
        foreach (var row in batch.Rows())
        {
            day.Value = row.Day;
            hour.Value = row.Hour;
            offset.Value = row.Offset;
            app.Value = row.App;
            runtime.Value = row.Runtime;
            focus.Value = row.Foreground;
            active.Value = row.Active;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    internal List<ActivityRow> Activity(string from, string through, string? app = null, bool totals = false)
    {
        using var connection = OpenActivity();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = totals
            ? """
              SELECT app,'',0,0,sum(runtime),sum(foreground),sum(active)
              FROM activity WHERE day BETWEEN $from AND $to GROUP BY app
              ORDER BY sum(active) DESC, sum(foreground) DESC, sum(runtime) DESC, app
              """
            : """
              SELECT app,day,hour,offset_minutes,runtime,foreground,active FROM activity
              WHERE day BETWEEN $from AND $to AND ($app IS NULL OR app=$app)
              ORDER BY day,hour,offset_minutes DESC,app
              """;
        cmd.Parameters.AddWithValue("$from", from);
        cmd.Parameters.AddWithValue("$to", through);
        if (!totals) cmd.Parameters.AddWithValue("$app", (object?)app ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        var rows = new List<ActivityRow>();
        while (reader.Read())
            rows.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2),
                reader.GetInt32(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6)));
        return rows;
    }

    // The activity ledger retains process identity. Resolve presentation labels
    // from already recorded local metadata; never change usage grouping or totals.
    internal Dictionary<string, string> ActivityDisplayNames(IEnumerable<string> apps)
    {
        var keys = apps.Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var spellings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (keys.Count == 0) return names;
        using (var connection = OpenActivity())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT process_name, ifnull(app_name,'') FROM app_usage
                GROUP BY process_name, app_name ORDER BY MAX(id) DESC
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string app = Helpers.ApplicationNameNormalizer.NormalizeProcessName(reader.GetString(0));
                if (!keys.Contains(app)) continue;
                string? label = Helpers.ApplicationProcessingHelper.FriendlyName(reader.GetString(1), null);
                // As on the overview: the recorded name, else the recorded casing.
                spellings.TryAdd(app, label ?? Helpers.ApplicationNameNormalizer.NormalizeProcessName(reader.GetString(0)));
                if (Helpers.ApplicationProcessingHelper.IsDistinctFriendlyName(app, label))
                    names.TryAdd(app, label!);
            }
        }
#if !UNIT_TEST
        // Runtime-only apps may never have had a foreground visit. Inspect
        // currently running executables, only while opening the activity page.
        foreach (string app in keys)
        {
            if (names.ContainsKey(app)) continue;
            if (Helpers.ApplicationProcessingHelper.TryGetRunningFriendlyName(app) is { } name) names[app] = name;
            else if (!spellings.ContainsKey(app) && Helpers.ApplicationProcessingHelper.TryGetRunningSpelling(app) is { } running)
                spellings[app] = running;
        }
#endif
        // The overview shows the recorded spelling when there is no better name.
        foreach (var (app, spelling) in spellings)
            if (spelling.Length > 0)
                names.TryAdd(app, spelling);
        return names;
    }

    internal int Retention()
    {
        using var connection = OpenActivity();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT days FROM activity_settings WHERE id=1";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    internal void SetRetention(int days, DateTime today)
    {
        if (days is not (0 or 7 or 30 or 90 or 365)) throw new ArgumentOutOfRangeException(nameof(days));
        using var connection = OpenActivity();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO activity_settings VALUES(1,$days)";
        cmd.Parameters.AddWithValue("$days", days);
        cmd.ExecuteNonQuery();
        if (days > 0)
        {
            cmd.CommandText = "DELETE FROM app_usage WHERE date < $cut; DELETE FROM activity WHERE day < $cut;";
            cmd.Parameters.AddWithValue("$cut", ActivityBatch.Day(today.Date.AddDays(1-days)));
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        lock (_readLock)
        {
            _dayCache.Clear();
            _hasCachedDays = false;
        }
    }

    internal string ExportActivity()
    {
        var folder = Path.Combine(Path.GetDirectoryName(_dbPath)!, "Exports");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, $"Chrona-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        using var connection = OpenActivity();
        using var tx = connection.BeginTransaction(deferred: true);
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        try
        {
            using (var stream = new FileStream(file + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var json = new System.Text.Json.Utf8JsonWriter(stream))
            {
                json.WriteStartObject();
                WriteRows("hourly", """
                    SELECT day,hour,offset_minutes,app,runtime AS runtime_ms,
                        foreground AS foreground_ms,active AS non_idle_ms FROM activity
                    """);
                WriteRows("visits", """
                    SELECT date,process_name,app_name,start_time,end_time,duration AS duration_ms
                    FROM app_usage WHERE end_time IS NOT NULL
                    """);
                json.WriteEndObject();

                void WriteRows(string name, string sql)
                {
                    json.WriteStartArray(name);
                    cmd.CommandText = sql;
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        json.WriteStartObject();
                        for (int i = 0; i < reader.FieldCount; i++)
                        {
                            json.WritePropertyName(reader.GetName(i));
                            System.Text.Json.JsonSerializer.Serialize(json, reader.IsDBNull(i) ? null : reader.GetValue(i));
                        }
                        json.WriteEndObject();
                        if (json.BytesPending > 65536) json.Flush();
                    }
                    json.WriteEndArray();
                }
            }
            File.Move(file + ".tmp", file);
            return file;
        }
        finally { File.Delete(file + ".tmp"); }
    }
}
