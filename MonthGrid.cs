namespace Twin;

// The month a calendar shows: six weeks of days from the first day of the week, and where the keys go from a day. Pure; DatePopup draws it.
// Tests: tests/MonthGridTests.cs.
internal static class MonthGrid
{
    public const int Cells = 42;
    public static readonly DateTime First = new(1753, 1, 1), Last = new(9998, 12, 31);

    // The day in the first cell of the month of `month`.
    public static DateTime Start(DateTime month, DayOfWeek firstDay)
    {
        var one = new DateTime(month.Year, month.Month, 1);
        return one.AddDays(-(((int)one.DayOfWeek - (int)firstDay + 7) % 7));
    }

    // The day a key goes to: arrows a day or a week, Home / End the ends of the week, PageUp / PageDown a month (with Ctrl a year). Null: no such key.
    public static DateTime? Move(DateTime day, Keys key, DayOfWeek firstDay)
    {
        int column = ((int)day.DayOfWeek - (int)firstDay + 7) % 7;
        return key switch
        {
            Keys.Left => Add(day, -1), Keys.Right => Add(day, 1), Keys.Up => Add(day, -7), Keys.Down => Add(day, 7),
            Keys.Home => Add(day, -column), Keys.End => Add(day, 6 - column),
            Keys.PageUp => Months(day, -1), Keys.PageDown => Months(day, 1),
            Keys.Control | Keys.PageUp => Months(day, -12), Keys.Control | Keys.PageDown => Months(day, 12),
            _ => null,
        };
    }

    private static DateTime Add(DateTime day, int days) => Clamp(day.AddDays(days));
    public static DateTime Months(DateTime day, int months) => Clamp(day.AddMonths(months));
    private static DateTime Clamp(DateTime day) => day < First ? First : day > Last ? Last : day;
}
