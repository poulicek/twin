using System.Runtime.InteropServices;
using Twin;

namespace Twin.Tests;

// F3 over two panels: which one is active, and what the keys do there.
[TestClass]
[DoNotParallelize]
public class ViewFocusTests
{
    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] private static extern IntPtr SetActiveWindow(IntPtr window);

    // It has the keys of its own thread without ever coming to the front: another window that does cannot take them, and the user keeps theirs.
    private sealed class Behind : Form { protected override bool ShowWithoutActivation => true; }
    [ThreadStatic] private static Form? _window;
    private static void KeepKeys() { if (_window is { IsDisposed: false } w && GetFocus() == 0) SetActiveWindow(w.Handle); }      // (the first window of a program may come to the front all the same)

    private static void Settle() { UiThread.Settle(); KeepKeys(); UiThread.Settle(); }
    private static void Until(Func<bool> done, string what) { UiThread.Until(() => { KeepKeys(); return done(); }, what); Settle(); }

    // Does the file hold that text? Asked while it may still be under way: not there yet or being written is "no".
    private static bool Holds(string path, string text) { try { return File.ReadAllText(path) == text; } catch (IOException) { return false; } }

    // As the message loop does it: to the control that has the keys, then up to the window.
    private static bool Press(Keys key)
    {
        KeepKeys();
        var to = Control.FromHandle(GetFocus())!;
        var held = new byte[256];
        if ((key & Keys.Control) != 0) held[(int)Keys.ControlKey] = 0x80;
        SetKeyboardState(held);      // (of this thread only)
        var m = Message.Create(to.Handle, 0x100 /* WM_KEYDOWN */, (nint)(key & Keys.KeyCode), 0);
        bool done = to.PreProcessMessage(ref m);
        SetKeyboardState(new byte[256]);
        Settle();
        return done;
    }

    private static void WithPanels(Action<PaneView, PaneView, string> test) => UiThread.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "vf" + Guid.NewGuid().ToString("N"));
        try
        {
            typeof(Thumbnails).GetField("_ui", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(Thumbnails.Shared, SynchronizationContext.Current);      // (that of the test before has ended)
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "a.txt"), "first"); File.WriteAllText(Path.Combine(dir, "b.txt"), "second");
            using (var picture = new Bitmap(40, 30)) picture.Save(Path.Combine(dir, "c.png"));
            using var f = new Behind { Width = 900, Height = 500 };
            var l = new PaneView { Bounds = new(0, 0, 440, 450) }; var r = new PaneView { Bounds = new(445, 0, 440, 450) };
            l.Across = () => r; r.Across = () => l;
            f.Controls.Add(l); f.Controls.Add(r); f.Show(); _window = f; KeepKeys();
            l.Navigate(dir, "a.txt"); r.Navigate(Path.GetTempPath());
            Until(() => l.Current?.Name == "a.txt", "listed");
            l.Focus(); Settle();
            test(l, r, dir);
            l.CloseFull(); Settle(); TextSaves.Shared.Wait(TimeSpan.FromSeconds(5), dir);      // (what is still being saved goes into the folder)
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    });

    private static TextEditor Editor(PaneView p) => p.Controls.OfType<TextEditor>().Single();

    [TestMethod] public void The_menu_over_a_text_saves_it_as_pdf_and_is_not_over_a_picture() => WithPanels((l, r, dir) =>
    {
        Rectangle Button() => (Rectangle)typeof(PaneView).GetField("_rMore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(r)!;
        Assert.IsTrue(l.ToggleFull());
        Until(() => r.Controls.OfType<TextEditor>().Any() && Editor(r).Input.Text == "first", "shown");
        r.Refresh();
        Assert.IsFalse(Button().IsEmpty);
        string asked = ""; var was = TextEditor.AskPdf;
        TextEditor.AskPdf = (_, path) => { asked = path; return null; };
        try
        {
            var items = (List<(string Text, string, Action Do)>)typeof(PaneView).GetMethod("MoreItems", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(r, null)!;
            CollectionAssert.AreEqual(new[] { "Find\tCtrl+F", "Save as PDF…", "Open in Twinpad" }, items.Select(x => x.Text).ToArray());
            items[1].Do(); Settle();
        }
        finally { TextEditor.AskPdf = was; }
        Assert.AreEqual(Path.Combine(dir, "a.txt"), asked);
        l.Navigate(dir, "c.png");
        Until(() => l.Current?.Name == "c.png", "moved");
        Until(() => { r.Refresh(); return Button().IsEmpty; }, "no button over a picture");
        // the menu of the right button is that of the item seen, not of the panel under it
        var menus = new List<(PaneView, bool)>();
        foreach (var p in new[] { l, r }) p.ContextRequested += (pane, _, _) => menus.Add((pane, pane.ContextOnItem));
        nint at = 200 << 16 | 200;
        UiThread.SendMessageW(r.Handle, 0x204 /* WM_RBUTTONDOWN */, 2, at); UiThread.SendMessageW(r.Handle, 0x205, 0, at);
        CollectionAssert.AreEqual(new[] { (l, true) }, menus);
        // closed by its ×: the caption of that button does not stay with the list under it
        string Tip() => (string)typeof(PaneView).GetField("_tipText", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(r)!;
        var close = (Rectangle)typeof(PaneView).GetField("_rClose", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(r)!;
        r.DebugClick(close.X + 5, close.Y + 5);
        Assert.IsFalse(r.ShowsOther); Assert.AreEqual("", Tip());
    });

    [TestMethod] public void What_a_transfer_brought_closes_the_preview_over_it_but_not_one_that_is_edited() => WithPanels((l, r, dir) =>
    {
        var what = new Brought("Imported", [Path.Combine(dir, "b.txt")]);
        void View() { l.Focus(); Assert.IsTrue(l.ToggleFull()); Until(() => r.ContainsFocus && Editor(r).StatusLine.StartsWith("1 line"), "opened"); }
        View(); r.ShowBrought(dir, what); Assert.IsFalse(r.ShowsOther); Assert.IsTrue(l.Focused);
        Until(() => r.InBrought && r.Items.Count == 1, "seen");
        r.EndSearch(true); Until(() => !r.InResults, "the folder");
        View(); Press(Keys.F2); var e = Editor(r); Assert.IsTrue(e.Edits);
        r.ShowBrought(dir, what); Until(() => r.InBrought, "under it"); Assert.IsTrue(r.ShowsOther); Assert.IsTrue(e.Edits);
        l.ShowBrought(dir, what); Settle(); Assert.IsFalse(l.InResults, "its list stays"); Assert.IsTrue(e.Edits); Assert.AreEqual("first", e.Input.Text);
    });

    [TestMethod] public void F3_activates_the_text_without_editing_F2_edits_and_Esc_goes_back_step_by_step() => WithPanels((l, r, dir) =>
    {
        Assert.IsTrue(l.ToggleFull());
        Until(() => r.ContainsFocus, "the view has the keys");
        var e = Editor(r); Until(() => e.StatusLine.StartsWith("1 line"), "opened");
        Assert.IsFalse(e.Edits); Assert.IsFalse(r.Editing, "the window's keys still work");
        Press(Keys.X); Assert.AreEqual("first", e.Input.Text);
        Press(Keys.F2);
        Assert.IsTrue(e.Edits); Assert.IsTrue(r.Editing);
        Press(Keys.F2);
        Assert.IsFalse(e.Edits, "F2 again ends it"); Assert.IsTrue(r.ContainsFocus);
        Press(Keys.F2); Press(Keys.Escape);
        Assert.IsFalse(e.Edits); Assert.IsTrue(r.ContainsFocus); Assert.IsTrue(r.ShowsOther);
        Press(Keys.Escape);
        Assert.IsFalse(r.ShowsOther); Assert.IsTrue(l.Focused, "the list has the keys again");
    });

    [TestMethod] public void The_day_a_text_was_made_is_changed_in_the_header() => WithPanels((l, r, dir) =>
    {
        string a = Path.Combine(dir, "a.txt"), b = Path.Combine(dir, "b.txt");
        File.WriteAllText(a, "28. 12. party"); File.SetCreationTime(a, new(2024, 5, 6, 7, 8, 9)); File.SetCreationTime(b, new(2024, 6, 1));
        l.Navigate(dir, "a.txt"); Until(() => l.Current is { Name: "a.txt", Created: { Year: 2024 } }, "listed with its date");
        l.ToggleLarge(); Settle(); Until(() => r.Controls.OfType<TextEditor>().Any() && Editor(r).StatusLine.StartsWith("1 line"), "shown");
        Rectangle Day() { r.Refresh(); return (Rectangle)typeof(PaneView).GetField("_rCreated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(r)!; }
        Assert.IsFalse(Day().IsEmpty); 
        var date = Editor(r).Input.GetPositionFromCharIndex(1);
        Assert.AreEqual(new DateTime(2024, 12, 28), Editor(r).DateAt(new(date.X + 2, date.Y + 8))?.Day, "a date without a year is of the year of the file");
        var was = TextEditor.ShowCalendar; DateTime from = default; Action? close = null; Action<DateTime>? choose = null;
        TextEditor.ShowCalendar = (_, _, day, pick, closed) => (from, choose, close) = (day, pick, closed);
        var old = new DateTime(2025, 1, 1); File.SetLastWriteTime(a, old);
        try
        {
            r.DebugClick(Day().X + 5, Day().Y + 5); Settle(); Assert.AreEqual(default, from, "only read: no calendar");
            Editor(r).BeginEdit(); Settle();
            r.DebugClick(Day().X + 5, Day().Y + 5); Settle(); Assert.IsNotNull(close);
            typeof(Control).GetMethod("OnMouseLeave", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(r, [EventArgs.Empty]);
            Assert.AreEqual("Created", r.LitForMenu, "active while its calendar is open, also without the mouse");
            close!(); Assert.AreEqual("", r.LitForMenu, "the calendar is gone");
            choose!(new(2024, 7, 8)); Until(() => File.GetCreationTime(a).Date == new DateTime(2024, 7, 8), "changed");
        }
        finally { TextEditor.ShowCalendar = was; }
        Assert.IsTrue(Editor(r).Edits, "the editing goes on"); Assert.IsTrue(DateTime.Now - File.GetLastWriteTime(a) < TimeSpan.FromMinutes(1), "changed now");
        Assert.AreEqual(new DateTime(2024, 5, 6, 7, 8, 9), from);
        Assert.AreEqual(new DateTime(2024, 7, 8, 7, 8, 9), File.GetCreationTime(a)); Assert.AreEqual("a.txt", l.Current!.Name);
        Editor(r).ToggleFind(); Settle(); Assert.IsTrue(Day().IsEmpty, "the find bar takes the room");
    });

    [DllImport("user32.dll")] private static extern bool EndMenu();

    [TestMethod] public void The_sorting_over_tiles_goes_and_the_address_bar_is_a_button_at_one_width() => WithPanels((l, r, dir) =>
    {
        List<Rectangle> Places()
        {
            l.Refresh();
            var chips = (System.Collections.IEnumerable)typeof(PaneView).GetMethod("TileChips", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(l, null)!;
            return chips.Cast<(string, Col, Rectangle R)>().Select(c => c.R).ToList();
        }
        l.ToggleTiles(); Until(() => l.Tiles, "tiles");
        var all = Places(); Assert.AreEqual(4, all.Count);
        int needs = all[^1].Right - all[0].Left;
        int least = needs; while (Places().Count == 0 || l.Width > least) l.Width = least++;
        least = l.Width; Assert.IsTrue(Places()[0].Left > 0); Assert.IsFalse(l.Narrow);
        l.Width = least - 1; Assert.AreEqual(0, Places().Count); Assert.IsTrue(l.Narrow);
        l.DebugClick(needs / 2, all[0].Y + 3);      // (nothing there to click)
        // the same over a list
        l.ToggleTiles(); Until(() => !l.Tiles, "a list"); l.Refresh(); Assert.IsTrue(l.Narrow);
        l.Width = least; l.Refresh(); Assert.IsFalse(l.Narrow);
    });

    [TestMethod] public void The_button_of_an_open_menu_stays_lit_without_the_mouse() => WithPanels((l, r, dir) =>
    {
        Rectangle At(PaneView p, string field) { p.Refresh(); return (Rectangle)typeof(PaneView).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(p)!; }
        void Leave(PaneView p) => typeof(Control).GetMethod("OnMouseLeave", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(p, [EventArgs.Empty]);
        string during = "";
        l.PlacesRequested += (p, _) => { Leave(p); during = p.LitForMenu; };
        var places = At(l, "_rPlaces");
        l.DebugClick(places.X + 5, places.Y + 5); Assert.AreEqual("Places", during); Assert.AreEqual("", l.LitForMenu);
        during = ""; l.AskPlaces(); Assert.AreEqual("Places", during, "by key, too"); Assert.AreEqual("", l.LitForMenu);
        // the tags: a real menu, looked at and closed from its own message loop
        File.WriteAllText(Path.Combine(dir, "t.md"), "one #work\n"); l.Navigate(dir, "t.md"); Until(() => l.Current?.Name == "t.md", "listed");
        l.ToggleFull(); Until(() => r.Controls.OfType<TextEditor>().Any() && Editor(r).TagNames.Count == 1, "shown");
        var tags = At(r, "_rTags"); Assert.IsFalse(tags.IsEmpty);
        during = "";
        using (var close = new System.Windows.Forms.Timer { Interval = 50 })
        {
            close.Tick += (_, _) => { Leave(r); if (during == "") during = r.LitForMenu; EndMenu(); };
            close.Start();
            r.DebugClick(tags.X + 5, tags.Y + 5);
        }
        Assert.AreEqual("Tags", during); Assert.AreEqual("", r.LitForMenu);
        var more = At(r, "_rMore"); during = "";
        using (var close = new System.Windows.Forms.Timer { Interval = 50 })
        {
            close.Tick += (_, _) => { Leave(r); if (during == "") during = r.LitForMenu; EndMenu(); };
            close.Start();
            r.DebugClick(more.X + 5, more.Y + 5);
        }
        Assert.AreEqual("More", during); Assert.AreEqual("", r.LitForMenu);
    });

    [TestMethod] public void The_title_offers_the_remembered_names_and_takes_a_typed_ending() => WithPanels((l, r, dir) =>
    {
        string used = "";
        l.Patterns = () => (new List<string>(), new List<string> { "[Name] [C]" }); l.PatternUsed += (p, _) => used = p;
        l.ToggleFull(); Until(() => r.ContainsFocus, "active");
        var e = Editor(r); Until(() => e.StatusLine.StartsWith("1 line"), "opened");
        Press(Keys.F2);
        var title = r.Controls.OfType<FieldBox>().Single().Input;
        title.Focus(); Settle();
        Press(Keys.Down); Assert.AreEqual("[Name] [C]", title.Text);
        Press(Keys.Enter); Settle();
        Assert.IsTrue(File.Exists(Path.Combine(dir, "a 1.txt")), "renamed");
        Assert.AreEqual("a 1", title.Text); Assert.AreEqual("[Name] [C]", used);
        title.Focus(); Settle();
        title.Text = "plan.md";
        Press(Keys.Enter); Settle();
        Assert.IsTrue(File.Exists(Path.Combine(dir, "plan.md"))); Assert.AreEqual("plan", title.Text);
    });

    // The first step from the view hands the keys to the list, which goes on from file to file.
    [TestMethod] public void The_arrows_go_from_file_to_file_and_the_list_becomes_active() => WithPanels((l, r, _) =>
    {
        l.ToggleFull(); Until(() => r.ContainsFocus, "active");
        var e = Editor(r);
        Press(Keys.F2); Press(Keys.Escape);
        Press(Keys.Right); Until(() => e.Input.Text == "second", "the next text");
        Assert.IsTrue(l.Focused); Assert.IsFalse(ViewIsActive(l)); Assert.IsFalse(e.Edits);
        Press(Keys.Down); Until(() => !e.Visible, "the picture");
        Assert.IsTrue(r.ShowsOther); Assert.AreEqual("c.png", l.Current!.Name); Assert.IsTrue(l.Focused);
        Press(Keys.Left); Until(() => e.Visible && e.Input.Text == "second", "the text again");
        Assert.AreEqual("b.txt", l.Current!.Name); Assert.IsTrue(l.Focused);
        l.SwitchView(); Settle(); Assert.IsTrue(r.ContainsFocus); Assert.IsFalse(e.Edits);
        l.SwitchView(); Settle(); Assert.IsTrue(l.Focused); Assert.IsTrue(r.ShowsOther);
    });

    // Ctrl+F2: editing and enlarging in one. What it enlarged goes back however the editing ends, what was large before does not.
    [TestMethod] public void Ctrl_F2_edits_enlarged_and_takes_both_back() => WithPanels((l, r, _) =>
    {
        const Keys Large = Keys.Control | Keys.F2;
        var split = new SplitRatio(0.4); bool Big() => split.Enlarged(false);
        r.IsEnlarged = _ => Big(); r.EnlargeToggled += _ => split.Toggle(false);
        l.ToggleFull(); Until(() => r.ContainsFocus, "active");
        var e = Editor(r); Until(() => e.StatusLine.StartsWith("1 line"), "opened");
        Press(Large); Assert.IsTrue(e.Edits); Assert.IsTrue(Big());
        Press(Large); Assert.IsFalse(e.Edits); Assert.IsFalse(Big()); Assert.AreEqual(0.4, split.Now);
        foreach (var leave in new[] { Keys.F2, Keys.Escape })
        {
            Press(Large); Assert.IsTrue(Big());
            Press(leave); Assert.IsFalse(e.Edits); Assert.IsFalse(Big(), "left by " + leave);
        }
        split.Toggle(false);
        Press(Keys.F2); Press(Keys.F2); Assert.IsTrue(Big(), "enlarged by hand it stays");
        Press(Large); Press(Keys.Escape); Assert.IsTrue(Big(), "also after Ctrl+F2 and Esc");
        Press(Large); Press(Large); Assert.IsFalse(Big(), "Ctrl+F2 ends both");
        // from the list, then on to a picture
        l.SwitchView(); Settle(); Assert.IsTrue(l.Focused);
        Press(Large); Assert.IsTrue(e.Edits); Assert.IsTrue(e.Typing); Assert.IsTrue(Big());
        l.SwitchView(); Settle(); Press(Keys.End); Until(() => !e.Visible, "the picture");
        Assert.IsFalse(Big()); Assert.IsFalse(e.Edits);
        Press(Large); Assert.IsFalse(Big(), "a picture is not edited");
    });

    [TestMethod] public void A_search_in_a_narrow_panel_finds_names_and_contents_and_covers_the_row_until_it_is_closed() => WithPanels((l, r, dir) =>
    {
        var sub = Directory.CreateDirectory(Path.Combine(dir, "sub", "deep")).FullName;
        File.WriteAllText(Path.Combine(sub, "x.txt"), "the needle is here"); File.WriteAllText(Path.Combine(dir, "needle.txt"), "nothing");
        l.Width = 240; Settle(); Assert.IsTrue(l.Narrow); Assert.IsTrue(l.OffersSearch);
        l.UserSearch(); Settle(); Assert.IsFalse(l.OffersSearch);
        var box = l.Controls.OfType<LineBox>().Single(b => b.Visible); Assert.IsTrue(box.Focused);
        box.Text = "needle"; Until(() => string.Join(",", l.Items.Select(x => x.Name)) == "needle.txt,x.txt", "found by name, and by its text");
        int across = box.Width;
        l.Focus(); Settle(); Assert.IsTrue(box.Visible); Assert.AreEqual(across, box.Width, "the view button stays away while the list has the keys");
        Rectangle Exit() => (Rectangle)typeof(PaneView).GetField("_rExit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(l)!;
        var exit = Exit();
        Assert.IsTrue(exit.Left >= box.Right);
        l.DebugClick(exit.X + exit.Width / 2, exit.Y + exit.Height / 2);
        Assert.IsTrue(Exit().IsEmpty, "the row is laid out anew at once, not when the folder has been read");
        Until(() => !l.InResults && l.Items.Any(x => x.Name == "a.txt"), "the folder again");
        Assert.IsFalse(box.Visible); Assert.IsTrue(l.OffersSearch);
    });

    [TestMethod] public void Ctrl_F3_opens_the_view_enlarged_and_takes_the_size_back_from_the_list_or_the_view() => WithPanels((l, r, _) =>
    {
        const Keys Large = Keys.Control | Keys.F3;
        var split = new SplitRatio(0.4); bool Big() => split.Enlarged(false);
        r.IsEnlarged = _ => Big(); r.EnlargeToggled += _ => split.Toggle(false); l.ViewClosed += split.ViewClosed;
        Press(Large); Until(() => r.ContainsFocus, "the view has the keys");
        Assert.IsTrue(Big());
        Press(Large); Assert.IsTrue(r.ShowsOther, "the size first, from the view"); Assert.AreEqual(0.4, split.Now);
        l.SwitchView(); Settle(); Assert.IsTrue(l.ToggleFull()); Assert.IsFalse(r.ShowsOther);
        l.ToggleFull(); Until(() => r.ContainsFocus, "F3");
        l.SwitchView(); Settle();
        Press(Large); Assert.IsTrue(Big(), "an open view is enlarged"); Assert.IsTrue(r.ShowsOther);
        Press(Large); Assert.IsFalse(Big()); Assert.IsTrue(r.ShowsOther, "the size first, from the list");
    });

    // F3 opens on every item; with nothing to show there the view stays with the list's cursor on that item.
    [TestMethod] public void The_view_opens_on_a_folder_too_and_opening_that_makes_its_list_the_active_one() => WithPanels((l, r, dir) =>
    {
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        l.Navigate(dir, "sub"); Until(() => l.Current?.Name == "sub", "listed with the folder");
        Assert.IsTrue(l.ToggleFull()); Settle();
        Assert.IsTrue(r.ShowsOther); Assert.AreEqual("sub", l.Current!.Name);
        Assert.IsTrue(l.ToggleFull()); Assert.IsFalse(r.ShowsOther);
        Assert.IsTrue(l.ToggleFull()); Settle();
        Assert.IsTrue(ViewIsActive(l));
        Press(Keys.Enter); Until(() => l.Path.EndsWith("sub"), "opened");
        Assert.IsFalse(ViewIsActive(l)); Assert.IsTrue(l.Focused); Assert.IsTrue(r.ShowsOther);
    });

    // Enter, Esc and leaving it: the editor in the list goes with its popups, the row of a new item too, and the list goes on.
    [TestMethod] public void The_inline_editor_is_closed_whole_however_it_ends() => WithPanels((l, r, dir) =>
    {
        T Of<T>(string field) => (T)typeof(PaneView).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(l)!;
        var edit = Of<TextBox>("_edit");
        void Send(Keys key) { UiThread.SendMessageW(edit.Handle, 0x100, (nint)key, 0); Settle(); }
        void Gone(string how)
        {
            Assert.IsFalse(edit.Visible, how); Assert.IsFalse(l.Items.Any(e => e.IsNew), how); Assert.IsNull(Of<SessionField>("_field").Session, how);
            foreach (var pop in new[] { "_pop", "_rnPop" }) Assert.IsFalse(Of<Form?>(pop) is { Visible: true }, how + ": " + pop);
        }
        l.BeginRename(); Settle(); Assert.IsTrue(edit.Focused);
        edit.Text = "z.txt"; Send(Keys.Enter); Gone("renamed");
        Until(() => l.Current?.Name == "z.txt", "the cursor stays on it"); Assert.IsTrue(l.Focused); Assert.IsTrue(File.Exists(Path.Combine(dir, "z.txt")));
        l.BeginRename(); Settle(); edit.Text = "y.txt"; Send(Keys.Escape); Gone("Esc"); Assert.IsTrue(l.Focused);
        l.BeginNewFolder(); Settle(); Assert.IsTrue(l.Items.Any(e => e.IsNew)); Send(Keys.Escape); Gone("Esc on a new one"); Assert.IsTrue(l.Focused);
        l.BeginNewFolder(); Settle(); r.Focus(); Settle(); Gone("left"); Assert.IsTrue(r.Focused);
        l.Focus(); l.BeginNewFolder(); Settle(); edit.Text = "made"; Send(Keys.Enter); Gone("made");
        Until(() => l.Current?.Name == "made", "the cursor goes to it");
        Assert.AreEqual("b.txt c.png z.txt", string.Join(" ", Directory.GetFiles(dir).Select(Path.GetFileName).Order()));
    });

    private static bool ViewIsActive(PaneView p) => ((ViewSession)typeof(PaneView).GetField("_f3", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(p)!).Active;

    // The zoom works from F3 on; over a picture the list has the keys, so its own meanings come back with it.
    [TestMethod] public void A_picture_is_zoomed_while_its_view_is_active() => WithPanels((l, r, dir) =>
    {
        const string Pictures = @"C:\Windows\Web\Wallpaper\Windows";
        if (!File.Exists(Path.Combine(Pictures, "img0.jpg"))) Assert.Inconclusive("no picture of Windows here");
        l.Navigate(Pictures, "img0.jpg"); Until(() => l.Current?.Name == "img0.jpg", "listed"); l.Focus();
        l.ToggleFull();
        const Keys Larger = Keys.Control | Keys.Add, Whole = Keys.Control | Keys.D0;
        Until(() => { Press(Larger); return r.Zoom > 100; }, "zoomed once the picture is there");
        Assert.IsTrue(l.Focused); Assert.IsTrue(r.ShowsOther);
        Press(Keys.Down); Assert.AreEqual("img0.jpg", l.Current!.Name, "an enlarged picture is pushed");
        Press(Whole); Assert.AreEqual(100, r.Zoom);
        l.SwitchView(); Press(Larger); Assert.AreEqual(100, r.Zoom, "not from the list");
        l.SwitchView(); Press(Larger); Assert.AreEqual(110, r.Zoom);
        Press(Keys.Escape); Assert.IsFalse(r.ShowsOther); Assert.IsTrue(l.Focused);
    });

    [TestMethod] public void A_text_is_zoomed_while_it_is_only_read() => WithPanels((l, r, _) =>
    {
        l.ToggleFull(); Until(() => r.ContainsFocus, "active");
        Press(Keys.Control | Keys.Add); Assert.AreEqual(110, r.Zoom); Assert.IsFalse(Editor(r).Edits);
        Press(Keys.F2); Assert.AreEqual(110, r.Zoom); Assert.IsTrue(Editor(r).Edits);
        Press(Keys.F2); Press(Keys.Down); Until(() => Editor(r).Input.Text == "second", "the next text");
        Assert.AreEqual(110, r.Zoom); Assert.AreEqual(1.1f, Editor(r).Input.ZoomFactor, 0.01f);
        l.SwitchView(); Press(Keys.Control | Keys.D0); Assert.AreEqual(100, r.Zoom);
    });

    [TestMethod] public void The_view_stays_when_either_panel_goes_elsewhere_or_the_covered_one_gets_the_keys() => WithPanels((l, r, dir) =>
    {
        var sub = Directory.CreateDirectory(Path.Combine(dir, "sub")).FullName;
        File.WriteAllText(Path.Combine(sub, "d.txt"), "deeper");
        l.ToggleFull(); Until(() => r.ContainsFocus, "active");
        var e = Editor(r); l.SwitchView(); Settle();

        r.Navigate(sub); Until(() => r.Current != null && r.Path == sub, "the covered panel went there");
        Assert.IsTrue(r.ShowsOther); Assert.AreEqual("first", e.Input.Text);

        r.Focus(); Settle();      // (a places menu of that panel does this)
        Assert.IsTrue(r.ShowsOther); Assert.IsTrue(l.Focused, "the covered panel does not take the keys");

        l.Navigate(sub, "d.txt"); Until(() => e.Input.Text == "deeper", "the view follows the cursor to the new folder");
        Assert.IsTrue(r.ShowsOther); Assert.IsTrue(l.Focused);
    });

    private static FieldBox Title(PaneView p) => p.Controls.OfType<FieldBox>().Single(f => f.Visible);
    private static bool TitleShown(PaneView p) => p.Controls.OfType<FieldBox>().Any(f => f.Visible);

    [TestMethod] public void The_title_over_an_edited_text_renames_its_file_and_the_editing_goes_on() => WithPanels((l, r, dir) =>
    {
        l.ToggleFull(); Until(() => r.ContainsFocus, "active");
        var e = Editor(r); Until(() => e.StatusLine.StartsWith("1 line"), "opened");
        Assert.IsFalse(TitleShown(r), "only read: just the name");
        Press(Keys.F2);
        var title = Title(r); Assert.AreEqual("a", title.Text);
        e.Input.Text = "changed";      // (not saved yet)
        title.Input.Focus(); Settle(); Assert.IsTrue(r.Editing); Assert.IsTrue(r.ShowsOther);

        title.Text = "b"; Press(Keys.Enter);
        Assert.IsTrue(title.ContainsFocus, "taken: it stays to be corrected"); Assert.AreEqual("second", File.ReadAllText(Path.Combine(dir, "b.txt")));
        Press(Keys.Escape); Assert.AreEqual("a", title.Text); Assert.IsTrue(e.ContainsFocus); Assert.IsTrue(e.Edits);

        title.Input.Focus(); title.Text = "z"; Press(Keys.Enter);
        Assert.IsTrue(e.ContainsFocus); Assert.IsTrue(e.Edits);
        Assert.IsFalse(File.Exists(Path.Combine(dir, "a.txt")));
        Until(() => Holds(Path.Combine(dir, "z.txt"), "changed"), "saved under the new name");
        File.WriteAllText(Path.Combine(dir, "other.txt"), ""); Until(() => l.Items.Any(x => x.Name == "other.txt"), "the list was read again");
        Assert.AreEqual("z.txt", l.Current!.Name); Assert.AreEqual("changed", e.Input.Text); Assert.IsTrue(e.Edits); Assert.IsTrue(e.Changed, "it can still be taken back");

        title.Input.Focus(); title.Text = "y"; e.Input.Focus();
        Until(() => File.Exists(Path.Combine(dir, "y.txt")), "leaving the field renames, too");
        title.Input.Focus(); title.Text = "x"; Press(Keys.F2);
        Assert.IsFalse(e.Edits); Assert.IsFalse(TitleShown(r)); Assert.IsTrue(File.Exists(Path.Combine(dir, "x.txt")));

        Press(Keys.F2); title.Input.Focus(); title.Text = "w"; l.CloseFull(); Until(() => File.Exists(Path.Combine(dir, "w.txt")), "closing the view, too"); Settle();
        Assert.IsTrue(l.Focused); Assert.IsFalse(TitleShown(r));
    });

    [TestMethod] public void The_way_up_offers_nothing_F2_does_not_make_a_text_and_Enter_goes_up() => WithPanels((l, r, dir) =>
    {
        File.Delete(Path.Combine(dir, "c.png")); Until(() => !l.Items.Any(x => x.Name == "c.png"), "no picture: no tiles either");
        Press(Keys.Home); l.ToggleFull(); Settle();
        Press(Keys.F2); Settle();
        Assert.IsFalse(r.Controls.OfType<TextEditor>().Any(x => x.Visible));
        Press(Keys.Enter); Until(() => l.Path != dir, "went up");
        Assert.AreEqual(2, Directory.GetFiles(dir).Length);
    });

    // Enlarged, as the window does it: the list is plain, on a text with the texts only.
    private static void Large(PaneView l, PaneView r) { l.ToggleLarge(); r.Reshared(byCommand: true); Settle(); }

    [TestMethod] public void The_row_of_a_new_text_offers_a_button_and_a_click_or_Enter_starts_it() => WithPanels((l, r, dir) =>
    {
        Large(l, r); l.Focus();
        Press(Keys.End); Press(Keys.Up); Assert.IsTrue(l.Current!.IsItem);
        l.Focus(); Press(Keys.Insert); Settle();
        Assert.IsTrue(l.Current!.IsAdd, "marking onto it");
        Assert.IsTrue(l.Focused, "only offered"); Assert.IsFalse(TitleShown(r));
        Press(Keys.Up); Assert.IsFalse(l.Current!.IsAdd);
        Assert.AreEqual(3, Directory.GetFiles(dir).Length, "nothing was made");
        var rowY = (int)typeof(PaneView).GetMethod("RowY", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(l, [l.Items.Count - 1])!;
        l.Height = 220; Press(Keys.Home); l.Refresh(); rowY = (int)typeof(PaneView).GetMethod("RowY", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(l, [l.Items.Count - 1])!;
        Assert.IsTrue(rowY > 100 && rowY < 190, "in sight though the list is scrolled to its top");
        l.DebugClick(100, rowY + 10);
        Until(() => Editor(r).Visible && r.ContainsFocus, "a click starts it");
        Press(Keys.Up); Assert.IsTrue(l.Focused, "back in the list"); Assert.IsFalse(l.Current!.IsAdd);
    });

    [TestMethod] public void A_new_text_has_its_title_and_its_day_before_it_has_a_file() => WithPanels((l, r, dir) =>
    {
        const System.Reflection.BindingFlags Inner = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        File.SetCreationTime(Path.Combine(dir, "a.txt"), new(2024, 5, 6)); File.SetCreationTime(Path.Combine(dir, "b.txt"), new(2024, 6, 1));
        l.Navigate(dir, "a.txt"); Until(() => l.Current is { Name: "a.txt", Created.Year: 2024 }, "listed with its date");
        Large(l, r);
        l.Focus(); Press(Keys.End); Press(Keys.Enter);
        Until(() => TitleShown(r) && Title(r).ContainsFocus, "the title has the keys");
        File.WriteAllText(Path.Combine(dir, "New text file.txt"), "taken"); Until(() => l.Items.Any(x => x.Name == "New text file.txt"), "the list was read again");
        Assert.IsTrue(Title(r).ContainsFocus, "it keeps them"); Assert.AreEqual("", Title(r).Text); Assert.IsTrue(l.Current!.IsAdd);
        Title(r).Input.SelectedText = "Ideas"; r.Refresh();
        var day = (Rectangle)typeof(PaneView).GetField("_rCreated", Inner)!.GetValue(r)!; Assert.IsFalse(day.IsEmpty);
        var was = TextEditor.ShowCalendar; DateTime from = default;
        TextEditor.ShowCalendar = (_, _, d, pick, _) => { from = d; pick(new(2024, 5, 20)); };
        try { r.DebugClick(day.X + 5, day.Y + 5); Settle(); }
        finally { TextEditor.ShowCalendar = was; }
        Until(() => l.Current!.Name == "Ideas.txt", "the day picked makes the file"); Assert.AreEqual(0, new FileInfo(Path.Combine(dir, "Ideas.txt")).Length);
        Assert.AreEqual(DateTime.Today, from.Date); Assert.IsTrue(Title(r).ContainsFocus, "the title is still typed"); Assert.AreEqual("Ideas", Title(r).Text);
        Press(Keys.Enter); Assert.IsTrue(Editor(r).Typing); Assert.AreEqual(5, Directory.GetFiles(dir).Length);
        Editor(r).Input.SelectedText = "one"; Press(Keys.Escape);
        Until(() => Holds(Path.Combine(dir, "Ideas.txt"), "one"), "saved"); Until(() => l.Current!.Name == "Ideas.txt", "the cursor goes to it");
        Assert.AreEqual("taken", File.ReadAllText(Path.Combine(dir, "New text file.txt"))); Assert.AreEqual(5, Directory.GetFiles(dir).Length);
        Assert.AreEqual(new DateTime(2024, 5, 20), File.GetCreationTime(Path.Combine(dir, "Ideas.txt")).Date);
        Assert.AreEqual("a.txt,Ideas.txt,b.txt,New text file.txt", string.Join(",", l.Items.Where(x => x.Name.EndsWith(".txt")).Select(x => x.Name)));
        l.CloseFull(); Settle(); Assert.IsFalse(l.Items.Any(x => x.IsAdd));
    });

    [TestMethod] public void The_title_of_a_new_text_makes_its_file_also_when_it_is_left() => WithPanels((l, r, dir) =>
    {
        void Start() { Large(l, r); l.Focus(); Press(Keys.End); Press(Keys.Enter); Until(() => TitleShown(r) && Title(r).ContainsFocus, "offered"); }
        Start(); Title(r).Input.SelectedText = "Plan"; Assert.AreEqual(3, Directory.GetFiles(dir).Length, "not while it is typed");
        bool There(string button) { r.Refresh(); return !((Rectangle)typeof(PaneView).GetField(button, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(r)!).IsEmpty; }
        Assert.IsFalse(There("_rEdit") || There("_rMore"), "no file yet: no edit button, no menu");
        Press(Keys.Enter); Until(() => l.Current!.Name == "Plan.txt", "made, and the cursor is on it"); Assert.IsTrue(Editor(r).Typing, "the text is next");
        Until(() => There("_rEdit") && There("_rMore"), "the file is there: both are back");
        Assert.AreEqual(Theme.P.Back, Title(r).Input.BackColor, "without the keys the title is only its words");
        Title(r).Hovered = true; Assert.AreEqual(Theme.P.Hover, Title(r).Input.BackColor, "under the mouse it says it can be taken");
        Title(r).Hovered = false;
        Title(r).Input.Focus(); Assert.AreEqual(Theme.P.Field, Title(r).Input.BackColor, "with them a field");
        Editor(r).Activate(toEnd: false);
        Editor(r).Input.SelectedText = "one"; Press(Keys.Escape); Until(() => Holds(Path.Combine(dir, "Plan.txt"), "one"), "and the text goes into it");
        l.Focus(); Press(Keys.End); Press(Keys.Enter); Until(() => TitleShown(r) && Title(r).ContainsFocus && Title(r).Text == "", "another one");
        Title(r).Input.SelectedText = "Left"; l.CloseFull(); Until(() => File.Exists(Path.Combine(dir, "Left.txt")), "left with a title");
        Assert.AreEqual(5, Directory.GetFiles(dir).Length);
    });

    [TestMethod] public void A_new_text_left_empty_makes_no_file_and_one_left_at_once_is_still_made() => WithPanels((l, r, dir) =>
    {
        Large(l, r); l.Focus(); Press(Keys.End); Press(Keys.Enter); Until(() => TitleShown(r), "offered"); l.CloseFull(); Settle();
        Assert.AreEqual("", TextSaves.Shared.Wait(TimeSpan.FromSeconds(5), dir));
        Assert.AreEqual(3, Directory.GetFiles(dir).Length);
        l.Focus(); Press(Keys.Home); Press(Keys.Down); Large(l, r); l.Focus(); Press(Keys.End); Press(Keys.Enter); Until(() => TitleShown(r), "offered again"); Press(Keys.Enter);
        Editor(r).Input.SelectedText = "kept"; l.CloseFull();
        Until(() => Holds(Path.Combine(dir, "New text file.txt"), "kept"), "saved on closing");
        Assert.AreEqual(4, Directory.GetFiles(dir).Length);
    });
}
