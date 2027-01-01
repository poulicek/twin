using System.Runtime.InteropServices;

namespace Twin;

// MainForm: photos and videos from a card (MediaCard): offered when one is put in, or asked for (Ctrl+Shift+I, the menu of a drive). The dialog is the one of F5 / F6 (TransferDialog.Import.cs),
// not modal: Twin can be used while it is open.
internal sealed partial class MainForm
{
    private TransferDialog? _import;
    private string _importCard = "";
    private bool _askingImport;

    private async void DrivesChanged(bool came, List<string> roots)
    {
        if (!came) { if (_import != null && roots.Contains(_importCard, StringComparer.OrdinalIgnoreCase)) _import.Close(); return; }
        // every window of Twin hears of it at the same moment: the topmost one goes on, and the one that has taken the card's name keeps the others away
        if (!_ready || !TwinWindows.IsTop(Handle, TwinWindows.Main)) return;
        _s.Refresh(); if (!_s.ImportOffer) return;
        foreach (var root in roots)
        {
            if (!await MediaCard.Arrived(root)) continue;
            while (!Enabled && !IsDisposed) await Task.Delay(500);      // (a dialog is open: it comes after it)
            if (IsDisposed || Disposing) return;
            _s.Refresh();
            if (_import == null && _s.ImportOffer && await Task.Run(() => Directory.Exists(root)) && !IsDisposed) OpenImport(root, unasked: true);
        }
    }

    // Asked for: the card that is there, a choice of several.
    private async void Import()
    {
        if (_import != null) { _import.Activate(); return; }
        if (_askingImport) return;
        _askingImport = true; var pane = _active;
        try
        {
            List<string> cards; using (pane.Busy("Looking for a card…")) cards = await Task.Run(MediaCard.Find);
            if (IsDisposed) return;
            if (cards.Count == 0) { pane.ShowMessage("No card with photos or videos found"); return; }
            if (cards.Count == 1) { OpenImport(cards[0], unasked: false); return; }
            using var m = new NativeMenu();
            foreach (var c in cards) m.Add("Import from " + c.TrimEnd('\\'), () => OpenImport(c, unasked: false), icon: MenuGlyph("\uEDA2"));
            m.Show(Handle, pane.PointToScreen(new Point(Px(40), Px(48))));
        }
        finally { _askingImport = false; }
    }

    private void OpenImport(string card, bool unasked)
    {
        if (_import != null) { if (!unasked) _import.Activate(); return; }
        Mutex? one = null;
        if (unasked) { one = new Mutex(true, "Twin.import." + card[0], out bool mine); if (!mine) { one.Dispose(); return; } }
        _s.Refresh();
        var d = new TransferDialog(new("Import", "to the folder:", new(), _s.ImportTo.FirstOrDefault() ?? "", "")
        {
            Patterns = NamesUsed, Used = NameUsed, Forgotten = NameForgotten, Skip = _s.ImportSkip,
            Files = new(card, card, true, () => _s.RecentSearches,
                t => _s.Change(s => SearchSuggestions.Record(s.RecentSearches, t)), t => _s.Change(s => SearchSuggestions.Forget(s.RecentSearches, t))),
            To = new(() => _s.ImportTo, Native.Known(Native.Pictures), ImportPreset.Name(_s), t => _s.Change(s => ImportPreset.Forget(s.ImportTo, t)),
                _s.ImportOffer, on => _s.Change(s => s.ImportOffer = on), unasked),
        });
        _import = d; _importCard = card;
        d.FormClosed += (_, _) =>
        {
            _import = null; one?.ReleaseMutex(); one?.Dispose();
            if (d._result is not { Found: not null } a || IsDisposed || Disposing) return;
            _s.Change(s => ImportPreset.Keep(s, a.Root, a.Name, a.Skip));
            _files.Import(card, a);
        };
        // while Twin is minimized its dialogs are hidden with it: then it stands on its own
        if (WindowState == FormWindowState.Minimized) { d.ShowInTaskbar = true; d.Icon = Icon; d.Show(); } else d.Show(this);
        if (unasked && Form.ActiveForm == null) { var f = new Flash { Size = Marshal.SizeOf<Flash>(), Window = d.Owner == null ? d.Handle : Handle, How = 2 | 12 /* FLASHW_TRAY | FLASHW_TIMERNOFG */, Count = 3 }; FlashWindowEx(ref f); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Flash { public int Size; public IntPtr Window; public int How, Count, Timeout; }
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref Flash f);
}
