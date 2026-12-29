namespace Twin;

// TextEditor: the dates of the text (TextDates) are underlined, while reading and while editing (TextEditor.Look). While editing a click on one opens a
// calendar (DatePopup) and the day picked there is written in its place, the way it was written. A new one is put in by the menu of Ctrl+., written as the keyboard's language does. Tests: tests/TextEditorDateTests.cs.
internal sealed partial class TextEditor
{
    // the box whose keys the calendar takes and gives back, where it stands (screen), the day it starts on, what is done with the one picked, and when it is gone (before that)
    internal static Action<Control, Point, DateTime, Action<DateTime>, Action?> ShowCalendar = DatePopup.Show;

    // of the keyboard the date is put in with
    internal static Func<System.Globalization.CultureInfo> InputCulture = () =>
    {
        try { return InputLanguage.CurrentInputLanguage.Culture; }
        catch (ArgumentException) { return System.Globalization.CultureInfo.CurrentCulture; }      // (a layout of no culture .NET knows)
    };

    public Func<DateTime?>? MadeOn;      // the day the file was made, whose year a date without one is of (set by the panel; null = not known: the current year)

    private TextDate? _pressedDate;      // the button went down on it: the calendar comes when it goes up there

    // The date at a point of the box.
    internal TextDate? DateAt(Point p)
    {
        if (LineOver(p) is not (var n and >= 0)) return null;
        foreach (var d in TextDates.In(_lines[n], MadeOn?.Invoke()?.Year)) if (Covers(_lines[n], d.Start, d.Length, p)) return d;
        return null;
    }

    private void DateByClick()
    {
        if (_pressedDate is not { } date) return;
        _pressedDate = null;
        if (_box.SelectionLength > 0 || DateAt(_box.ReleasedAt)?.Start != date.Start) return;
        BeginInvoke(() => PickDate(date));      // (once the box is done with the mouse)
    }

    internal void PickDate(TextDate date)
    {
        if (!Writable || date.Start + date.Length > _box.TextLength) return;
        var was = _box.Text.Substring(date.Start, date.Length);
        Calendar(date.Start, date.Day, day => PutDate(date.Start, was, TextDates.Write(day, date.Form)));
    }

    // A day picked from the calendar is put in where the cursor is (instead of what is selected), written as the keyboard's language does.
    internal void InsertDate()
    {
        if (!Writable) return;
        int at = _box.SelectionStart;
        var was = _box.Text.Substring(at, _box.SelectionLength);
        Calendar(at, DateTime.Today, day => PutDate(at, was, TextDates.Spaced(_box.Text, at, was.Length, TextDates.New(day, InputCulture()))));
    }

    // The calendar under the place `at`.
    private void Calendar(int at, DateTime day, Action<DateTime> pick)
    {
        var place = _box.PlaceOf(at);
        ShowCalendar(_box, _box.PointToScreen(new Point(place.X, place.Y + Zoomed(22))), day, pick, null);
    }

    // `was` at `at` becomes `date`, unless the text has changed meanwhile.
    private void PutDate(int at, string was, string date)
    {
        if (!Writable || at + was.Length > _box.TextLength || _box.Text.Substring(at, was.Length) != was) return;      // (Spaced has looked at the same text)
        _box.Focus();
        if (was != date) Make(new(at, was.Length, date, at + date.Length, 0));
        LineUp();      // (in a table the column may have another width now)
    }

    // The underline of the dates between two places (the wavy lines of spelling share the box's one underline: cleaning those takes it away).
    private void UnderlineDates(MdLine line, int from, int to)
    {
        foreach (var d in TextDates.In(line))
        {
            if (d.Start >= to || d.Start + d.Length <= from) continue;
            _box.Select(d.Start, d.Length);
            _box.Underline(1);
        }
    }
}
