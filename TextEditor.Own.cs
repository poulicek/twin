namespace Twin;

// TextEditor: Twin's own changes of the box. While one is under way the listeners are told what it is (nothing it does is taken for typing or for the
// user moving the cursor), and the box shows nothing half done.
internal sealed partial class TextEditor
{
    [Flags] private enum Own { None = 0, Filling = 1, Styling = 2, Making = 4 }      // the text put in; the look put on; the selection moved about
    private Own _own;

    private bool _filling => (_own & Own.Filling) != 0;
    private bool _styling => (_own & Own.Styling) != 0;
    private bool _making => (_own & Own.Making) != 0;

    private void During(Own what, Action change)
    {
        var was = _own;
        _own |= what;
        try { change(); }
        finally { _own = was; }
    }

    // What stays where it was on the screen over a change.
    private enum Keep { Nothing, Scroll, Line }

    // A change of the text, or of which of its lines are seen, made in one: nothing is drawn until it is done; only then can anything be measured (`then`:
    // what is looked at anew); and the view is put back last, when the heights are those that stay. False: the line to be kept is not seen any more.
    private bool AtOnce(Action change, Anew then, Keep keep = Keep.Nothing, int line = -1)
    {
        const Anew Measured = Anew.Rows | Anew.Columns;
        var scroll = _box.ScrollAt;
        int y = keep == Keep.Line ? _box.PlaceOf(_lines[line].Start).Y : 0;
        _box.Hold(true);
        try { change(); }
        finally { _box.Hold(false); }
        Relook(then & Measured);
        bool kept = keep != Keep.Line || line < _lines.Count && !Hidden(line);
        if (keep == Keep.Scroll) _box.ScrollAt = scroll;
        // (past the end too, where folding there has left less text than the view: else what is above would come down to meet what folds up)
        else if (keep == Keep.Line && kept && _box.PlaceOf(_lines[line].Start).Y - y is var moved && moved != 0) _box.StayAt(_box.ScrollAt.Y + moved);
        Relook(then & ~Measured);
        return kept;
    }

    private sealed partial class Box
    {
        // Runs `paint` (which moves the selection) without the screen, the scroll position, the selection or the undo history showing it.
        // `frozen` false: for what changes where the text stands (tab stops). The box does not lay it out anew when told while frozen.
        public void Quietly(Action paint, bool frozen = true)
        {
            int at = SelectionStart, length = SelectionLength;
            var scroll = ScrollAt;
            int anchor = Anchor(), y = GetPositionFromCharIndex(anchor).Y;
            Still(frozen, doc =>
            {
                doc?.Undo(-9999995 /* tomSuspend */, IntPtr.Zero);
                try { paint(); }
                finally
                {
                    Select(at, length);
                    doc?.Undo(-9999994 /* tomResume */, IntPtr.Zero);
                }
            }, () => PutBack(scroll, anchor, y));
        }

        // Runs `change`, which moves the selection about, without it or anything half done being seen. The change stays in the undo history.
        public void Unseen(Action change)
        {
            var scroll = ScrollAt;
            Still(true, _ => change(), () => { ScrollAt = scroll; BringInSight(far: false); });
        }

        // `place` puts the view where it belongs, last: thawing, the box scrolls to the cursor.
        private void Still(bool freeze, Action<ITextDocument?> change, Action place)
        {
            var doc = Document();
            Hold(true);
            if (freeze) doc?.Freeze(IntPtr.Zero);
            try { change(doc); }
            finally
            {
                if (freeze) doc?.Unfreeze(IntPtr.Zero);
                place();
                Hold(false);
                if (doc != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(doc);
                Invalidate();
            }
        }
    }
}
