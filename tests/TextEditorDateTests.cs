using Twin;
using static Twin.Tests.UiThread;

namespace Twin.Tests;

public partial class TextEditorTests
{
    private static bool Underlined(TextEditor e, string word)
    {
        e.Input.Select(e.Input.Text.IndexOf(word, StringComparison.Ordinal), 1);      // (one character: digits have a font of their own)
        bool is_ = e.Input.SelectionFont?.Underline == true;
        e.Input.Select(0, 0);
        return is_;
    }

    [TestMethod] [DataRow(".md")] [DataRow(".txt")] public void Dates_are_underlined_also_while_only_read(string ext) => OnItsThread((editor, _) =>
    {
        Assert.IsTrue(Underlined(editor, "5.3.2026"));
        Assert.IsFalse(Underlined(editor, "from"));
        editor.EndEditing();
        Assert.IsTrue(Underlined(editor, "5.3.2026"));
    }, "from 5.3.2026 on\n", ext);

    [TestMethod] public void A_day_picked_takes_the_place_of_the_date_written_as_it_was() => OnItsThread((editor, path) =>
    {
        var was = TextEditor.ShowCalendar;
        try
        {
            var shown = new List<DateTime>();
            TextEditor.ShowCalendar = (_, _, day, pick) => { shown.Add(day); pick(new DateTime(2027, 11, 17)); };
            editor.Size = new(900, 500);
            var date = TextDates.In(MarkdownStyle.Of(editor.Input.Text))[0];
            var at = editor.Input.GetPositionFromCharIndex(date.Start + 2);
            Assert.AreEqual(date, editor.DateAt(new Point(at.X + 2, at.Y + 8)));
            Assert.IsNull(editor.DateAt(new Point(2, at.Y + 8)));
            editor.PickDate(date);
            Assert.AreEqual(new DateTime(2026, 3, 5), shown[0]);
            Assert.AreEqual("from 17. 11. 2027 on\n", editor.Input.Text);
            Assert.IsTrue(Underlined(editor, "17. 11. 2027"));
            Wait(editor.Save());
            Assert.AreEqual("from 17. 11. 2027 on\r\n", File.ReadAllText(path));

            editor.EndEditing();
            editor.PickDate(TextDates.In(MarkdownStyle.Of(editor.Input.Text))[0]);
            Assert.AreEqual(1, shown.Count, "nothing changes a text that is only read");
        }
        finally { TextEditor.ShowCalendar = was; }
    }, "from 5. 3. 2026 on\r\n", ".md");

    [TestMethod] public void A_new_date_goes_to_the_cursor_written_as_the_keyboard_does() => OnItsThread((editor, _) =>
    {
        var (was, culture) = (TextEditor.ShowCalendar, TextEditor.InputCulture);
        try
        {
            TextEditor.InputCulture = () => System.Globalization.CultureInfo.GetCultureInfo("en-US");
            TextEditor.ShowCalendar = (_, _, day, pick) => { Assert.AreEqual(DateTime.Today, day); pick(new DateTime(2027, 11, 7)); };
            editor.Input.Select(editor.Input.Text.IndexOf("x", StringComparison.Ordinal), 1);
            editor.InsertDate();
            Assert.AreEqual("2026-03-05 and Nov 7, 2027 here\n", editor.Input.Text);
            Assert.AreEqual("2026-03-05 and Nov 7, 2027".Length, editor.Input.SelectionStart);
        }
        finally { (TextEditor.ShowCalendar, TextEditor.InputCulture) = (was, culture); }
    }, "2026-03-05 and x here\n", ".md");

    [TestMethod] public void The_calendar_picks_with_Enter_and_closes_with_Escape() => OnItsThread((_, _) =>
    {
        using var days = new DatePopup.Days();
        DateTime? picked = null; bool closed = false;
        days.Picked += d => picked = d; days.Cancelled += () => closed = true;
        days.SetDate(new DateTime(2026, 3, 5));
        Assert.IsTrue(days.Key(Keys.Enter));
        Assert.AreEqual(new DateTime(2026, 3, 5), picked);
        days.Click(days.PlaceOf(new DateTime(2026, 3, 17)));
        Assert.AreEqual(new DateTime(2026, 3, 17), picked);
        Assert.IsTrue(days.Key(Keys.Right));
        days.Key(Keys.Enter);
        Assert.AreEqual(new DateTime(2026, 3, 6), picked);
        Assert.IsTrue(days.Key(Keys.Escape));
        Assert.IsTrue(closed);
    }, "x\n");
}
