using Twin;

namespace Twin.Tests;

[TestClass]
public class TextZoomTests
{
    [TestMethod] public void Steps_are_ten_percent_and_stop_at_the_ends()
    {
        Assert.AreEqual(110, TextZoom.Step(100, 1));
        Assert.AreEqual(80, TextZoom.Step(100, -2));
        Assert.AreEqual(TextZoom.Most, TextZoom.Step(TextZoom.Most, 1));
        Assert.AreEqual(TextZoom.Least, TextZoom.Step(TextZoom.Least, -1));
    }

    [TestMethod] public void Small_turns_of_the_wheel_add_up_and_turning_back_starts_anew()
    {
        int rest = 0;
        Assert.AreEqual(0, TextZoom.Turned(ref rest, 60));
        Assert.AreEqual(1, TextZoom.Turned(ref rest, 60));
        Assert.AreEqual(-2, TextZoom.Turned(ref rest, -240));
        Assert.AreEqual(0, TextZoom.Turned(ref rest, 100));
        Assert.AreEqual(0, TextZoom.Turned(ref rest, -30));
        Assert.AreEqual(-1, TextZoom.Turned(ref rest, -90));
    }
}
