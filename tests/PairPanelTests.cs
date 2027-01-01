using System.Reflection;

namespace Twin.Tests;

// A plain list of everything and, in the other panel, the preview of what its cursor is on: the tiles of the folder for ".." (PaneView.Pair, Enter).
[TestClass]
[DoNotParallelize]
public class PairPanelTests
{
    private const BindingFlags Inside = BindingFlags.NonPublic | BindingFlags.Instance;
    private static string Names(PaneView p) => string.Join(" ", p.Items.Select(x => x.Name));
    private static void Select(PaneView p, string name) => typeof(PaneView).GetMethod("SelectByName", Inside)!.Invoke(p, [name]);
    private static void Press(PaneView p, Keys key) { typeof(PaneView).GetMethod("HandleKey", Inside)!.Invoke(p, [key]); UiThread.Settle(); }

    // l is at `own` (one text), r shows the tiles of `dir`: a.png, b.png, c.txt and the folders sub (d.png) and empty.
    private static void With(Action<PaneView, PaneView, string, string> test) => UiThread.Run(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "mp" + Guid.NewGuid().ToString("N"));
        string dir = Path.Combine(root, "pics"), own = Path.Combine(root, "own");
        try
        {
            typeof(Thumbnails).GetField("_ui", Inside)!.SetValue(Thumbnails.Shared, SynchronizationContext.Current);
            foreach (var d in new[] { Path.Combine(dir, "sub"), Path.Combine(dir, "empty"), own }) Directory.CreateDirectory(d);
            foreach (var f in new[] { "a.png", "b.png", @"sub\d.png" }) { using var picture = new Bitmap(40, 30); picture.Save(Path.Combine(dir, f)); }
            File.WriteAllText(Path.Combine(dir, "c.txt"), "c"); File.WriteAllText(Path.Combine(own, "x.txt"), "x");
            using var w = new Unseen { Width = 1200, Height = 500 };
            var l = new PaneView { Bounds = new(0, 0, 250, 450) }; var r = new PaneView { Bounds = new(255, 0, 900, 450) };
            l.Across = () => r; r.Across = () => l;
            w.Controls.Add(l); w.Controls.Add(r); w.Show();
            l.Navigate(own, "x.txt"); r.Navigate(dir, "b.png");
            UiThread.Until(() => l.Current?.Name == "x.txt" && r.Current?.Name == "b.png", "listed");
            r.ToggleTiles(); UiThread.Until(() => r.Tiles, "tiles");
            Assert.IsFalse(r.InPair, "the button only turns its own panel into tiles");
            test(l, r, dir, own);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    });

    private const string All = ".. empty sub a.png b.png c.txt", Pics = ".. empty sub a.png b.png";
    private static void Filter(PaneView p, int i) { p.Refresh(); var chip = ((List<(string, Rectangle R)>)typeof(PaneView).GetMethod("FilterChips", Inside)!.Invoke(p, null)!)[i].R; p.DebugClick(chip.X + 5, chip.Y + 5); UiThread.Settle(); }
    private static void Begin(PaneView l, PaneView r, string dir) { r.ToggleLarge(); UiThread.Until(() => l.Path == dir, "the folders of the tiles"); UiThread.Settle(); Assert.AreEqual(Pics, Names(l), "the filter of the tiles"); }

    [TestMethod] public void Folders_beside_tiles_go_places_together_and_the_list_has_its_own_place_back() => With((l, r, dir, own) =>
    {
        Begin(l, r, dir);
        Assert.AreEqual(Pics, Names(l)); Assert.AreEqual("..", l.Current!.Name); Assert.AreEqual("a.png b.png", Names(r));
        Assert.AreEqual(own, l.Saved.Path); Assert.IsTrue(l.Simplified); Assert.IsFalse(r.Simplified);
        r.UserSearch(); UiThread.Settle(); Assert.IsTrue(l.Editing); Assert.IsFalse(r.Editing, "the list has the search"); l.EndSearch(true); UiThread.Until(() => !l.InResults && Names(l) == Pics, "the folder again");
        l.Open(l.Items[2]); UiThread.Until(() => l.Path == Path.Combine(dir, "sub") && r.Path == l.Path, "both in it");
        Assert.AreEqual("d.png", Names(r)); Assert.IsTrue(r.Tiles); Assert.AreEqual(".. d.png", Names(l));
        void Early(PaneView p) => typeof(PaneView).GetMethod("SyncPreview", Inside)!.Invoke(l, null); r.Navigated += Early;      // the list is drawn before it has followed: the tiles are not sent back
        l.GoBack(); UiThread.Until(() => l.Path == dir && r.Path == dir, "back, both"); r.Navigated -= Early; Assert.IsTrue(r.Tiles);
        l.Navigate(Path.Combine(dir, "empty")); UiThread.Until(() => l.Path.EndsWith("empty"), "a folder without pictures"); Assert.IsTrue(r.InPair);
        Press(r, Keys.Back); UiThread.Until(() => l.Path == dir, "up from the tiles"); UiThread.Settle();
        r.SetSort("name", true); Assert.AreEqual("b.png a.png", Names(r)); Assert.AreEqual(".. sub empty a.png b.png", Names(l), "by creation");
        Press(l, Keys.Escape);
        Assert.IsFalse(r.InPair); Assert.IsTrue(r.Tiles, "the tiles stay"); Assert.AreEqual(dir, r.Path);
        UiThread.Until(() => l.Path == own && l.Current?.Name == "x.txt", "its own place"); Assert.IsFalse(l.SortDesc);
    });

    [TestMethod] public void What_a_transfer_brought_ends_it_and_Back_leads_to_the_panels_own_place() => With((l, r, dir, own) =>
    {
        Begin(l, r, dir);
        l.ShowBrought(dir, new("Imported", [Path.Combine(dir, "a.png")])); UiThread.Until(() => l.InBrought && Names(l) == "a.png", "shown"); Assert.IsFalse(r.InPair);
        l.GoHistory(true, 0); UiThread.Until(() => l.Path == own && !l.InResults, "its own place");
        Begin(l, r, dir); r.EndPair(); UiThread.Until(() => l.Path == own, "home");
        l.Navigate(dir); Assert.IsFalse(l.Simplified, "on its way like any panel"); UiThread.Until(() => l.Path == dir, "there");
    });

    [TestMethod] public void A_tile_is_viewed_over_the_tiles_and_marks_go_both_ways() => With((l, r, dir, own) =>
    {
        Begin(l, r, dir);
        Assert.IsTrue(r.ToggleFull()); UiThread.Settle();
        Assert.IsTrue(r.ShowsOther); Assert.AreEqual(Pics, Names(l)); Assert.AreEqual("b.png", l.Current!.Name);
        Press(l, Keys.Up); Assert.AreEqual("a.png", l.Current!.Name); l.Current.Sel = true;
        Press(l, Keys.Escape);
        Assert.IsFalse(r.ShowsOther); Assert.IsTrue(r.InPair); Assert.AreEqual("..", l.Current!.Name);
        Assert.AreEqual("a.png", r.Current!.Name); Assert.IsTrue(r.Current.Sel);
        // into a folder from the view: its tiles
        r.ToggleFull(); UiThread.Settle(); l.Open(l.Items[2]); UiThread.Until(() => l.Path.EndsWith("sub"), "in it");
        UiThread.Until(() => !r.ShowsOther, "its tiles"); Assert.AreEqual("d.png", Names(r));
        // the button of the list ends all of it, also from a view
        r.ToggleFull(); UiThread.Settle(); Assert.IsTrue(r.ShowsOther);
        r.ToggleLarge(); UiThread.Settle();
        Assert.IsFalse(r.ShowsOther); Assert.IsFalse(r.InPair); Assert.IsTrue(r.Tiles); UiThread.Until(() => l.Path == own, "its own place");
    });

    [TestMethod] public void A_list_dragged_narrow_begins_it_and_a_wide_one_ends_it() => With((l, r, dir, own) =>
    {
        r.Resized(byCommand: false); Assert.IsTrue(r.InPair);
        l.Width = 600; r.Resized(byCommand: false); Assert.IsFalse(r.InPair);
        l.Width = 250; r.Resized(byCommand: false); Assert.IsTrue(r.InPair);
        r.EndPair(); r.Resized(byCommand: false); Assert.IsFalse(r.InPair, "ended there: it stays so");
        UiThread.Until(() => l.Path == own, "its own place");
    });

    [TestMethod] public void The_button_of_the_toolbar_and_of_the_view_enlarges_and_takes_it_back() => With((l, r, dir, own) =>
    {
        var split = new SplitRatio(0.5);
        foreach (var p in new[] { l, r }) { p.IsEnlarged = x => split.Enlarged(x == l); p.EnlargeToggled += x => { split.Toggle(x == l); l.Reshared(split.Commanded(true)); r.Reshared(split.Commanded(false)); }; p.ViewClosed += split.ViewClosed; }
        void Divider() { split.DoubleClick(l.Wide ? true : r.Wide ? false : null, () => l.Wide ? true : r.Wide ? false : null); l.Reshared(split.Commanded(true)); r.Reshared(split.Commanded(false)); UiThread.Settle(); }      // (as the window does)
        void Click(PaneView p, string button) { p.Refresh(); var t = typeof(PaneView); var b = (Rectangle)(t.GetField(button, Inside)?.GetValue(p) ?? t.GetProperty(button, Inside)!.GetValue(p))!; Assert.IsFalse(b.IsEmpty, button); p.DebugClick(b.X + 5, b.Y + 5); UiThread.Settle(); }
        Click(r, "WideButton"); Assert.IsTrue(r.InPair); Assert.IsTrue(split.Enlarged(false));
        UiThread.Until(() => l.Path == dir, "the folders");
        // a search beside a viewed tile is one in the list, and ends with the view
        r.ToggleFull(); UiThread.Settle(); l.DebugSearch("d.png"); UiThread.Until(() => Names(l) == "d.png", "found"); Assert.IsTrue(r.ShowsOther); Assert.IsTrue(r.InPair);
        l.ToggleFull(); UiThread.Until(() => !l.InResults && Names(l) == Pics, "the folder again"); Assert.IsTrue(r.InPair);
        Click(r, "_rEnlarge"); Assert.IsFalse(r.InPair); Assert.IsTrue(r.Tiles); Assert.IsFalse(split.Enlarged(false));
        UiThread.Until(() => l.Path == own, "its own place");
        // a picture viewed from a list, and from tiles that are not enlarged
        r.ToggleTiles(); UiThread.Settle(); Assert.IsFalse(r.Tiles);
        foreach (bool tiles in new[] { false, true })
        {
            if (tiles) { r.ToggleTiles(); UiThread.Until(() => r.Tiles, "tiles"); }
            r.ToggleFull(); UiThread.Settle(); Assert.IsTrue(l.ShowsOther); Assert.IsFalse(r.Simplified);
            Click(l, "_rEnlarge"); Assert.IsTrue(split.Enlarged(true)); Assert.AreEqual(Pics, Names(r)); Assert.IsFalse(r.Tiles);
            Click(l, "_rEnlarge"); Assert.IsFalse(split.Enlarged(true)); Assert.IsTrue(l.ShowsOther, "the view stays"); Assert.AreEqual(tiles, r.Tiles);
            // Esc and F3 shrink it, the next one closes it; enlarged it has no ×
            Click(l, "_rEnlarge"); Press(r, Keys.Escape); Assert.IsFalse(split.Enlarged(true)); Assert.IsTrue(l.ShowsOther, "Esc only shrinks"); Assert.AreEqual(tiles, r.Tiles);
            Press(r, Keys.Escape); Assert.IsFalse(l.ShowsOther, "then it closes");
            r.ToggleFull(); UiThread.Settle(); Click(l, "_rEnlarge"); l.Refresh(); Assert.IsTrue(((Rectangle)typeof(PaneView).GetField("_rClose", Inside)!.GetValue(l)!).IsEmpty, "no ×");
            r.ToggleFull(); UiThread.Settle(); Assert.IsFalse(split.Enlarged(true)); Assert.IsTrue(l.ShowsOther, "F3 only shrinks"); Click(l, "_rClose"); Assert.IsFalse(l.ShowsOther);
            // a double click on the divider: enlarged, and back with the view open
            r.ToggleFull(); UiThread.Settle(); Divider(); Assert.IsTrue(split.Enlarged(true)); Assert.AreEqual(Pics, Names(r));
            Divider(); Assert.AreEqual(0.5, split.Now); Assert.IsTrue(l.ShowsOther, "the view stays"); Assert.AreEqual(tiles, r.Tiles); r.ToggleFull(); UiThread.Settle();
        }
        // the tiles a list shows for "..": the same, from either panel
        r.ToggleTiles(); UiThread.Settle(); Assert.IsFalse(r.Tiles); r.Focus();
        foreach (bool fromList in new[] { true, false })
        {
            Press(r, Keys.Home); r.ToggleFull(); r.Refresh(); UiThread.Until(() => r.InPair && l.Tiles && !l.ShowsOther, "the tiles of the folder");
            Click(l, "_rEnlarge"); Assert.IsTrue(split.Enlarged(true));
            // a tile viewed meanwhile goes back to the tiles first
            l.ToggleFull(); UiThread.Settle(); Assert.IsTrue(l.ShowsOther); Press(r, Keys.Escape); Assert.IsFalse(l.ShowsOther); Assert.IsTrue(split.Enlarged(true)); r.Refresh(); UiThread.Settle();
            Press(fromList ? r : l, Keys.Escape); Assert.IsFalse(split.Enlarged(true)); Assert.IsTrue(r.InPair, "the tiles stay");
            Press(fromList ? r : l, Keys.Escape); Assert.IsFalse(r.InPair); UiThread.Until(() => l.Path == own, "its own place");
        }
        // tiles that were enlarged themselves: one Esc is the way back
        r.ToggleTiles(); UiThread.Until(() => r.Tiles, "tiles"); Click(r, "WideButton"); UiThread.Until(() => l.Path == dir, "the folders");
        Press(l, Keys.Escape); Assert.IsFalse(r.InPair); Assert.IsTrue(r.Tiles); Assert.IsFalse(split.Enlarged(false));
        UiThread.Until(() => l.Path == own, "its own place"); Click(r, "WideButton"); UiThread.Until(() => l.Path == dir, "the folders");
        Divider(); Assert.IsFalse(r.InPair); Assert.IsTrue(r.Tiles); Assert.AreEqual(0.5, split.Now); UiThread.Until(() => l.Path == own, "its own place");
    });

    [TestMethod] public void The_header_of_the_tiles_is_that_of_a_preview() => With((l, r, dir, own) =>
    {
        Begin(l, r, dir); r.Refresh();
        r.DebugClick(60, 20); Assert.IsFalse(r.Editing, "no address bar");
        var close = (Rectangle)typeof(PaneView).GetField("_rClose", Inside)!.GetValue(r)!;
        r.DebugClick(close.X + 5, close.Y + 5); UiThread.Settle();
        Assert.IsFalse(r.InPair); Assert.IsTrue(r.Tiles);
        UiThread.Until(() => l.Path == own, "its own place");
    });

    // A preview opened from a list, from ".." to a file and back.
    [TestMethod] public void The_way_up_shows_the_tiles_of_the_folder_a_folder_nothing_and_a_file_its_preview() => With((l, r, dir, own) =>
    {
        r.ToggleTiles(); UiThread.Settle(); Assert.IsFalse(r.Tiles);      // (a list now; its preview comes over l)
        r.Focus(); Press(r, Keys.Home); Assert.AreEqual("..", r.Current!.Name);
        r.OpenByDivider(); l.Reshared(byCommand: true); r.Refresh(); UiThread.Settle();
        Assert.AreEqual(All, Names(r), "nothing is filtered out for the way up"); Assert.IsTrue(l.ShowsOther, "a folder as any other");
        r.CloseFull(); UiThread.Settle(); r.ToggleFull(); r.Refresh(); UiThread.Until(() => l.Tiles && !l.ShowsOther, "the tiles beside an ordinary list");
        l.Reshared(byCommand: true); Assert.AreEqual(Pics, Names(r), "tiles that are seen stay when enlarged");
        UiThread.Until(() => l.Tiles && !l.ShowsOther && Names(l) == "a.png b.png", "the tiles of its folder");
        Assert.AreEqual(Pics, Names(r)); Assert.IsTrue(r.InPair); Assert.IsTrue(r.Simplified); Assert.AreEqual(own, l.Saved.Path);
        void Go(string name) { r.Focus(); Select(r, name); r.Refresh(); UiThread.Settle(); }
        Go("empty"); Assert.IsTrue(l.ShowsOther, "no preview"); Assert.IsTrue(r.Focused, "the list keeps the keys");
        Filter(r, 0); Go("c.txt"); UiThread.Until(() => l.Controls.OfType<TextEditor>().Any(x => x.Visible), "the text");
        foreach (int f in new[] { 0, 1 }) { Filter(r, f); Go(".."); Go("empty"); Go(".."); Assert.IsTrue(l.ShowsOther, "a folder as any other"); }
        Filter(r, 2); r.Refresh(); UiThread.Until(() => !l.ShowsOther && l.Tiles, "the tiles again"); Assert.IsTrue(r.Simplified);
        // a tile is viewed, and left to the tiles
        l.ToggleFull(); UiThread.Settle(); Assert.IsTrue(l.ShowsOther); Assert.AreNotEqual("..", r.Current!.Name);
        Press(r, Keys.Escape); UiThread.Settle(); Assert.IsFalse(l.ShowsOther); Assert.IsTrue(r.InPair); Assert.AreEqual("..", r.Current!.Name);
        // into a folder: its tiles; and the end gives the place back
        r.Navigate(Path.Combine(dir, "sub")); UiThread.Until(() => { r.Refresh(); return r.Path.EndsWith("sub") && Names(l) == "d.png" && !l.ShowsOther; }, "the tiles of sub");
        r.CloseFull(); Assert.IsFalse(r.InPair); Assert.IsFalse(r.Simplified);
        UiThread.Until(() => l.Path == own && !l.Tiles && l.Current?.Name == "x.txt", "its own place");
    });

    [TestMethod] public void The_list_beside_enlarged_tiles_has_them_for_the_way_up_under_Media_only() => With((l, r, dir, own) =>
    {
        Begin(l, r, dir);
        Filter(l, 0); l.Refresh(); UiThread.Settle(); Assert.AreEqual("..", l.Current!.Name); Assert.IsTrue(r.ShowsOther, "no preview");
        l.Navigate(Path.Combine(dir, "sub")); UiThread.Until(() => l.Path.EndsWith("sub") && r.Path == l.Path, "both in it"); l.Refresh(); UiThread.Settle(); Assert.IsTrue(r.ShowsOther);
        Filter(l, 2); l.Refresh(); UiThread.Until(() => !r.ShowsOther && Names(r) == "d.png", "its tiles");
    });

    // Beside an ordinary list the other panel has its place back as soon as a file is shown: F5 goes there.
    [TestMethod] public void Beside_an_ordinary_list_the_tiles_are_only_for_the_way_up() => With((l, r, dir, own) =>
    {
        r.ToggleTiles(); UiThread.Settle(); r.Focus(); Press(r, Keys.Home);
        r.ToggleFull(); UiThread.Until(() => l.Tiles && !l.ShowsOther, "the tiles"); Assert.IsTrue(l.Simplified); Assert.IsFalse(r.Simplified);
        Select(r, "a.png"); r.Refresh(); UiThread.Until(() => l.ShowsOther && l.Path == own && !l.Simplified, "the picture, over its own place"); Assert.IsFalse(r.InPair);
        r.ToggleFull(); Assert.IsFalse(l.ShowsOther); Assert.AreEqual(own, l.Path);
    });

    [TestMethod] public void A_button_on_the_row_under_the_mouse_and_on_a_tile_opens_the_preview() => With((l, r, dir, own) =>
    {
        Rectangle At(PaneView p, string method, params object[] args) => (Rectangle)typeof(PaneView).GetMethod(method, Inside, args.Select(x => x.GetType()).ToArray())!.Invoke(p, args)!;
        void Move(PaneView p, Point at) { typeof(PaneView).GetMethod("OnMouseMove", Inside)!.Invoke(p, [new MouseEventArgs(MouseButtons.None, 0, at.X, at.Y, 0)]); UiThread.Settle(); }
        void Click(PaneView p, Rectangle b) { Assert.IsFalse(b.IsEmpty); Move(p, new(b.X + 5, b.Y + 5)); p.DebugClick(b.X + 5, b.Y + 5); UiThread.Settle(); }
        Rectangle Tile(int i) => At(r, "TileButton", At(r, "TileRect", i), i);
        r.Refresh(); Assert.IsTrue(Tile(0).IsEmpty, "neither the mouse nor the cursor is there"); var a = At(r, "TileRect", 0); Move(r, new(a.X + 20, a.Y + 40));
        Click(r, Tile(0)); Assert.IsTrue(l.ShowsOther); Assert.AreEqual("a.png", r.Current!.Name); Assert.IsTrue(Tile(0).IsEmpty, "the cursor shows the next one");
        r.ToggleFull(); r.ToggleTiles(); UiThread.Settle(); r.Refresh();
        int Row(string name) => r.Items.ToList().FindIndex(x => x.Name == name);
        int sub = Row("sub"), text = Row("c.txt");
        int Y(int i) => (int)typeof(PaneView).GetMethod("RowY", Inside)!.Invoke(r, [i])!;
        Move(r, new(60, Y(sub) + 8)); Assert.IsTrue(At(r, "RowButton", sub).IsEmpty, "a folder has none");
        Move(r, new(60, Y(text) + 8)); Click(r, At(r, "RowButton", text));
        Assert.IsTrue(l.ShowsOther); Assert.AreEqual("c.txt", r.Current!.Name); Assert.IsTrue(At(r, "RowButton", text).IsEmpty);
    });

    [TestMethod] public void A_text_back_from_its_window_opens_its_preview_at_the_width_there_is() => With((l, r, dir, own) =>
    {
        r.ToggleTiles(); UiThread.Settle(); bool asked = false; l.EnlargeToggled += _ => asked = true;
        r.PopIn(Path.Combine(own, "x.txt")); UiThread.Until(() => l.ShowsOther && r.Path == own, "shown");
        Assert.AreEqual("x.txt", r.Current!.Name); Assert.IsFalse(asked); Assert.IsFalse(r.Simplified);
    });

    [TestMethod] public void The_filter_of_the_plain_list_begins_with_the_kind_of_the_file_and_is_chosen_above_it() => With((l, r, dir, own) =>
    {
        r.ToggleTiles(); UiThread.Settle();
        foreach (var (f, day) in new[] { ("a.png", 9), ("b.png", 2), ("c.txt", 5) }) File.SetCreationTime(Path.Combine(dir, f), new(2024, 1, day));
        r.Refresh2(); UiThread.Until(() => r.Items.Any(x => x.Name == "c.txt" && x.Created.Year == 2024), "read again");
        r.Focus(); Select(r, "c.txt"); r.OpenByDivider(); l.Reshared(byCommand: true); UiThread.Settle();
        Assert.AreEqual(".. empty sub c.txt <new>", Names(r), "the texts, and the offer of a new one");
        Filter(r, 2); Assert.AreEqual(".. empty sub b.png a.png", Names(r), "by creation"); Assert.AreEqual("..", r.Current!.Name, "the text is not among them");
        r.Refresh(); UiThread.Until(() => l.Tiles && !l.ShowsOther, "so the tiles are shown"); Select(r, "a.png"); r.Refresh(); UiThread.Settle();
        Filter(r, 0); Assert.AreEqual(All, Names(r)); Assert.AreEqual("a.png", r.Current!.Name, "it stays");
        Filter(r, 1); Assert.AreEqual("..", r.Current!.Name); r.Refresh(); UiThread.Settle(); Assert.IsTrue(l.ShowsOther, "no preview");
        Filter(r, 2); Press(r, Keys.Home); r.Refresh(); UiThread.Until(() => l.Tiles && !l.ShowsOther && Names(l) == "a.png b.png", "the tiles of the folder");
        // a tile left under another filter leads back to the tiles
        l.ToggleFull(); UiThread.Settle(); Filter(r, 0); Assert.IsTrue(l.ShowsOther); Press(r, Keys.Escape); UiThread.Settle(); Assert.IsFalse(l.ShowsOther); Assert.AreEqual(".. empty sub b.png a.png", Names(r));
        l.ToggleFull(); UiThread.Settle(); Assert.IsTrue(l.ShowsOther); Assert.AreEqual(".. empty sub b.png a.png", Names(r), "a tile is a picture");
        l.Reshared(byCommand: false); r.CloseFull(); r.CloseFull(); UiThread.Settle(); Assert.AreEqual(All, Names(r));
        // it is not remembered
        Select(r, "b.png"); r.OpenByDivider(); l.Reshared(byCommand: true); UiThread.Settle(); Assert.AreEqual(".. empty sub b.png a.png", Names(r));
    });

    [TestMethod] public void The_day_a_picture_was_made_is_changed_after_a_question() => With((l, r, dir, own) =>
    {
        string a = Path.Combine(dir, "a.png"); File.SetCreationTime(a, new(2024, 5, 6, 7, 8, 9)); var last = new DateTime(2024, 8, 1); File.SetLastWriteTime(a, last);
        r.ToggleTiles(); r.Refresh2(); UiThread.Until(() => r.Items.Any(x => x.Name == "a.png" && x.Created.Month == 5), "read again");
        Select(r, "a.png"); l.Width = 500; r.ToggleFull(); UiThread.Settle();
        var (calendar, ask) = (TextEditor.ShowCalendar, PaneView.AskDay); var asked = new List<string>(); bool yes = false;
        TextEditor.ShowCalendar = (_, _, _, pick, _) => pick(new(2024, 7, 8)); PaneView.AskDay = (_, name, was, made, taken) => { asked.Add($"{name} {was:M-d} {made:M-d}{(taken ? " taken" : "")}"); return yes; };
        Rectangle Day() { l.Refresh(); return (Rectangle)typeof(PaneView).GetField("_rCreated", Inside)!.GetValue(l)!; }
        void Click() { UiThread.Until(() => !Day().IsEmpty, "known whether it says when it was taken"); var b = Day(); l.DebugClick(b.X + 5, b.Y + 5); UiThread.Settle(); }
        try
        {
            Click(); Assert.AreEqual("a.png 5-6 7-8", asked.Single()); Assert.AreEqual(5, File.GetCreationTime(a).Month, "refused");
            yes = true; Click(); UiThread.Until(() => File.GetCreationTime(a) == new DateTime(2024, 7, 8, 7, 8, 9), "changed, the time of day stays");
            UiThread.Until(() => r.Items.First(x => x.Name == "a.png").Created.Month == 7, "the list knows it"); Assert.AreEqual(last, File.GetLastWriteTime(a), "the day of its last change stays");
            // one that says when it was taken: that day is shown and changed, the date of creation stays
            TakenDate.Write(a, new(2023, 3, 4, 5, 6, 7)); File.SetLastWriteTime(a, last.AddDays(1)); r.Refresh2(); UiThread.Until(() => { l.Refresh(); return r.Items.First(x => x.Name == "a.png").Taken.Year == 2023; }, "read");
            asked.Clear(); Click(); Assert.AreEqual("a.png 3-4 7-8 taken", asked.Single()); DateTime day = new(2024, 7, 8, 5, 6, 7), created = new(2024, 7, 8, 7, 8, 9);
            UiThread.Until(() => r.Items.First(x => x.Name == "a.png") is { } e && e.Taken == day && e.Created == created, "the list knows it");
            Assert.AreEqual((day, created, last.AddDays(1)), (TakenDate.Read(a), File.GetCreationTime(a), File.GetLastWriteTime(a)));
            Select(r, "sub"); l.Refresh(); Assert.IsTrue(((Rectangle)typeof(PaneView).GetField("_rCreated", Inside)!.GetValue(l)!).IsEmpty, "a folder has none");
        }
        finally { (TextEditor.ShowCalendar, PaneView.AskDay) = (calendar, ask); }
    });

    [TestMethod] public void Pictures_are_listed_by_the_day_they_were_taken() => With((l, r, dir, own) =>
    {
        string a = Path.Combine(dir, "a.png"), b = Path.Combine(dir, "b.png"); DateTime first = new(2024, 1, 2, 3, 4, 5), later = new(2024, 5, 6, 7, 8, 9);
        TakenDate.Write(a, later); TakenDate.Write(b, first); File.SetCreationTime(a, first.AddYears(1)); File.SetCreationTime(b, later.AddYears(1));
        r.Refresh2(); UiThread.Settle();      // (the tiles are on)
        r.SetSort("date", false); UiThread.Until(() => Names(r) == "b.png a.png", "the tiles too"); r.Refresh();
        var grid = (TileGrid)typeof(PaneView).GetField("_grid", Inside)!.GetValue(r)!; Assert.HasCount(2, grid.Heads()); Assert.AreNotEqual(grid.RowOf(0), grid.RowOf(1), "each under its month");
        r.SetSort("name", false); r.Refresh(); Assert.AreEqual("a.png b.png", Names(r)); Assert.IsEmpty(grid.Heads());
        r.ToggleTiles(); UiThread.Settle(); r.Focus(); Select(r, "a.png"); r.OpenByDivider(); l.Reshared(byCommand: true);
        UiThread.Until(() => Names(r) == ".. empty sub b.png a.png", "by the day taken"); Assert.AreEqual("a.png", r.Current!.Name, "the cursor stays on its file");
    });
}
