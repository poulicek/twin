using System.Drawing;
using System.Windows.Forms;
using Twin;

namespace Twin.Tests;

[TestClass]
public class ViewZoomTests
{
    [TestMethod] public void Steps_are_ten_percent_and_never_go_below_100()
    {
        Assert.AreEqual(110, ViewZoom.Step(100, 1));
        Assert.AreEqual(100, ViewZoom.Step(100, -2));
        Assert.AreEqual(ViewZoom.Most, ViewZoom.Step(ViewZoom.Most, 1));
        Assert.AreEqual(ViewZoom.Least, ViewZoom.Step(ViewZoom.Least, -1));
    }

    [TestMethod] public void Small_turns_of_the_wheel_add_up_and_turning_back_starts_anew()
    {
        int rest = 0;
        Assert.AreEqual(0, ViewZoom.Turned(ref rest, 60));
        Assert.AreEqual(1, ViewZoom.Turned(ref rest, 60));
        Assert.AreEqual(-2, ViewZoom.Turned(ref rest, -240));
        Assert.AreEqual(0, ViewZoom.Turned(ref rest, 100));
        Assert.AreEqual(0, ViewZoom.Turned(ref rest, -30));
        Assert.AreEqual(-1, ViewZoom.Turned(ref rest, -90));
    }

    [TestMethod] public void The_keys_of_the_zoom()
    {
        Assert.AreEqual(160, ViewZoom.Press(Keys.Control | Keys.Oemplus, 150));
        Assert.AreEqual(140, ViewZoom.Press(Keys.Control | Keys.Subtract, 150));
        Assert.AreEqual(100, ViewZoom.Press(Keys.Control | Keys.D0, 150));
        Assert.AreEqual(100, ViewZoom.Press(Keys.Control | Keys.OemMinus, 100));
        Assert.AreEqual(85, ViewZoom.Press(Keys.Control | Keys.D0, 120, 85, 60));
        Assert.AreEqual(60, ViewZoom.Press(Keys.Control | Keys.Subtract, 65, 85, 60));
        Assert.IsNull(ViewZoom.Press(Keys.Oemplus, 150));
        Assert.IsNull(ViewZoom.Press(Keys.Control | Keys.D1, 150));
    }

    private static readonly Rectangle View = new(10, 20, 400, 300);
    private static readonly Size Fit = new(400, 200);

    [TestMethod] public void A_picture_lies_in_the_middle_and_its_edges_stay_out_of_the_view()
    {
        Assert.AreEqual(new Rectangle(10, 70, 400, 200), ViewZoom.Place(View, Fit, 100, new(0.9f, 0.1f)));      // (all of it is seen: it does not move)
        Assert.IsFalse(ViewZoom.Cut(View.Size, Fit, 100));
        Assert.IsTrue(ViewZoom.Cut(View.Size, Fit, 110));
        Assert.AreEqual(new Rectangle(-190, -30, 800, 400), ViewZoom.Place(View, Fit, 200, ViewZoom.Middle));
        Assert.AreEqual(new Rectangle(10, 20, 800, 400), ViewZoom.Place(View, Fit, 200, new(0, 0)));
        Assert.AreEqual(View.Right, ViewZoom.Place(View, Fit, 200, new(1, 1)).Right);
    }

    [TestMethod] public void Pushing_a_picture_moves_it_with_the_mouse()
    {
        var c = ViewZoom.Moved(View.Size, Fit, 200, ViewZoom.Middle, 30, -20);
        Assert.AreEqual(new Rectangle(-160, -50, 800, 400), ViewZoom.Place(View, Fit, 200, c));
        c = ViewZoom.Moved(View.Size, Fit, 200, c, 5000, 0);
        Assert.AreEqual(View.X, ViewZoom.Place(View, Fit, 200, c).X);
    }

    [TestMethod] public void What_is_under_the_mouse_stays_there()
    {
        var at = new Point(300, 200);
        var before = ViewZoom.Place(View, Fit, 200, ViewZoom.Middle);
        var after = ViewZoom.Place(View, Fit, 300, ViewZoom.Around(View, Fit, 200, 300, ViewZoom.Middle, at));
        Assert.AreEqual((at.X - before.X) / 800.0, (at.X - after.X) / 1200.0, 0.002);
        Assert.AreEqual((at.Y - before.Y) / 400.0, (at.Y - after.Y) / 600.0, 0.004);
    }
}
