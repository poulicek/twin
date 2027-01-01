using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// What an F5 / F6 or a paste will do, before any dialog or disk: CopyPlan.
[TestClass]
public sealed class CopyPlanTests
{
    private static Entry F(string name, bool dir = false) { var e = new Entry(); e.Rename(name); e.IsDir = dir; return e; }
    private static OnlineItem Net(string path) => new(path, false, default);

    [TestMethod] public void What_came_of_it_is_said_with_what_was_skipped_and_numbered()
    {
        Assert.AreEqual("3 copied, 2 skipped (already there)", CopyPlan.Summary(false, 3, 2, 0));
        Assert.AreEqual("Cancelled: 3 moved, 0 skipped (already there), 1 under a numbered name, 2 failed, 4 left", CopyPlan.Summary(true, 3, 0, 1, 2, 4, true));
    }

    // ---- groups, names, engines ----

    [TestMethod] public void Items_with_no_folder_and_their_own_names_are_one_plain_group_for_the_shell()
    {
        var g = CopyPlan.Groups(new[] { @"C:\a\1.txt", @"C:\a\2.txt" }, new[] { "1.txt", "2.txt" }, new[] { "", "" }, new[] { "1.txt", "2.txt" }, @"D:\x", false, false).Single();
        Assert.IsTrue(g.Plain); Assert.AreEqual(CopyPlan.Engine.Shell, g.Engine); Assert.AreEqual(@"D:\x", g.To); Assert.IsNull(g.Make); CollectionAssert.AreEqual(new[] { 0, 1 }, g.At.ToArray());
    }

    [TestMethod] public void A_new_name_makes_the_group_not_plain_and_the_shell_gets_the_names()
    {
        var g = CopyPlan.Groups(new[] { @"C:\a\1.txt", @"C:\a\2.txt" }, new[] { "1.txt", "2.txt" }, new[] { "", "" }, new[] { "1.txt", "b.txt" }, @"D:\x", false, false).Single();
        Assert.IsFalse(g.Plain); Assert.AreEqual(CopyPlan.Engine.ShellAs, g.Engine); CollectionAssert.AreEqual(new[] { "1.txt", "b.txt" }, g.Names);
    }

    [TestMethod] public void Items_for_different_folders_are_one_group_each_in_the_order_the_folders_appear()
    {
        var g = CopyPlan.Groups(new[] { "a", "b", "c" }, new[] { "a", "b", "c" }, new[] { "2024", "2023", "2024" }, new[] { "a", "b", "c" }, @"D:\x", false, false);
        CollectionAssert.AreEqual(new[] { "2024", "2023" }, g.Select(x => x.Dir).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 2 }, g[0].At.ToArray()); CollectionAssert.AreEqual(new[] { "a", "c" }, g[0].Paths); Assert.AreEqual(@"D:\x\2024", g[0].To);
        Assert.IsTrue(g.All(x => !x.Plain));      // (a folder makes a group not plain even with their own names)
        Assert.AreEqual(@"D:\x\2023", g[1].Make!.Path); Assert.IsFalse(g[1].Make!.Online);
    }

    [TestMethod] public void Folders_differing_in_case_are_one_group()
    {
        Assert.HasCount(1, CopyPlan.Groups(new[] { "a", "b" }, new[] { "a", "b" }, new[] { "Docs", "docs" }, new[] { "a", "b" }, @"D:\x", false, false));
    }

    [TestMethod] public void An_archive_or_an_online_service_on_either_side_means_Transfer_and_As_ZIP_means_Pack()
    {
        Assert.AreEqual(CopyPlan.Engine.Carry, CopyPlan.EngineFor(false, true, true)); Assert.AreEqual(CopyPlan.Engine.Carry, CopyPlan.EngineFor(false, true, false));
        Assert.AreEqual(CopyPlan.Engine.Shell, CopyPlan.EngineFor(false, false, true)); Assert.AreEqual(CopyPlan.Engine.ShellAs, CopyPlan.EngineFor(false, false, false));
        foreach (var cloud in new[] { true, false }) foreach (var plain in new[] { true, false }) Assert.AreEqual(CopyPlan.Engine.Pack, CopyPlan.EngineFor(true, cloud, plain));
    }

    [TestMethod] public void Folders_below_an_online_root_are_made_by_the_service_with_every_part()
    {
        var g = CopyPlan.Groups(new[] { "a" }, new[] { "a" }, new[] { @"x\y" }, new[] { "a" }, @"onedrive:\r", true, true).Single();
        Assert.AreEqual(CopyPlan.Engine.Carry, g.Engine); Assert.IsTrue(g.Make!.Online); Assert.AreEqual(@"onedrive:\r", g.Make.Root); CollectionAssert.AreEqual(new[] { "x", "y" }, g.Make.Parts);
        Assert.AreEqual(OnlinePath.Join(@"onedrive:\r", @"x\y"), g.To);
    }

    [TestMethod] public void The_archive_of_As_ZIP_has_its_folder_name_and_place_by_where_it_goes()
    {
        var disk = CopyPlan.AsZip(@"D:\x", @"sub\out.zip", true, false);
        Assert.AreEqual("sub", disk.Dir); Assert.AreEqual("out.zip", disk.Name); Assert.AreEqual(@"D:\x\sub", disk.Into); Assert.AreEqual(@"D:\x\sub", disk.Make!.Path);
        var root = CopyPlan.AsZip(@"D:\x", "out.zip", true, false); Assert.AreEqual(@"D:\x", root.Into); Assert.AreEqual(@"D:\x", root.Make!.Path);
        var cloud = CopyPlan.AsZip(@"onedrive:\r", @"a\out.zip", false, true); Assert.AreEqual(OnlinePath.Join(@"onedrive:\r", "a"), cloud.Into); Assert.IsTrue(cloud.Make!.Online);
        var cloudRoot = CopyPlan.AsZip(@"onedrive:\r", "out.zip", false, true); Assert.AreEqual(@"onedrive:\r", cloudRoot.Into); Assert.IsNull(cloudRoot.Make);
    }

    // ---- folder to folder: names the shell is given ----

    [TestMethod] public void Two_items_of_one_name_arrive_one_as_name_2_and_the_next_as_name_3()
    {
        var (first, again) = CopyPlan.ShellBatches(new[] { @"C:\a\x.txt", @"C:\b\x.txt", @"C:\c\x.txt", @"C:\c\y.txt" }, _ => false, n => n == "x (2).txt");
        CollectionAssert.AreEqual(new[] { @"C:\a\x.txt", @"C:\c\y.txt" }, first);
        CollectionAssert.AreEqual(new[] { (@"C:\b\x.txt", "x (3).txt"), (@"C:\c\x.txt", "x (4).txt") }, again);      // (2 is taken there already)
    }

    [TestMethod] public void A_folder_of_a_taken_name_gets_the_number_before_nothing()
    {
        var (_, again) = CopyPlan.ShellBatches(new[] { @"C:\a\d.v1", @"C:\b\d.v1" }, p => true, _ => false);
        Assert.AreEqual("d.v1 (2)", again.Single().Name);
    }

    [TestMethod] public void Names_that_stay_go_together_and_the_others_one_by_one()
    {
        var (keep, other) = CopyPlan.ShellNames(new[] { @"C:\a\1.txt", @"C:\a\2.txt" }, new[] { "1.txt", "b.txt" }, false);
        CollectionAssert.AreEqual(new[] { @"C:\a\1.txt" }, keep); CollectionAssert.AreEqual(new[] { (@"C:\a\2.txt", "b.txt") }, other);
    }

    [TestMethod] public void A_move_leaves_out_what_lies_inside_another_moved_folder()
    {
        var (keep, other) = CopyPlan.ShellNames(new[] { @"C:\a", @"C:\a\x.txt", @"C:\a\y.txt" }, new[] { "a", "x.txt", "z.txt" }, true);
        CollectionAssert.AreEqual(new[] { @"C:\a" }, keep); Assert.IsEmpty(other);
        (keep, other) = CopyPlan.ShellNames(new[] { @"C:\a", @"C:\a\y.txt" }, new[] { "a", "z.txt" }, false);      // (a copy takes both)
        Assert.HasCount(1, other);
    }

    [TestMethod] public void A_new_name_never_merges_into_a_folder_or_covers_a_file_with_a_folder()
    {
        Assert.IsTrue(CopyPlan.NameTaken(true, true, false)); Assert.IsTrue(CopyPlan.NameTaken(false, true, true));
        Assert.IsFalse(CopyPlan.NameTaken(false, true, false)); Assert.IsFalse(CopyPlan.NameTaken(false, false, true));
    }

    // ---- paste ----

    [TestMethod] public void Only_an_online_item_is_copied_next_to_itself_the_rest_goes_the_usual_way()
    {
        var items = new[] { Net(@"onedrive:\x\a.jpg"), Net(@"C:\x\b.jpg"), Net(@"onedrive:\y\c.jpg") };
        var (dup, rest) = CopyPlan.NextToOriginal(items, @"onedrive:\x", false);
        CollectionAssert.AreEqual(new[] { @"onedrive:\x\a.jpg" }, dup.Select(i => i.Path).ToArray());
        CollectionAssert.AreEquivalent(new[] { @"C:\x\b.jpg", @"onedrive:\y\c.jpg" }, rest.Select(i => i.Path).ToArray());
        (dup, rest) = CopyPlan.NextToOriginal(items, @"onedrive:\x", true); Assert.IsEmpty(dup); Assert.HasCount(3, rest);      // (a move there does the usual: nothing)
        (dup, rest) = CopyPlan.NextToOriginal(new[] { Net(@"C:\x\b.jpg") }, @"C:\x", false); Assert.IsEmpty(dup); Assert.HasCount(1, rest);
    }

    [TestMethod] public void A_paste_is_carried_by_Transfer_when_a_place_or_the_clipboard_is_online_or_an_archive()
    {
        Assert.IsFalse(CopyPlan.PasteCarried(false, false, false));
        Assert.IsTrue(CopyPlan.PasteCarried(true, false, false)); Assert.IsTrue(CopyPlan.PasteCarried(false, true, false)); Assert.IsTrue(CopyPlan.PasteCarried(false, false, true));
    }

    [TestMethod] public void After_a_paste_what_was_not_done_stays_cut()
    {
        Assert.IsEmpty(CopyPlan.StillCutAfterShell(true, new[] { "a", "b" }, _ => true));
        CollectionAssert.AreEqual(new[] { "b" }, CopyPlan.StillCutAfterShell(false, new[] { "a", "b" }, p => p == "b"));      // (a is not there any more)
        Assert.IsEmpty(CopyPlan.StillCutAfterShell(false, new[] { "a" }, _ => false));
        var r = new Transfer.Result(); Assert.IsEmpty(CopyPlan.StillCutAfterTransfer(r));
        r.Left.Add(Net(@"onedrive:\x\a")); CollectionAssert.AreEqual(new[] { @"onedrive:\x\a" }, CopyPlan.StillCutAfterTransfer(r));
    }

    // ---- what is said ----

    [TestMethod] public void The_texts_of_the_dialogs()
    {
        Assert.AreEqual("this item", CopyPlan.Count(new[] { F("a") })); Assert.AreEqual("2 items", CopyPlan.Count(new[] { F("a"), F("b") }));
        Assert.AreEqual("Move this item to the other panel:", CopyPlan.Question(true, new[] { F("a") })); Assert.AreEqual("Copy 2 items to the other panel:", CopyPlan.Question(false, new[] { F("a"), F("b") }));
        Assert.AreEqual("▸ d\n   f", CopyPlan.Names(new[] { F("d", true), F("f") }));
        Assert.AreEqual("\n… and 1 more".Length, CopyPlan.Names(Enumerable.Range(0, 7).Select(i => F("n" + i)).ToList()).Length - CopyPlan.Names(Enumerable.Range(0, 6).Select(i => F("n" + i)).ToList()).Length);
        Assert.AreEqual("Q\n\nThis file already exists there:\n\n   a.txt", CopyPlan.ClashQuestion(new[] { "a.txt" }, "Q"));
        StringAssert.StartsWith(CopyPlan.ClashQuestion(new[] { "a", "b" }, null), "2 files already exist there:");
        Assert.AreEqual("1 item(s) had a problem:\n\n   a: bad", CopyPlan.Problems(new[] { ("a", "bad") }));
        Assert.AreEqual("Cut 2 item(s) from OneDrive", CopyPlan.OnClipboard(true, 2, "OneDrive")); Assert.AreEqual("Copied 1 item(s)", CopyPlan.OnClipboard(false, 1, null));
        Assert.AreEqual("3 item(s) copied", CopyPlan.Copied(3));
    }

    [TestMethod] public void A_copy_next_to_the_original_gets_the_first_free_name()
    {
        var taken = new HashSet<string> { "a - Copy.txt" };
        Assert.AreEqual("a - Copy (2).txt", CopyPlan.CopyName("a.txt", false, taken.Contains));
        Assert.AreEqual("v1.2 - Copy", CopyPlan.CopyName("v1.2", true, taken.Contains));
        Assert.AreEqual(".gitignore - Copy", CopyPlan.CopyName(".gitignore", false, taken.Contains));      // all ending: not " - Copy.gitignore"
    }
}
