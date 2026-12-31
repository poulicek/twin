using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Twin.Tests;

[TestClass]
public class PadNoteTests
{
    private static readonly Rectangle Work = new(0, 0, 1000, 800);

    [TestMethod] public void It_comes_out_of_the_upper_right_corner_of_the_pad_and_stays_on_the_screen()
    {
        Assert.AreEqual(new Rectangle(500, 100, 300, 200), PadNote.Start(new(200, 100, 600, 500), new(300, 200), Work));
        Assert.AreEqual(new Rectangle(700, 600, 300, 200), PadNote.Start(new(600, 700, 600, 500), new(300, 200), Work));
        Assert.AreEqual(new Rectangle(0, 0, 300, 200), PadNote.Start(new(-500, -20, 600, 500), new(300, 200), Work));
    }

    [TestMethod] public void The_pad_goes_back_to_its_place_or_along_with_the_note()
    {
        Rectangle pad = new(200, 100, 600, 500), start = new(500, 100, 300, 200);
        Assert.AreEqual(pad, PadNote.Back(pad, start, start, Work));
        Assert.AreEqual(pad, PadNote.Back(pad, start, new(400, 100, 400, 350), Work), "only larger");
        Assert.AreEqual(new Rectangle(150, 130, 600, 500), PadNote.Back(pad, start, new(450, 130, 300, 200), Work));
        Assert.AreEqual(new Rectangle(0, 300, 600, 500), PadNote.Back(pad, start, new(0, 600, 300, 200), Work), "kept on the screen");
        Rectangle beyond = new(-50, 100, 600, 500);
        Assert.AreEqual(beyond, PadNote.Back(beyond, start, start, Work), "exactly where it was");
    }

    // As much as text needs (WCAG AA).
    [TestMethod] public void Its_text_is_readable_on_the_paper_and_on_the_strip()
    {
        foreach (var dark in new[] { true, false })
        {
            var p = new Palette();
            PadNote.Tint(p, dark);
            foreach (var ink in new[] { p.Text, p.Dim })
                foreach (var paper in new[] { p.Back, PadNote.Strip(dark) })
                    Assert.IsTrue(Contrast(ink, paper) >= 4.5, $"{dark} {ink} {paper} {Contrast(ink, paper):0.0}");
        }
    }

    [TestMethod] public void The_accent_under_the_white_words_of_a_button_stays_and_links_are_lighter_on_dark_paper()
    {
        foreach (var dark in new[] { true, false })
        {
            var p = new Palette { Accent = Color.Navy, Link = Color.Navy, AccentText = Color.SkyBlue };
            PadNote.Tint(p, dark);
            Assert.AreEqual((Color.Navy, dark ? Color.SkyBlue : Color.Navy), (p.Accent, p.Link));
        }
    }

    private static double Contrast(Color a, Color b)
    {
        static double One(byte v) { double c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        static double Light(Color c) => 0.2126 * One(c.R) + 0.7152 * One(c.G) + 0.0722 * One(c.B) + 0.05;
        return Math.Max(Light(a), Light(b)) / Math.Min(Light(a), Light(b));
    }
}
