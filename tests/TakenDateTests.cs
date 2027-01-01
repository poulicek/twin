using System.Drawing;
using System.Drawing.Imaging;

namespace Twin.Tests;

// The day a picture was taken, in real files: written and read by Windows, checked against what stands in the file.
[TestClass]
public class TakenDateTests
{
    private static readonly DateTime Winter = new(2020, 1, 6, 7, 8, 9), Summer = new(2021, 7, 6, 23, 30, 9);

    internal static void Picture(string path, ImageFormat format, DateTime? taken = null)
    {
        using (var b = new Bitmap(40, 30)) { using (var g = Graphics.FromImage(b)) { g.Clear(Color.Navy); g.FillEllipse(Brushes.Orange, 5, 5, 20, 15); } b.Save(path, format); }
        if (taken is { } t) TakenDate.Write(path, t);
    }
    private static Entry E(string name, DateTime created = default, DateTime taken = default, DateTime time = default) { var e = new Entry { Created = created, Taken = taken, Time = time }; e.Rename(name); return e; }

    private static void In(Action<string> test) { var dir = TestFiles.NewDir(); try { test(dir); } finally { Directory.Delete(dir, true); } }

    [TestMethod] public void It_is_written_as_the_clock_of_the_camera_and_the_picture_stays() => In(dir =>
    {
        static string Pixels(string f) { using var b = new Bitmap(f); return string.Join(",", from x in Enumerable.Range(0, 40) from y in Enumerable.Range(0, 30) select b.GetPixel(x, y).ToArgb()); }
        foreach (var (name, format) in new[] { ("a.jpg", ImageFormat.Jpeg), ("a.png", ImageFormat.Png), ("a.tif", ImageFormat.Tiff) })
            foreach (var day in new[] { Winter, Summer })
            {
                var f = Path.Combine(dir, name); Picture(f, format); Assert.AreEqual(default, TakenDate.Read(f), name); var was = Pixels(f);
                TakenDate.Write(f, day); Assert.AreEqual(day, TakenDate.Read(f), name); Assert.AreEqual(was, Pixels(f), name);
                if (name != "a.jpg") continue;
                using var b = new Bitmap(f); Assert.AreEqual(day.ToString("yyyy:MM:dd HH:mm:ss"), System.Text.Encoding.ASCII.GetString(b.GetPropertyItem(0x9003)!.Value!).TrimEnd('\0'), "what other programs read");
            }
    });

    [TestMethod] public void A_kind_that_keeps_none_is_refused_and_has_none() => In(dir =>
    {
        var f = Path.Combine(dir, "a.gif"); Picture(f, ImageFormat.Gif);
        Assert.Throws<IOException>(() => TakenDate.Write(f, Summer)); Assert.AreEqual(default, TakenDate.Read(f));
        File.WriteAllText(Path.Combine(dir, "b.jpg"), "no picture"); Assert.AreEqual(default, TakenDate.Read(Path.Combine(dir, "b.jpg"))); Assert.AreEqual(default, TakenDate.Read(Path.Combine(dir, "none.jpg")));
    });

    [TestMethod] public void Changing_it_sets_the_date_of_creation_too_and_keeps_that_of_the_last_change() => In(dir =>
    {
        var f = Path.Combine(dir, "a.jpg"); Picture(f, ImageFormat.Jpeg, Winter); var last = new DateTime(2022, 2, 3, 4, 5, 6);
        CreatedDate.Set(f, Summer, last, taken: true);
        Assert.AreEqual((Summer, Summer, last), (TakenDate.Read(f), File.GetCreationTime(f), File.GetLastWriteTime(f)));
        CreatedDate.Set(f, Winter, last); Assert.AreEqual((Summer, Winter), (TakenDate.Read(f), File.GetCreationTime(f)), "the date of creation alone");
    });

    [TestMethod] public void The_day_taken_goes_before_the_day_created()
    {
        Assert.AreEqual(Winter, TakenDate.Made(E("a.jpg", Summer, Winter, Summer))); Assert.AreEqual(Winter, TakenDate.Made(E("a.jpg", Winter, default, Summer))); Assert.AreEqual(Summer, TakenDate.Made(E("a.jpg", time: Summer)));
        Assert.IsTrue(PlainList.Order(E("a.jpg", Summer, Winter), E("b.jpg", Winter.AddDays(1))) < 0);
        string X(string mask, Entry e) => RenameMask.Expand(mask, e, "", 0);
        Assert.AreEqual("2020-01-06 2021", X("[DT] [DC:yyyy]", E("a.jpg", Summer, Winter))); Assert.AreEqual("2021", X("[DT:yyyy]", E("a.txt", Summer)));
        Assert.IsTrue(TakenDate.In("x [dt:yyyy]")); Assert.IsFalse(TakenDate.In("[DC] [D]")); Assert.IsFalse(RenameMask.NewVars.Any(v => v.Token == "[DT]"));
    }

    [TestMethod] public void A_name_that_asks_for_it_reads_the_files() => In(dir =>
    {
        Picture(Path.Combine(dir, "a.jpg"), ImageFormat.Jpeg, Winter);
        var s = new TransferSession(new([E("a.jpg", Summer)], @"D:\x", "", "", [], [], PathOf: e => Path.Combine(dir, e.Name)));
        s.Typed(@"[DT:yyyy]\[Name].[E]", 0, 0); Assert.AreEqual(@"2020\a.jpg", s.Commit().Result!.Path(0));
        var r = EditSession.RenameOneItem(new([E("a.jpg", Summer)], _ => dir, e => Path.Combine(dir, e.Name), () => null, [], []));
        r.Typed("[DT].[E]", 0, 0); Assert.AreEqual("2020-01-06.jpg", ((EditSession.RenameOne)r.Commit()).NewName);
    });

    [TestMethod] public void Many_files_get_it_as_their_date_of_creation() => In(dir =>
    {
        string P(string n) => Path.Combine(dir, n); var last = new DateTime(2022, 2, 3, 4, 5, 6);
        Picture(P("a.jpg"), ImageFormat.Jpeg, Winter); Picture(P("b.png"), ImageFormat.Png, Summer); Picture(P("c.png"), ImageFormat.Png); Picture(P("d.jpg"), ImageFormat.Jpeg, Summer);
        File.SetCreationTime(P("d.jpg"), Summer); File.SetLastWriteTime(P("a.jpg"), last); var bytes = File.ReadAllBytes(P("a.jpg"));
        var plan = TakenDate.Look(new[] { "a.jpg", "b.png", "c.png", "d.jpg" }.Select(P));
        Assert.AreEqual((2, 1, 1), (plan.Files.Count, plan.None, plan.Same)); StringAssert.Contains(plan.Question, "2 files"); StringAssert.Contains(plan.Question, "1 file has no date taken"); Assert.IsNull(plan.Nothing);
        var (done, problem) = TakenDate.Carry(plan); Assert.IsNull(problem); Assert.HasCount(2, done);
        Assert.AreEqual((Winter, Summer, last), (File.GetCreationTime(P("a.jpg")), File.GetCreationTime(P("b.png")), File.GetLastWriteTime(P("a.jpg")))); CollectionAssert.AreEqual(bytes, File.ReadAllBytes(P("a.jpg")));
        StringAssert.StartsWith(TakenDate.Look([P("a.jpg")]).Nothing, "Already"); Assert.AreEqual("No date taken in this file", TakenDate.Look([P("c.png")]).Nothing);
        File.Delete(P("a.jpg")); (done, problem) = TakenDate.Carry(plan); Assert.HasCount(1, done, "the others go on"); StringAssert.StartsWith(problem, "a.jpg: ");
    });

    [TestMethod] public void The_list_read_again_keeps_what_is_known_of_unchanged_files()
    {
        var l = new PaneList(); var old = E("a.jpg", Summer, Winter, Summer); old.TakenKnown = true; l.Show([old], null);
        var same = E("a.jpg", Summer, default, Summer); l.Renew([same]); Assert.AreEqual(Winter, same.Taken); Assert.IsTrue(same.TakenKnown);
        var changed = E("a.jpg", Summer, default, Summer.AddDays(1)); l.Renew([changed]); Assert.IsFalse(changed.TakenKnown);
    }

    [TestMethod] public void An_online_drive_tells_the_clock_of_the_camera()
    { Assert.AreEqual(Winter, TakenDate.Parse("2020:01:06 07:08:09")); Assert.AreEqual(default, TakenDate.Parse("0000:00:00 00:00:00")); Assert.AreEqual(default, TakenDate.Parse("")); }
}
