using System.Drawing;

namespace Twin.Tests;

[TestClass]
public class ScrollMarksTests
{
    [TestMethod] public void Marks_that_touch_are_one_and_the_nearest_place_is_found()
    {
        var marks = new ScrollMarks<string>();
        marks.Add(new(0, 10, 4, 6), false, "a");
        marks.Add(new(0, 13, 4, 6), false, "b");
        marks.Add(new(0, 16, 4, 6), true, "other colour");
        marks.Add(new(0, 60, 4, 6), true, "far");
        CollectionAssert.AreEqual(new[] { (new Rectangle(0, 10, 4, 9), false), (new Rectangle(0, 16, 4, 6), true), (new Rectangle(0, 60, 4, 6), true) }, marks.Marks);
        Assert.IsTrue(marks.At(17, 2, out var place, out int middle));
        Assert.AreEqual(("b", 16), (place, middle));
        Assert.IsFalse(marks.At(40, 2, out _, out _));
    }

    [TestMethod] public void Of_more_places_than_rows_only_those_a_row_apart_are_taken()
    {
        int[] at = [0, 1, 2, 50, 51, 99];
        CollectionAssert.AreEqual(new[] { 0, 3, 5 }, ScrollMarks<int>.Apart(at.Length, i => at[i], 100, 4).ToArray());
        Assert.HasCount(at.Length, ScrollMarks<int>.Apart(at.Length, i => at[i], 100, 10).ToList());
    }
}
