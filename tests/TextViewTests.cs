using System.Drawing;
using Twin;

namespace Twin.Tests;

// The text view on its own, without a panel: what a window would hold.
[TestClass]
public class TextViewTests
{
    private static async Task<TextView> Shown(string name, string content)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + name);
        File.WriteAllText(path, content);
        var v = new TextView { Size = new Size(400, 200) };
        SynchronizationContext.SetSynchronizationContext(null);      // (the control set up a message loop's context, which a test does not pump)
        await v.Open(path);
        using var bmp = new Bitmap(v.Width, v.Height);
        v.DrawToBitmap(bmp, v.ClientRectangle);
        File.Delete(path);
        return v;
    }

    [TestMethod] public async Task Shows_a_file_and_scrolls_it_within_its_ends()
    {
        using var v = await Shown(".txt", string.Join('\n', Enumerable.Range(1, 100)));
        Assert.AreEqual("100 lines", v.Info);
        v.Page(-1); Assert.AreEqual(0, v.Offset);
        v.Page(1); Assert.IsTrue(v.Offset > 0);
        v.ToEnd(true); int end = v.Offset;
        v.Page(1); Assert.AreEqual(end, v.Offset);
        v.ToEnd(false); Assert.AreEqual(0, v.Offset);
    }

    [TestMethod] public async Task A_long_file_is_cut_after_its_first_lines()
    {
        using var v = await Shown(".md", string.Concat(Enumerable.Repeat("- x\n", TextView.MaxLines + 10)));
        Assert.AreEqual("the beginning only", v.Info);
    }
}
