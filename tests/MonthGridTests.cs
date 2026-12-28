using Twin;

namespace Twin.Tests;

// The month a calendar shows.
[TestClass]
public class MonthGridTests
{
    [TestMethod] public void Six_weeks_from_the_first_day_of_the_week()
    {
        var march = new DateTime(2026, 3, 5);      // (the 1st is a Sunday)
        Assert.AreEqual(new DateTime(2026, 2, 23), MonthGrid.Start(march, DayOfWeek.Monday));
        Assert.AreEqual(new DateTime(2026, 3, 1), MonthGrid.Start(march, DayOfWeek.Sunday));
    }

    [TestMethod]
    [DataRow(Keys.Left, "2026-01-30")]
    [DataRow(Keys.Right, "2026-02-01")]
    [DataRow(Keys.Up, "2026-01-24")]
    [DataRow(Keys.Down, "2026-02-07")]
    [DataRow(Keys.Home, "2026-01-26")]
    [DataRow(Keys.End, "2026-02-01")]
    [DataRow(Keys.PageDown, "2026-02-28")]
    [DataRow(Keys.PageUp, "2025-12-31")]
    [DataRow(Keys.Control | Keys.PageDown, "2027-01-31")]
    public void Keys_walk_the_days(Keys key, string to) =>
        Assert.AreEqual(DateTime.Parse(to, System.Globalization.CultureInfo.InvariantCulture), MonthGrid.Move(new DateTime(2026, 1, 31), key, DayOfWeek.Monday));

    [TestMethod] public void The_keys_stop_at_the_ends_and_other_keys_are_none()
    {
        Assert.AreEqual(MonthGrid.First, MonthGrid.Move(MonthGrid.First, Keys.Left, DayOfWeek.Monday));
        Assert.AreEqual(MonthGrid.Last, MonthGrid.Move(MonthGrid.Last, Keys.PageDown, DayOfWeek.Monday));
        Assert.IsNull(MonthGrid.Move(MonthGrid.Last, Keys.A, DayOfWeek.Monday));
    }
}
