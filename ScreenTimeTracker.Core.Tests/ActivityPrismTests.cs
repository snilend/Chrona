using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ScreenTimeTracker.Services;

namespace ScreenTimeTracker.Core.Tests;

[TestClass]
public sealed class ActivityPrismTests
{
    [TestMethod]
    public void Week_SumsEachMetricAndKeepsDaysWithoutActivity()
    {
        ActivityRow[] rows = [
            new("app", "2026-12-14", 10, 0, 60, 40, 30),
            new("app", "2026-12-14", 11, 0, 50, 20, 10),
            new("app", "2026-12-16", 9, 0, 20, 10, 5)
        ];
        var points = ActivityPrism.ChartPoints(ActivityPrism.Group(rows, 1), 1,
            "2026-12-14", CultureInfo.GetCultureInfo("en-US"));
        Assert.HasCount(7, points);
        Assert.AreEqual(new PrismPoint("Dec 14", 110, 60, 40), points[0]);
        Assert.AreEqual(new PrismPoint("Dec 15", 0, 0, 0), points[1]);
        Assert.AreEqual(new PrismPoint("Dec 16", 20, 10, 5), points[2]);
    }

    [TestMethod]
    public void Day_SeparatesRepeatedClockHoursAtDstBoundary()
    {
        ActivityRow[] rows = [
            new("app", "2026-11-01", 1, -240, 60, 50, 40),
            new("app", "2026-11-01", 1, -300, 20, 10, 5)
        ];
        var points = ActivityPrism.Group(rows, 0);
        Assert.HasCount(2, points);
        Assert.AreEqual("01:00  UTC-4", points[0].Label);
        Assert.AreEqual("01:00  UTC-5", points[1].Label);
    }

    [TestMethod]
    public void YearAndAllTime_KeepMonthAndYearBoundaries()
    {
        ActivityRow[] rows = [
            new("app", "2025-12-31", 23, 0, 20, 10, 5),
            new("app", "2026-01-01", 0, 0, 10, 8, 2),
            new("app", "2026-02-01", 0, 0, 20, 5, 3)
        ];
        Assert.HasCount(3, ActivityPrism.Group(rows, 3));
        var years = ActivityPrism.Group(rows, 4);
        Assert.HasCount(2, years);
        Assert.AreEqual(new PrismPoint("2026", 30, 13, 5), years[1]);
    }
}
