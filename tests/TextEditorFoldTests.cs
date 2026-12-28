using System.Runtime.InteropServices;

namespace Twin.Tests;

// Folded list items in the editor: what is hidden, that the file knows nothing of it, and that nothing hidden is lost by what is done beside it.
public partial class TextEditorTests
{
    private const string Tree = "- a\n  - b\n    - c\n  - d\n- e\n  - f\nend";

    private static void InWindow(Action<TextEditor, RichTextBox> test, string text) => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 407);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); editor.Input.Focus(); Wait(Task.Delay(50));
        test(editor, editor.Input);
    }, text, ".md");

    private static Point At(RichTextBox box, string word) => box.GetPositionFromCharIndex(box.Text.IndexOf(word, StringComparison.Ordinal));

    // `left`: so far before the item's words
    private static void Click(RichTextBox box, string word, int left)
    {
        var p = At(box, word);
        nint at = (p.Y + 9 * box.DeviceDpi / 96) << 16 | (p.X - left * box.DeviceDpi / 96) & 0xFFFF;
        SendMessageW(box.Handle, 0x201, 1, at); SendMessageW(box.Handle, 0x202, 0, at);
        Wait(Task.Delay(30));
    }
    private const int Arrow = 25;

    // The rows as they are seen, by the words that stand in them.
    private static string Rows(RichTextBox box)
    {
        var rows = new SortedDictionary<int, string>();
        for (int i = 0; i < box.TextLength; i++)
            if (char.IsLetter(box.Text[i]) && box.GetPositionFromCharIndex(i) is var p && box.GetPositionFromCharIndex(i + 1).X > p.X) rows[p.Y] = rows.GetValueOrDefault(p.Y) + box.Text[i];
        return string.Join(" ", rows.Values);
    }

    [TestMethod] public void A_click_on_the_arrow_folds_and_unfolds_an_item() => InWindow((editor, box) =>
    {
        Assert.AreEqual("a b c d e f end", Rows(box));
        editor.EndEditing();
        Wait(Task.Delay(30));
        int row = At(box, "e").Y - At(box, "d").Y, below = At(box, "a").Y + row;      // (read: no room for a "+" under d)
        Click(box, "a", Arrow);
        Assert.AreEqual("a e f end", Rows(box));
        Assert.AreEqual(below, At(box, "e").Y, 1, "no room is left");
        Click(box, "e", Arrow);
        Assert.AreEqual("a e end", Rows(box));
        editor.BeginEdit();
        Assert.AreEqual("a e end", Rows(box), "the same while editing");
        Click(box, "a", Arrow);
        Assert.AreEqual("a b c d e end", Rows(box));
        Click(box, "b", Arrow);
        Assert.AreEqual("a b d e end", Rows(box));
        Assert.AreEqual(Tree, box.Text);
        Assert.IsFalse(editor.Changed); Assert.IsFalse(box.CanUndo);
    }, Tree);

    [TestMethod] public void A_level_is_shown_by_its_key_while_reading_and_editing() => InWindow((editor, box) =>
    {
        int told = 0;
        editor.StatusChanged += () => told++;
        Assert.AreEqual(3, editor.OutlineLevels);
        editor.EndEditing();
        editor.ShowLevel(1);
        Assert.AreEqual("a e end", Rows(box));
        Assert.AreEqual(1, editor.ShownLevel);
        Assert.IsTrue(told > 0, "the host draws the buttons anew");
        editor.BeginEdit();
        editor.ShowLevel(2);
        Assert.AreEqual("a b d e f end", Rows(box));
        editor.ShowLevel(0);
        Assert.AreEqual("a b c d e f end", Rows(box));
        Assert.AreEqual(Tree, box.Text);
        Assert.IsFalse(editor.Changed); Assert.IsFalse(box.CanUndo);
    }, Tree);

    [TestMethod] public void Struck_items_are_folded_on_opening_and_when_struck() => InWindow((editor, box) =>
    {
        Assert.AreEqual("a c d e", Rows(box));
        editor.BeginEdit();
        int c = box.Text.IndexOf('c');
        box.Select(c, 1); box.SelectedText = "~~c~~"; Wait(Task.Delay(50));
        Assert.AreEqual("a c e", Rows(box));
        box.Select(c, 5); box.SelectedText = "c"; Wait(Task.Delay(50));
        Assert.AreEqual("a c d e", Rows(box));
    }, "- ~~a~~\n  - b\n- c\n  - d\ne");

    [TestMethod] public void A_fold_is_seen_to_move_but_is_done_at_once() => InWindow((editor, box) =>
    {
        var was = TextEditor.Animates;
        TextEditor.Animates = () => true;
        try
        {
            bool Moving() => editor.Controls.Cast<Control>().Any(c => c.GetType().Name == "GlideLayer");
            editor.ShowLevel(1);
            Assert.IsTrue(Moving());
            Assert.AreEqual("a e end", Rows(box), "folded already");
            Wait(Task.Delay(400));
            Assert.IsFalse(Moving(), "over");
            editor.ShowLevel(0);
            Click(box, "a", Arrow);      // during the movement: it acts on the text as it is
            Assert.AreEqual("a e f end", Rows(box));
            Wait(Task.Delay(400));
            editor.BeginEdit();
            editor.ShowLevel(1);
            box.Select(box.TextLength, 0); box.SelectedText = "!";
            Assert.IsFalse(Moving(), "typing takes it away");
            TextEditor.Animates = () => false;
            editor.ShowLevel(0);
            Assert.IsFalse(Moving(), "animations off");
        }
        finally { TextEditor.Animates = was; }
    }, Tree);

    private const string Nested = "- a\n\n  | t | u |\n  |---|---|\n  | v | w |\n  - b\n- c\n  - d\n    | x | y |\n    |---|---|\n    | z | q |\n  ```\nk\n  ```\n  > m\n  ---\nend";

    // What is drawn over the box: the grid lines and dividers that are seen.
    private static int Drawn(RichTextBox box) => box.Controls.Cast<Control>().Count(c => c.GetType() == typeof(Control) && c.Visible);

    [TestMethod] public void Tables_and_other_blocks_in_an_item_are_folded_with_it() => InWindow((editor, box) =>
    {
        foreach (bool edit in new[] { false, true })
        {
            if (edit) editor.BeginEdit(); else editor.EndEditing();
            Wait(Task.Delay(30));
            var all = Rows(box);
            int lines = Drawn(box);
            Assert.IsTrue(all.Contains('v') && all.Contains('z') && all.Contains('k') && all.Contains('m') && lines > 8, all);
            editor.ShowLevel(1); Wait(Task.Delay(30));
            Assert.AreEqual("a c end", Rows(box));
            Assert.AreEqual(0, Drawn(box), "no grid, no divider");
            editor.ShowLevel(0); Wait(Task.Delay(30));
            Assert.AreEqual(all, Rows(box));
            Assert.AreEqual(lines, Drawn(box));
            Click(box, "a", Arrow);
            Assert.IsFalse(Rows(box).Contains('v'), Rows(box));
            Click(box, "a", Arrow);
        }
    }, Nested);

    [TestMethod] public void A_table_is_enough_to_fold_an_item_and_a_struck_one_folds_it() => InWindow((editor, box) =>
    {
        Assert.AreEqual("a e x z", Rows(box), "the struck one folded by itself");
        editor.BeginEdit();
        Click(box, "e", Arrow);
        Assert.AreEqual("a e", Rows(box));
        Assert.AreEqual(0, Drawn(box));
    }, "- ~~a~~\n  | t | u |\n  |---|---|\n  | v | w |\n- e\n  | x |\n  |---|\n  | z |");

    [TestMethod] public void An_item_with_further_lines_alone_is_folded_and_the_keys_keep_them() => InWindow((editor, box) =>
    {
        editor.BeginEdit(); Wait(Task.Delay(30));
        Click(box, "a", Arrow);
        Assert.AreEqual("a end", Rows(box));
        int end = box.Text.IndexOf('a') + 1;
        box.Select(end, 0); Press(editor, Keys.Delete);
        Assert.AreEqual("a b c end", Rows(box), "Delete only unfolds");
        Click(box, "a", Arrow);
        box.Select(end, 0); Press(editor, Keys.Enter); Wait(Task.Delay(30));
        Assert.AreEqual("- a\n  b\n  c\n- \nend", box.Text, "the new item comes behind the further lines");
        Assert.AreEqual("a end", Rows(box));
        box.Select(box.Text.IndexOf("end", StringComparison.Ordinal) - 1, 0);
        Click(box, "a", Arrow);
        Assert.AreEqual("a b c end", Rows(box));
    }, "- a\n  b\n  c\nend");

    [TestMethod] public void A_changed_line_under_a_folded_item_is_marked_at_the_item() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        box.Select(box.Text.IndexOf('c') + 1, 0); box.SelectedText = "c";
        Assert.AreEqual(box.Top + At(box, "c").Y, editor.ChangeMarks().Single().At.Top, 3);
        Click(box, "a", Arrow);
        var at = editor.ChangeMarks().Single().At;
        Assert.AreEqual(box.Top + At(box, "a").Y, at.Top, 3);
        Assert.AreEqual(box.Top + At(box, "e").Y, at.Bottom, 3);
    }, Tree);

    [TestMethod] public void An_arrow_is_seen_on_a_folded_item_and_under_the_mouse() => InWindow((editor, box) =>
    {
        // something is drawn where the arrow of a first level item stands
        bool Arrow(string word)
        {
            var p = At(box, word);
            using var picture = new Bitmap(box.Width, box.Height);
            box.DrawToBitmap(picture, new(0, 0, box.Width, box.Height));
            var paper = picture.GetPixel(box.ClientSize.Width - 5, p.Y + 5);
            return (from x in Enumerable.Range(p.X - 30, 10) from y in Enumerable.Range(p.Y + 3, 12) where picture.GetPixel(x, y) != paper select x).Any();
        }
        void Move(string word) { var p = At(box, word); SendMessageW(box.Handle, 0x200, 0, (p.Y + 9) << 16 | (p.X + 100)); }      // (beside the words)
        Move("end");
        Assert.IsFalse(Arrow("a")); Assert.IsFalse(Arrow("e"));
        Move("a");
        Assert.IsTrue(Arrow("a")); Assert.IsFalse(Arrow("e"));
        Move("b");
        Assert.IsFalse(Arrow("a"));
        Click(box, "a", TextEditorTests.Arrow); Move("end");
        Assert.IsTrue(Arrow("a"), "folded"); Assert.IsFalse(Arrow("e"));
    }, Tree);

    [TestMethod] public void A_folded_item_at_the_end_leaves_no_row() => InWindow((editor, box) =>
    {
        Click(box, "y", Arrow);
        Assert.AreEqual("x y", Rows(box));
        int row = At(box, "y").Y - At(box, "x").Y;
        Assert.IsTrue(box.GetPositionFromCharIndex(box.TextLength).Y - At(box, "y").Y <= row + 2 + (MarkdownSpacing.Add + MarkdownSpacing.Space) * box.DeviceDpi / 96);      // (the room of the "+" is there)
        editor.ToEnd();
        Assert.AreEqual(box.Text.IndexOf('y') + 1, box.SelectionStart);
        box.SelectedText = "!";
        Assert.AreEqual("- x\n- y!\n  - z", box.Text);
        Assert.AreEqual("x y", Rows(box));
    }, "- x\n- y\n  - z");

    [TestMethod] public void The_cursor_passes_folded_lines() => InWindow((editor, box) =>
    {
        Click(box, "a", Arrow);
        int a = box.Text.IndexOf('a'), e = box.Text.IndexOf('e');
        box.Select(a + 1, 0);
        Key(editor, box, Keys.Right); Assert.AreEqual(e, box.SelectionStart, "right");
        Key(editor, box, Keys.Left); Assert.AreEqual(a + 1, box.SelectionStart, "left");
        Key(editor, box, Keys.Down); Assert.AreEqual(e + 1, box.SelectionStart, 1, "down");
        Key(editor, box, Keys.Up); Assert.AreEqual(a + 1, box.SelectionStart, 1, "up");
        Click(box, "a", Arrow);
        box.Select(box.Text.IndexOf('c'), 0);
        Click(box, "a", Arrow);
        Assert.AreEqual(a + 1, box.SelectionStart, "out of what is folded");
    }, Tree);

    // What is hidden is changed only by what was meant for it.
    [TestMethod] public void Editing_beside_folded_lines_keeps_them() => InWindow((editor, box) =>
    {
        Click(box, "a", Arrow);
        box.Select(box.Text.IndexOf('a') + 1, 0);
        Type(box, 'x');
        Assert.AreEqual(Tree.Replace("- a", "- ax"), box.Text); Check(editor, box, "step 1");
        Key(editor, box, Keys.Back);
        Assert.AreEqual(Tree, box.Text); Check(editor, box, "step 2");
        box.Select(box.Text.IndexOf('a'), 1); Key(editor, box, Keys.Delete);
        Assert.AreEqual(Tree.Replace("- a", "- "), box.Text); Check(editor, box, "step 3");
        Type(box, 'a');
        Assert.AreEqual(Tree, box.Text); Check(editor, box, "step 4");
        box.Select(box.Text.IndexOf('e'), 1); Key(editor, box, Keys.Back);
        Assert.AreEqual(Tree.Replace("- e", "- "), box.Text); Check(editor, box, "step 5");
        Type(box, 'e');
        Assert.AreEqual(Tree, box.Text); Check(editor, box, "step 6");
        box.Select(box.Text.IndexOf('e'), 1); Type(box, 'q');
        Assert.AreEqual(Tree.Replace("- e", "- q"), box.Text); Check(editor, box, "step 7");
        box.Select(box.Text.IndexOf('q'), 1); Type(box, 'e');
        Assert.AreEqual("a e f end", Rows(box));
        Check(editor, box, "typed over");
        // the next item, not one among the hidden
        box.Select(box.Text.IndexOf('a') + 1, 0); Key(editor, box, Keys.Enter);
        Assert.AreEqual(Tree.Replace("- e", "- \n- e"), box.Text);
        Type(box, 'n');
        Assert.AreEqual("a n e f end", Rows(box));
        Key(editor, box, Keys.Control | Keys.Z); Key(editor, box, Keys.Control | Keys.Z);
        Assert.AreEqual(Tree, box.Text);
        // deleting into them shows them first
        box.Select(box.Text.IndexOf('a') + 1, 0); Key(editor, box, Keys.Delete);
        Assert.AreEqual(Tree, box.Text); Assert.AreEqual("a b c d e f end", Rows(box));
        Click(box, "e", Arrow);
        box.Select(box.Text.IndexOf("end"), 0); Key(editor, box, Keys.Back);
        Assert.AreEqual(Tree, box.Text); Assert.AreEqual("a b c d e f end", Rows(box));
        // under a folded item it would be out of sight
        Click(box, "a", Arrow);
        box.Select(box.Text.IndexOf('e'), 0); Key(editor, box, Keys.Tab);
        Assert.AreEqual("a b c d e f end", Rows(box));
        Assert.AreEqual(box.Text.IndexOf('e'), box.SelectionStart, "the cursor stays with the item");
    }, Tree);

    // Folded and unfolded in any order, everything looks as before: items without words, too, all of whose text is hidden.
    [TestMethod]
    [DataRow("- a\n  - x\n  - \n  - \n    - \n      - \n    - \n  - \n- i\n  - **h**\n- ")]
    [DataRow("- \n  - \n    - \n- \n  - ")]
    [DataRow("1. \n   - \n     1. \n   - \n2. \n   - ✅ \n     - \n3. x")]
    [DataRow("- a\n  - ✅ b\n    - \n\n  - c\n    more\n    - \n- \n  - d\nend")]
    public void Folding_leaves_no_trace_in_the_look(string text) => InWindow((editor, box) =>
    {
        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        void Fold(Action<MarkdownFolds> change) { typeof(TextEditor).GetMethod("Fold", Own)!.Invoke(editor, new object[] { change, 0 }); Application.DoEvents(); }
        var lines = MarkdownStyle.Of(box.Text);
        string Places() => string.Join(" ", lines.Select(l => box.GetPositionFromCharIndex(l.Start + l.Text.Length)));
        foreach (bool editing in new[] { false, true })
        {
        if (editing) editor.BeginEdit(); else editor.EndEditing();
        box.Select(MarkdownKeys.Place(box.Text, lines, 0), 0); Wait(Task.Delay(10));      // (a line that is never folded)
        var (look, places) = (box.Rtf, Places());
        void Same(string step) { Wait(Task.Delay(10)); Assert.AreEqual(places, Places(), step); Assert.AreEqual(look, box.Rtf, step); }
        var parents = Enumerable.Range(0, lines.Count).Where(i => MarkdownFolds.Under(lines, i) != null).ToList();
        foreach (int i in parents) { Fold(f => f.Toggle(i)); Fold(f => f.Toggle(i)); Same($"line {i}"); }
        Fold(f => f.All(true)); Fold(f => f.All(false)); Same("all");
        foreach (int i in parents) Fold(f => f.Toggle(i));
        foreach (int i in parents) Fold(f => f.Toggle(i));
        Same("from outside");
        foreach (int i in parents) Fold(f => f.Toggle(i));
        foreach (int i in Enumerable.Reverse(parents)) Fold(f => f.Toggle(i));
        Same("from inside");
        }
        // typing in each line that is seen while the others are folded: the look is that of a text painted anew
        Fold(f => f.All(true));
        foreach (int start in lines.Where((l, i) => l.Depth == 0 && l.Text.Length > 0).Select(l => l.Start).Reverse())
        {
            box.Select(MarkdownKeys.Place(box.Text, MarkdownStyle.Of(box.Text), start), 0); Type(box, 'z');
            var typed = box.Rtf;
            typeof(TextEditor).GetMethod("Restyle", Own)!.Invoke(editor, new object[] { true });
            Assert.AreEqual(box.Rtf, typed, $"typed at {start}");
        }
    }, text);

    // What the menu of an item's mark offers; a click on the mark puts the cursor where that menu works.
    [TestMethod] public void New_items_from_an_items_mark() => InWindow((editor, box) =>
    {
        Click(box, "a", Arrow);
        box.Select(box.Text.IndexOf('a'), 0);
        editor.NewItem(under: false); Type(box, 'n');
        Assert.AreEqual(Tree.Replace("- e", "- n\n- e"), box.Text);
        Assert.AreEqual("a n e f end", Rows(box));
        box.Select(box.Text.IndexOf('a'), 0);
        editor.NewItem(under: true); Type(box, 'm');
        Assert.AreEqual(Tree.Replace("- e", "  - m\n- n\n- e"), box.Text);
        Assert.AreEqual("a b c d m n e f end", Rows(box), "a new one is seen");
        Key(editor, box, Keys.Control | Keys.Z); Key(editor, box, Keys.Control | Keys.Z);
        Assert.AreEqual(Tree.Replace("- e", "- n\n- e"), box.Text);
    }, Tree);

    // The lines under the item the cursor is on, and no others, have the accent colour; while reading only once it was clicked into.
    [TestMethod] public void The_lines_under_the_active_item_are_coloured() => InWindow((editor, box) =>
    {
        // between two items of one level, on the line that joins them
        bool Lit(string word)
        {
            var p = At(box, word);
            using var picture = new Bitmap(box.Width, box.Height);
            box.DrawToBitmap(picture, new(0, 0, box.Width, box.Height));
            return (from x in Enumerable.Range(p.X - 20, 14) from y in Enumerable.Range(p.Y + 17, 6) where picture.GetPixel(x, y).ToArgb() == TextEditor.LitColor.ToArgb() select x).Any();
        }
        string All() => string.Join(" ", new[] { "a", "b", "d", "e" }.Where(Lit));
        void Go(string word) { box.Select(box.Text.IndexOf(word), 0); Wait(Task.Delay(30)); }
        Go("a"); Assert.AreEqual("a b", All());
        Go("b"); Assert.AreEqual("b", All());
        Go("c"); Assert.AreEqual("", All());
        Go("e"); Assert.AreEqual("e", All());
        Go("end"); Assert.AreEqual("", All());
        Go("a"); editor.SelectBranch(); Wait(Task.Delay(30)); Assert.AreEqual("a b", All());
    }, Tree);

    // Only the colours change then: a new shape would have Windows paint the lines and the text under them again, which blinks.
    [TestMethod] public void Moving_between_items_leaves_the_shape_of_the_lines_alone() => InWindow((editor, box) =>
    {
        void Go(string word) { box.Select(box.Text.IndexOf(word), 0); Wait(Task.Delay(30)); }
        Go("a");
        var layer = box.Controls.Cast<Control>().Single(c => c.GetType().Name == "ListLayer");
        var shape = layer.Region;
        foreach (var word in new[] { "b", "e", "end", "a" }) { Go(word); Assert.AreSame(shape, layer.Region, word); }
        // the mouse over one item after another: their arrows come and go
        var hover = typeof(TextEditor).GetMethod("Hover", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, new[] { typeof(Point) })!;
        foreach (var word in new[] { "a", "b", "c", "e", "end" }) { var p = At(box, word); hover.Invoke(editor, new object[] { new Point(p.X + 2, p.Y + 5) }); Wait(Task.Delay(20)); Assert.AreSame(shape, layer.Region, "over " + word); }
    }, Tree);

    [TestMethod] public void While_reading_a_branch_is_selected_and_nothing_is_active_at_first() => OnItsThread((editor, path) =>
    {
        editor.Size = new Size(500, 407);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show();
        editor.EndEditing(); Wait(editor.Open(path));
        editor.Input.Focus(); Wait(Task.Delay(50));
        var active = typeof(TextEditor).GetField("_active", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.AreEqual(-1, active.GetValue(editor));
        Click(editor.Input, "c", -2);
        Assert.AreEqual(2, active.GetValue(editor));
        editor.Input.Select(editor.Input.Text.IndexOf('b'), 0); editor.SelectBranch();
        Assert.AreEqual("  - b\n    - c\n", editor.Input.SelectedText);
        Assert.IsTrue(editor.Input.ReadOnly); Assert.AreEqual(Tree, editor.Input.Text);
    }, Tree, ".md");

    [TestMethod]
    [DataRow(false)] [DataRow(true)]
    public void An_item_is_selected_with_all_under_it(bool folded) => InWindow((editor, box) =>
    {
        void Pick(string word) { box.Select(box.Text.IndexOf(word), 0); editor.SelectBranch(); Wait(Task.Delay(20)); }
        if (folded) { Click(box, "a", Arrow); Click(box, "e", Arrow); }
        const string A = "- a\n  - b\n    - c\n  - d\n";
        Pick("a");
        Assert.AreEqual(A, box.SelectedText);
        Assert.AreEqual(folded ? "a b c d e end" : "a b c d e f end", Rows(box), "unfolded to be selected");
        DataObject? copied = null;
        var was = TextEditor.ToClipboard; TextEditor.ToClipboard = d => copied = d;
        try { editor.Copy(asSource: true); } finally { TextEditor.ToClipboard = was; }
        Assert.AreEqual(A.Replace("\n", "\r\n"), copied!.GetText());
        foreach (var key in new[] { Keys.Delete, Keys.Back })
        {
            Pick("a"); Key(editor, box, key);
            Assert.AreEqual(Tree[A.Length..], box.Text, key.ToString());
            Key(editor, box, Keys.Control | Keys.Z);
            Assert.AreEqual(Tree, box.Text, "undone");
        }
        Pick("a"); Type(box, 'q');
        Assert.AreEqual("q\n" + Tree[A.Length..], box.Text, "typed over");
        Key(editor, box, Keys.Control | Keys.Z); if (box.Text != Tree) Key(editor, box, Keys.Control | Keys.Z);
        Assert.AreEqual(Tree, box.Text);
        Pick("e"); Key(editor, box, Keys.Tab);
        Assert.AreEqual(A + "  - e\n    - f\nend", box.Text, "a level in");
    }, Tree);

    [TestMethod] public void A_folded_table_comes_back_as_it_was() => InWindow((editor, box) =>
    {
        var text = box.Text;
        int two = At(box, "two").X, end = At(box, "end").Y;
        Click(box, "a", Arrow);
        Assert.AreEqual("a end", Rows(box));
        Click(box, "a", Arrow);
        Assert.AreEqual((two, end), (At(box, "two").X, At(box, "end").Y));
        Assert.AreEqual(text, box.Text); Assert.IsFalse(editor.Changed);
    }, "- a\n  - b\n    | a longer cell | two |\n    |---|---|\n    | three | four |\n- end");

    [TestMethod] public void The_folded_item_stays_in_place_in_a_long_text() => InWindow((editor, box) =>
    {
        for (int i = 0; i < 4; i++) editor.Page(1);
        Wait(Task.Delay(50));
        var word = "top" + Enumerable.Range(1, 60).First(i => At(box, $"top{i} ").Y > 60);
        int y = At(box, word + " ").Y;
        Click(box, word + " ", Arrow);
        Assert.AreEqual(y, At(box, word + " ").Y, 1);
        Click(box, word + " ", Arrow);
        Assert.AreEqual(y, At(box, word + " ").Y, 1);
    }, string.Join("\n", Enumerable.Range(1, 60).Select(i => $"- top{i} x\n  - one\n  - two")));

    // What is folded under a is not seen, and the look is the one a text painted anew has.
    private static void Check(TextEditor editor, RichTextBox box, string step)
    {
        Assert.AreEqual(0, Rows(box).Split(' ').Count(r => r is "b" or "c" or "d"), step);
        var look = box.Rtf;
        typeof(TextEditor).GetMethod("Restyle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(editor, new object[] { true });
        Assert.AreEqual(box.Rtf, look, step);
    }

    private static void Type(RichTextBox box, char c) { SendMessageW(box.Handle, 0x102, c, 0); Wait(Task.Delay(20)); }

    // as the message loop does it: the editor's key first, else the box's own
    private static void Key(TextEditor editor, RichTextBox box, Keys key)
    {
        var m = typeof(TextEditor).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        if (!(bool)m.Invoke(editor, new object[] { new Message(), key })!) { SendMessageW(box.Handle, 0x100, (nint)(key & Keys.KeyCode), 0); if (key == Keys.Back) SendMessageW(box.Handle, 0x102, 8, 0); }
        Wait(Task.Delay(20));
    }

    [DllImport("user32.dll")] private static extern nint SendMessageW(nint h, int msg, nint w, nint l);
}
