using ScreenTimeTracker.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ScreenTimeTracker.Services;
using ScreenTimeTracker.Tests;

namespace ScreenTimeTracker.Core.Tests;

[TestClass]
public sealed class ActivityTests : LedgerFixture
{
    [TestMethod]
    public void DayTimeline_IncludesIdleHoursAndSeparatesRepeatedHour()
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("pl-PL");
        var points = ActivityDayTimeline.Build([
            new ActivityRow("app", "2026-10-25", 2, 120, 30000, 20000, 10000),
            new ActivityRow("app", "2026-10-25", 2, 60, 60000, 40000, 20000),
            new ActivityRow("app", "2026-10-25", 19, 60, 1000, 1000, 1000)
        ], culture);
        Assert.AreEqual(25, points.Length);
        Assert.AreEqual("00:00", points[0].Key);
        Assert.AreEqual("23:00", points[^1].Key);
        Assert.AreEqual(0L, points[1].Values[0]);
        Assert.AreEqual(30000L, points[2].Values[0]);
        Assert.AreEqual(60000L, points[3].Values[0]);
        Assert.AreEqual(91000L, points.Sum(p => p.Values[0]));
        Assert.AreEqual(24, ActivityDayTimeline.Build([], culture).Length);
        Assert.AreEqual("19:00", ScreenTimeTracker.Helpers.TimeFormatter.FormatClockHour(19, culture));
    }

    [TestMethod]
    public void ActivityDisplayNames_UsesStoredFriendlyNameWithoutChangingIdentity()
    {
        using var db = OpenDatabase();
        db.SaveSliceWithResult(CreateSlice("Editor", Start, 10));
        var batch = new ActivityBatch();
        var start = new DateTimeOffset(Start, TimeSpan.Zero);
        batch.Add("editor", start, start.AddMinutes(1));
        db.SaveActivity(batch);
        var rows = db.Activity("0001-01-01", "9999-12-31", totals: true);
        Assert.AreEqual("editor", rows.Single().App);
        var names = db.ActivityDisplayNames(["editor", "unknown"]);
        Assert.AreEqual("Fixture app", names["editor"]);
        Assert.IsFalse(names.ContainsKey("unknown"));
    }

    [TestMethod]
    public void ActivityDisplayNames_KeepTheOverviewSpelling()
    {
        using var db = OpenDatabase();
        Assert.IsTrue(UsageSlice.TryCreate("notepad", "Notepad", "", Start, Start.AddSeconds(10), TimeSpan.FromSeconds(10), out var notepad));
        db.SaveSliceWithResult(notepad!);
        Assert.IsTrue(UsageSlice.TryCreate("Frostpunk2", "Frostpunk2", "", Start, Start.AddSeconds(10), TimeSpan.FromSeconds(10), out var frostpunk2));
        db.SaveSliceWithResult(frostpunk2!);
        var names = db.ActivityDisplayNames(["notepad", "frostpunk2"]);
        Assert.AreEqual("Notepad", names["notepad"]);
        Assert.AreEqual("Frostpunk2", names["frostpunk2"]);
    }

    [TestMethod]
    public void OverlappingProcesses_CountOnceAndSplitAtMidnight()
    {
        var activity = new ActivityBatch();
        var start = new DateTimeOffset(2026, 5, 20, 23, 59, 55, TimeSpan.Zero);
        activity.Add("Browser", start, start.AddSeconds(10));
        activity.Add("browser", start.AddSeconds(2), start.AddSeconds(9));
        activity.Add("browser", start.AddSeconds(3), start.AddSeconds(8), true, 3000);
        var rows = activity.Rows().OrderBy(r => r.Day).ToArray();
        Assert.AreEqual(2, rows.Length);
        Assert.AreEqual(10000L, rows.Sum(r => r.Runtime));
        Assert.AreEqual(5000L, rows.Sum(r => r.Foreground));
        Assert.AreEqual(3000L, rows.Sum(r => r.Active));
        Assert.AreEqual(1000L, rows[1].Active);
    }

    [TestMethod]
    public void Checkpoint_RetryRestartRetentionAndWipe()
    {
        var batch = new ActivityBatch();
        var time = new DateTimeOffset(Start, TimeSpan.Zero);
        batch.Add("app", time, time.AddMinutes(1));
        using (var db = OpenDatabase())
        {
            db.SaveActivity(batch);
            db.SaveActivity(batch);
        }
        using var reopened = OpenDatabase();
        Assert.AreEqual(60000L, reopened.Activity("0001-01-01", "9999-12-31").Single().Runtime);
        reopened.SetRetention(7, Start.AddDays(7));
        Assert.AreEqual(7, reopened.Retention());
        Assert.AreEqual(0, reopened.Activity("0001-01-01", "9999-12-31").Count);
        var next = new ActivityBatch();
        next.Add("app", time.AddDays(8), time.AddDays(9));
        reopened.SaveActivity(next);
        Assert.IsTrue(reopened.WipeDatabase());
        Assert.AreEqual(0, reopened.Activity("0001-01-01", "9999-12-31").Count);
    }

    [TestMethod]
    public void InputAfterIdle_LeavesGapAndPreservesForeground()
    {
        var time = new DateTimeOffset(Start, TimeSpan.Zero);
        var batch = new ActivityBatch();
        batch.AddFocus("a", time, time.AddSeconds(2), 299500, 300);
        batch.AddFocus("a", time.AddSeconds(2), time.AddSeconds(4), null, null);
        var row = batch.Rows().Single();
        Assert.AreEqual(800L, row.Active);
        Assert.AreEqual(4000L, row.Foreground);
        Assert.AreEqual(4000L, row.Runtime);
    }

    [TestMethod]
    public void RepeatedHour_SeparatesOffsetsAndExportsOnlyMeasurements()
    {
        var first = new DateTimeOffset(2026, 10, 25, 2, 0, 0, TimeSpan.FromHours(2));
        var second = first.AddHours(1).ToOffset(TimeSpan.FromHours(1));
        var batch = new ActivityBatch();
        batch.Add("editor", first, first.AddMinutes(1));
        batch.Add("editor", second, second.AddMinutes(2));
        using var db = OpenDatabase();
        db.SaveActivity(batch);
        var rows = db.Activity("2026-10-25", "2026-10-25");
        Assert.AreEqual(2, rows.Count);
        Assert.AreEqual(180000L, db.Activity("2026-10-25", "2026-10-25", totals: true).Single().Runtime);
        using var export = System.Text.Json.JsonDocument.Parse(File.ReadAllText(db.ExportActivity()));
        var hourly = export.RootElement.GetProperty("hourly");
        Assert.AreEqual(2, hourly.GetArrayLength());
        Assert.IsFalse(hourly[0].TryGetProperty("batch", out _));
        Assert.AreEqual(7, hourly[0].EnumerateObject().Count());
    }

    [TestMethod]
    public void RandomOverlaps_MatchMillisecondUnion()
    {
        var random = new Random(111);
        var time = new DateTimeOffset(Start, TimeSpan.Zero).AddMilliseconds(-450);
        for (int trial = 0; trial < 100; trial++)
        {
            var batch = new ActivityBatch();
            var expected = new bool[1000];
            for (int i = 0; i < 50; i++)
            {
                int start = random.Next(1000);
                int end = Math.Min(1000, start + random.Next(80));
                Array.Fill(expected, true, start, end - start);
                batch.Add(i % 2 == 0 ? "App" : "app", time.AddMilliseconds(start), time.AddMilliseconds(end));
            }
            Assert.AreEqual((long)expected.Count(v => v), batch.Rows().Sum(r => r.Runtime));
        }
    }

    [TestMethod]
    public async Task WindowsProcess_ExitedBetweenScans_UsesExitTime()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Requires Windows process handles.");
        using var inventory = new ProcessInventory();
        var batch = new ActivityBatch();
        string name = "probe" + Guid.NewGuid().ToString("N");
        string path = Path.Combine(Path.GetDirectoryName(DatabasePath)!, name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), path);
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, "/d /q")
        {
            RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true
        })!;
        try
        {
            var start = DateTimeOffset.Now;
            inventory.Scan(batch, start, start);
            await Task.Delay(350);
            child.StandardInput.Close();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(300);
            inventory.Scan(batch, start, DateTimeOffset.Now);
            long expected = (long)(new DateTimeOffset(child.ExitTime) - start).TotalMilliseconds;
            long actual = batch.Rows().Where(r => r.App == name).Sum(r => r.Runtime);
            Assert.IsTrue(Math.Abs(expected - actual) <= 2, $"Expected {expected} ms, recorded {actual} ms.");
        }
        finally { if (!child.HasExited) child.Kill(); }
    }
}
