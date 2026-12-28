using System.Runtime.InteropServices;

namespace Twin.Tests;

// The lists under a field: what the mouse does to their rows, whichever list it is.
[TestClass]
[DoNotParallelize]
public class SuggestPopupTests
{
    [STATestMethod]
    public void The_row_under_the_mouse_is_lit_taken_or_forgotten()
    {
        var renaming = new RenamePopup { Fixed = 1 };
        renaming.SetState([], -1, [], 0, "", ["always there", "remembered"]);
        var making = new NewPopup();
        making.SetItems([new() { Label = "always there" }, new() { Label = "remembered", Pattern = "[D]" }], -1);
        foreach (SuggestPopup list in new SuggestPopup[] { renaming, making })
            using (list)
            {
                list.Size = new Size(400, 100);
                int row = PopupForm.Row * list.DeviceDpi / 96, top = 6 * list.DeviceDpi / 96;
                Point first = new(200, top + row / 2), second = new(200, first.Y + row);
                int picked = -1, forgotten = -1;
                list.Picked += i => picked = i;
                list.Forget += i => forgotten = i;
                void Mouse(int message, Point p) => SendMessageW(list.Handle, message, 0, p.Y << 16 | p.X);
                Color Ground(Point p) { using var seen = new Bitmap(list.Width, list.Height); list.DrawToBitmap(seen, list.ClientRectangle); return seen.GetPixel(p.X + 100, p.Y); }

                Assert.AreEqual(PopupForm.Ground.ToArgb(), Ground(second).ToArgb());
                Mouse(0x200, second);
                Assert.AreEqual(PopupForm.Hot.ToArgb(), Ground(second).ToArgb(), "lit");
                Assert.AreEqual(PopupForm.Ground.ToArgb(), Ground(first).ToArgb());
                Mouse(0x2A3 /* WM_MOUSELEAVE */, default);
                Assert.AreEqual(PopupForm.Ground.ToArgb(), Ground(second).ToArgb(), "the mouse gone, no more");

                Mouse(0x201, second);
                Assert.AreEqual((1, -1), (picked, forgotten));
                var cross = new Point(list.Width - 20 * list.DeviceDpi / 96, second.Y);
                Mouse(0x201, cross);
                Assert.AreEqual((1, 1), (picked, forgotten));
                Mouse(0x201, cross with { Y = first.Y });
                Assert.AreEqual((0, 1), (picked, forgotten), "no × on a row that is always there");
            }
    }

    [DllImport("user32.dll")] private static extern nint SendMessageW(nint h, int message, nint w, nint l);
}
