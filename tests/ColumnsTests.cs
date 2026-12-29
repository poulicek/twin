using Twin;

namespace Twin.Tests;

[TestClass]
public class ColumnsTests
{
    private static readonly Func<float, int> Px = v => (int)v;      // 96 dpi
    private const Col All = Col.Ext | Col.Status | Col.Git | Col.Size | Col.Bytes | Col.Date | Col.Time | Col.Attr;
    private static ColumnLayout Fit(Col want, int room, int right = 1000) => ColumnSet.Fit(want, room, ColumnWidths.At(Px), right, Px);

    [TestMethod] public void The_setting_round_trips_and_status_and_git_are_on_unless_said()
    {
        Assert.AreEqual(Col.Ext | Col.Size | Col.Date | Col.Time | Col.Status | Col.Git, ColumnSet.Parse("ext,size,date,time"));
        foreach (var s in new[] { "ext,size,date,time", "bytes,attr,nostatus,nogit", "nostatus" })
            Assert.AreEqual(s, ColumnSet.Write(ColumnSet.Parse(s)));
        Assert.AreEqual("", ColumnSet.Write(Col.Status | Col.Git));
    }

    [TestMethod] public void Which_columns_a_list_wants_depends_on_what_it_shows()
    {
        Assert.AreEqual(All & ~(Col.Status | Col.Git), ColumnSet.Wanted(All, results: false, sections: false, cloud: false, repo: false));
        Assert.AreEqual(All, ColumnSet.Wanted(All, false, false, cloud: true, repo: true));
        Assert.AreEqual(All & ~Col.Ext, ColumnSet.Wanted(All, false, sections: true, true, true));
        Assert.AreEqual(Col.Path | Col.Size | Col.Bytes | Col.Date | Col.Time | Col.Attr, ColumnSet.Wanted(All, results: true, false, true, true));
        Assert.AreEqual(Col.Size | Col.Bytes | Col.Date | Col.Time | Col.Attr, ColumnSet.Wanted(All, results: true, sections: true, true, true));
    }

    [TestMethod] public void Columns_drop_from_the_right_and_nothing_right_of_the_first_that_does_not_fit_is_shown()
    {
        var want = Col.Ext | Col.Size | Col.Date | Col.Time;
        Assert.AreEqual(want, Fit(want, 1000).Shown);
        Assert.AreEqual(Col.Ext | Col.Size, Fit(want, 56 + 74 + 95).Shown);      // Date does not fit, so Time (which would) is out too
        Assert.AreEqual(Col.Ext, Fit(want, 56).Shown); Assert.AreEqual((Col)0, Fit(want, 55).Shown);
    }

    [TestMethod] public void Columns_stand_from_the_right_and_a_hidden_one_takes_no_room()
    {
        var c = Fit(Col.Ext | Col.Size | Col.Time, 1000, right: 500);
        Assert.AreEqual(500 - 52, c.X(Col.Time));
        Assert.AreEqual(500 - 52, c.X(Col.Date));
        Assert.AreEqual(500 - 52 - 74, c.X(Col.Size));
        Assert.AreEqual(500 - 52 - 74 - 56, c.X(Col.Ext));
        Assert.AreEqual(c.X(Col.Ext), c.NameEnd);
        Assert.AreEqual(Col.Ext, c.At(c.NameEnd + 1));
        Assert.AreEqual(Col.Time, c.At(499));
        Assert.IsNull(c.At(500));
    }

    [TestMethod] public void The_path_of_a_hit_takes_what_the_others_leave_over()
    {
        Assert.AreEqual(150 + 100, Fit(Col.Path | Col.Size, 74 + 150 + 100).W(Col.Path));
        Assert.AreEqual(380, Fit(Col.Path | Col.Size, 2000).W(Col.Path));
    }

    [TestMethod] public void Sizes_as_text()
    {
        Entry File(long size) => new() { Name = "a", Size = size };
        Entry Dir(long dirSize, bool drive = false, bool isNew = false) => new() { Name = "d", IsDir = true, IsDrive = drive, IsNew = isNew, DirSize = dirSize, Size = 5 };
        Assert.AreEqual(Native.FormatSize(2048), ColumnSet.SizeText(File(2048), bytes: false));
        Assert.AreEqual(2048.ToString("N0"), ColumnSet.SizeText(File(2048), bytes: true));
        Assert.AreEqual("<DIR>", ColumnSet.SizeText(Dir(-1), false));
        Assert.AreEqual("", ColumnSet.SizeText(Dir(-1), true));
        Assert.AreEqual("", ColumnSet.SizeText(Dir(-1, isNew: true), false));
        Assert.AreEqual("…", ColumnSet.SizeText(Dir(FolderSize.Counting), false));
        Assert.AreEqual("…", ColumnSet.SizeText(Dir(FolderSize.Counting), true));
        Assert.AreEqual(Native.FormatSize(7), ColumnSet.SizeText(Dir(7), false));
        Assert.AreEqual(Native.FormatSize(5), ColumnSet.SizeText(Dir(-1, drive: true), false));
        Assert.AreEqual(Native.FormatSize(5), ColumnSet.SizeText(Dir(-1, drive: true), true));
    }

    [TestMethod] public void A_header_sorts_by_what_its_column_shows() =>
        CollectionAssert.AreEqual(new[] { "name", "ext", "size", "size", "date", "date", "", "", "" }, new Col[] { 0, Col.Ext, Col.Size, Col.Bytes, Col.Date, Col.Time, Col.Status, Col.Git, Col.Path }.Select(ColumnSet.SortKey).ToArray());
}
