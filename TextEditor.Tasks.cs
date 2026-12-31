using System.Drawing.Drawing2D;

namespace Twin;

// TextEditor: tasks, the items with a square or a check mark in place of their bullet (TaskMarks). Their emoji are drawn as check boxes, in the place and by the
// way of the other emoji (TextEditor.Emoji). While reading, a click on the box of an open one completes it, once that is confirmed.
internal sealed partial class TextEditor
{
    internal Func<string, bool>? AskComplete;      // for tests: in place of the dialog

    private bool CanComplete(int n) => !Edits && _doc != null && !_loading && !Locked && TaskMarks.Of(_lines[n]) == TaskState.Open;

    // It is saved and accepted at once, as at the end of the editing: nothing is marked and nothing left to discard. In a text shown only to be read for a while (OnlyRead)
    // it is one more change of the editing that goes on afterwards.
    private void CompleteTask(int n)
    {
        var (doc, text, l) = (_doc, _box.Text, _lines[n]);
        if (TaskMarks.Complete(l) is not { } change) return;
        int words = l.Start + MarkdownLayout.WordsAt(l);
        var name = MarkdownHtml.Of(text, words, l.Start + l.Text.Length - words).Plain.Trim();
        if (name.Length > 200) name = name[..200] + "…";
        var question = "Mark this task as completed?" + (name.Length > 0 ? "\n\n" + name : "");
        if (!(AskComplete?.Invoke(question) ?? DarkDialog.Confirm(FindForm()!, "Complete task", question, "Complete"))) return;
        if (IsDisposed || _doc != doc || _box.Text != text || Edits || Locked) return;      // (it has changed meanwhile)
        Make(change);
        _ = Save();
        if (!_onlyRead)
        {
            _doc?.Accept();
            ChangesFromHere();
        }
        MoveChanges();
        StatusChanged?.Invoke();
    }

    private static readonly Dictionary<(TaskState, int, int, int), Bitmap> TaskBoxes = new();

    // The box of a task, `side` pixels wide: an empty one, or a filled one with a check mark in the colours of the app's check boxes, toned down.
    internal static Bitmap TaskBox(TaskState state, int side)
    {
        var p = Theme.P;
        var ink = state == TaskState.Done ? Theme.Blend(p.Back, p.Accent, 0.55) : Theme.Blend(p.Back, p.Text, 0.6);
        var key = (state, side, ink.ToArgb(), p.Back.ToArgb());
        if (TaskBoxes.TryGetValue(key, out var known)) return known;
        var picture = new Bitmap(side, side);
        using var g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        float line = Math.Max(1, side * 0.09f), round = side * 0.24f;
        if (state == TaskState.Done)
        {
            using (var shape = Gfx.Round(new RectangleF(0, 0, side, side), round)) using (var fill = new SolidBrush(ink)) g.FillPath(fill, shape);
            using var pen = new Pen(p.Back, Math.Max(1.4f, side * 0.12f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, [new PointF(side * .26f, side * .53f), new(side * .44f, side * .71f), new(side * .75f, side * .31f)]);
        }
        else
        {
            using var shape = Gfx.Round(new RectangleF(line / 2, line / 2, side - line, side - line), round);
            using var pen = new Pen(ink, line);
            g.DrawPath(pen, shape);
        }
        return TaskBoxes[key] = picture;
    }
}
