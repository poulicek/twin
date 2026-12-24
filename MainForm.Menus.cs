using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Twin;

// Menus: places, history, the quick menu, Git entries, the Explorer menu.
internal sealed partial class MainForm
{
    // ---- places (system folders, hot paths, drives) --------------------------------------------------------------
    // A small Segoe Fluent glyph as a menu icon (only a few significant entries get one).
    private Bitmap MenuGlyph(string glyph)
    {
        int s = (int)Math.Round(16 * DeviceDpi / 96.0);
        var bm = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bm);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var f = Ui.IconFont(s * 0.85f); using var b = new SolidBrush(Theme.P.Text);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph, f, b, new RectangleF(0, 0, s, s), sf);
        return bm;
    }

    private void ShowPlaces(PaneView pane) => ShowPlaces(pane, pane.PointToScreen(new Point(0, Px(46))));      // by key: below the address bar

    private void ShowPlaces(PaneView pane, Point screen)
    {
        pane.Focus();
        using var m = new NativeMenu();
        var cur = pane.Path;
        if (cur.Length > 0 && pane.Narrow)      // the address bar has no room for the path: it is here
        {
            foreach (var (label, path) in pane.Where.Crumbs()) m.Add(label, () => pane.Navigate(path), isChecked: PaneLocation.Same(path, cur));
            m.Add("Copy path", pane.CopyPath);
            m.AddSeparator();
        }
        if (cur.Length > 0)
        {
            m.Add(_saved.IsFavorite(cur) ? "Remove from favorites\tCtrl+D" : "Add to favorites\tCtrl+D", () => ToggleFavorite(pane), !IsPreset(cur), icon: MenuGlyph(_saved.IsFavorite(cur) ? "\uE735" : "\uE734"));
            m.Add(_saved.IsHome(cur) ? "Reset Home folder" : "Set as Home folder", () => ToggleHome(pane), icon: MenuGlyph("\uE80F"));
            m.AddSeparator();
        }
        for (int n = 1; n <= 9; n++)
        {
            var p = _saved.Hot(n);
            if (p == null) continue;
            var name = _saved.OwnHot(n) && !OnlinePath.Is(p) ? p : Places.NameOf(p);
            m.Add($"{name}\tCtrl+{n}", () => pane.Navigate(p), isChecked: string.Equals(p, cur, StringComparison.OrdinalIgnoreCase));
        }
        var favs = _saved.Favorites();
        if (favs.Count > 0)
        {
            m.AddSeparator();
            foreach (var f in favs) m.Add($"\u2605 {f.Name}" + (f.Number <= 9 ? $"\t{FavKey(f.Number)}" : ""), () => OpenFavorite(pane, f.Path), f.There, PaneLocation.Same(f.Path, cur));
        }
        m.AddSeparator();
        AddOnline(m, pane);
        var extra = Places.Extra();
        if (extra.Count > 0)
        {
            m.AddSeparator();
            foreach (var x in extra) { var pp = x.Path; m.Add(x.Name, () => pane.Navigate(pp), isChecked: string.Equals(pp, cur, StringComparison.OrdinalIgnoreCase)); }
        }
        m.AddSeparator();
        var drives = DriveInfo.GetDrives();
        var about = Promptly.Ask(drives, d => d.IsReady ? $"   {d.VolumeLabel}  ({Native.FormatSize(d.AvailableFreeSpace)} free)" : "", late: "", failed: "");
        foreach (var (d, more) in drives.Zip(about))
        {
            string label = d.Name.TrimEnd('\\') + more;
            var root = d.Name;
            m.Add(label, () => pane.Navigate(root), isChecked: cur.StartsWith(root, StringComparison.OrdinalIgnoreCase), icon: MenuGlyph("\uEDA2"));
        }
        m.Show(Handle, screen);
    }

    // Right-click on the Back / Forward button: the list of folders that button can jump to.
    private void ShowNavHistory(PaneView pane, Point screen, bool back)
    {
        var list = pane.HistoryList(back).Take(20).ToList();
        if (list.Count == 0) return;
        pane.Focus();
        using var m = new NativeMenu();
        foreach (var (label, idx) in list)
        {
            int n = idx;
            m.Add(label, () => pane.GoHistory(back, n));
        }
        m.Show(Handle, screen);
    }

    // The view button where both fit.
    private void ShowViewChoice(PaneView pane, Point screen)
    {
        pane.Focus();
        using var m = new NativeMenu();
        m.Add("Tiles", pane.ToggleTiles, icon: MenuGlyph("\uE80A"));
        m.Add("Enlarged preview", pane.OpenPreviewLarge, icon: MenuGlyph("\uE890"));
        m.Show(Handle, screen);
    }

    private void ShowHistory()
    {
        var list = _active.History().Take(25).ToList();
        if (list.Count == 0) return;
        using var m = new NativeMenu();
        foreach (var p in list) { var pp = p; m.Add(pp, () => _active.Navigate(pp)); }
        m.Show(Handle, _active.PointToScreen(new Point(Px(40), Px(48))));
    }

    // ---- context menus: the simple one is instant, the full Explorer menu (every shell extension) is slow ----------------
    private void ShowContext(PaneView pane, Point screen, ContextKind kind)
    {
        if (kind == ContextKind.Drive)      // the icon in the address bar: the menu of the drive the panel is on
        {
            if (pane.InOnline || pane.InZip || pane.InResults || System.IO.Path.GetPathRoot(pane.Path) is not { Length: > 0 } root) return;
            ShowQuick(pane, screen, new Entry { IsDir = true, IsDrive = true, Name = root, Stem = root, Ext = "" });
            return;
        }
        if (kind == ContextKind.Quick || pane.InOnline) ShowQuick(pane, screen); else ShowShell(pane, screen, kind);
    }

    private void ShowQuick(PaneView pane, Point screen, Entry? driveEntry = null)
    {
        var cur = driveEntry ?? pane.Current;
        bool onItem = driveEntry != null || pane.ContextOnItem && cur != null && !cur.IsUp;
        bool onUp = driveEntry == null && pane.ContextOnItem && cur != null && cur.IsUp;      // "..": the folder that is shown, as an item
        List<Entry> targets = new();
        if (onItem) { targets = driveEntry != null ? new List<Entry>() : pane.Targets(); if (!targets.Contains(cur!)) targets = new List<Entry> { cur! }; }
        bool single = targets.Count == 1;
        using var m = new NativeMenu();
        // a folder that was still opening may have arrived meanwhile: the items of the menu are not those on the screen then
        var (path, results) = (pane.Path, pane.InResults);
        m.StillValid = () => { if (pane.Path == path && pane.InResults == results) return true; pane.ShowMessage("The panel shows something else now"); return false; };
        // which rows there are is QuickMenu's rule; here they are only drawn and run
        bool drive = onItem && cur!.IsDrive;
        var at = At(pane, targets, clip: true);
        var account = !drive && pane.InOnline ? OnlineServices.SignedAccount(pane.Path) : null;
        var git = drive || pane.InOnline || pane.InZip ? new List<GitEntry>() : GitOffer.For(pane.GitInfo, pane.Path, pane.InResults, onUp, targets, pane.PathOf);
        var rows = QuickMenu.For(new QuickContext(at, drive, pane.InCloud, account?.Label, git, drive && DriveEject.Can(cur!.Name)));
        foreach (var row in rows)
        {
            if (row.Act == QuickAct.Separator) { m.AddSeparator(); continue; }
            var run = QuickAction(row, pane, screen, targets, cur, account);
            m.Add(row.Text, run, row.Enabled);
        }
        m.Show(Handle, screen);
    }

    private Action QuickAction(QuickRow row, PaneView pane, Point screen, List<Entry> targets, Entry? cur, OnlineAccount? account)
    {
        var first = targets.Count > 0 ? targets[0] : null;
        string Full() => pane.PathOf(first!);
        switch (row.Act)
        {
            case QuickAct.DriveOpen: return () => pane.Open(cur);
            case QuickAct.DriveExplorer: { var d = pane.PathOf(cur!); return () => OpenInExplorer(d); }
            case QuickAct.DriveTerminal: { var d = pane.PathOf(cur!); return () => Native.Terminal(d); }
            case QuickAct.DriveEject: { var d = pane.PathOf(cur!); return () => Eject(d); }
            case QuickAct.DriveProperties: { var d = pane.PathOf(cur!); return () => Native.Properties(Handle, d); }
            case QuickAct.Open: return () => pane.Open(first);
            case QuickAct.OpenInBrowser: return () => OpenInBrowser(pane.PathOf(first!));
            case QuickAct.OpenWith: { var f = Full(); return () => Native.OpenWith(Handle, f); }
            case QuickAct.OpenInExplorer: { var f = Full(); return () => OpenInExplorer(f); }
            case QuickAct.OpenInTerminal: { var f = Full(); return () => Native.Terminal(f); }
            case QuickAct.Reveal: return RevealInExplorer;
            case QuickAct.Cut: return () => _files.Copy(true, targets);
            case QuickAct.Copy: return () => _files.Copy(false, targets);
            case QuickAct.Paste: return _files.Paste;
            case QuickAct.CopyPath: return () => { Clipboard.SetText(string.Join("\r\n", targets.Select(pane.PathOf))); pane.ShowMessage("Path copied"); };
            case QuickAct.Share: return () => { if (!Native.ShareItems(Handle, targets.Select(pane.PathOf).ToList())) pane.ShowMessage("Share is not available: " + Native.LastShareError); };
            case QuickAct.Compress: return () => _files.Compress(targets);
            case QuickAct.ExtractHere: return () => _files.Extract(true, targets);
            case QuickAct.ExtractToFolder: return () => _files.Extract(false, targets);
            case QuickAct.ExtractToOther: case QuickAct.CopyToOther: return () => _files.CopyMove(false, targets);
            case QuickAct.MoveToOther: return () => _files.CopyMove(true, targets);
            case QuickAct.ExtractAll: return () => _files.Extract(false);
            case QuickAct.KeepOnDevice: { var paths = targets.Select(pane.PathOf).ToList(); return () => { Native.CloudPin(paths, true); pane.ShowMessage("Downloading…"); }; }
            case QuickAct.FreeUpSpace: { var paths = targets.Select(pane.PathOf).ToList(); return () => { Native.CloudPin(paths, false); pane.ShowMessage("Freeing up space…"); }; }
            case QuickAct.Rename: return () => pane.BeginRename(targets.Count > 1);
            case QuickAct.Delete: case QuickAct.DeleteFromArchive: return () => _files.DeleteItems(false, targets);
            case QuickAct.Properties: { var f = Full(); return () => Native.Properties(Handle, f); }
            case QuickAct.OpenFolderInBrowser: return () => OpenInBrowser(pane.Path);
            case QuickAct.New: return MakeDir;
            case QuickAct.Refresh: return pane.Reload;
            case QuickAct.TerminalHere: return () => Native.Terminal(pane.Path);
            case QuickAct.PropertiesHere: return () => Native.Properties(Handle, pane.Path);
            case QuickAct.SignOut: return () => SignOut(account!);
            case QuickAct.Git: { var e = row.Git!; return () => { if (e.Verb == GitVerb.Pull) GitPull(pane, e.Scope); else if (e.Verb == GitVerb.Push) GitPush(pane, e.Scope); else GitRestore(pane, e.Scope); }; }
            case QuickAct.MoreOptions: return () => ShowShell(pane, screen, ContextKind.Full);
            default: throw new InvalidOperationException(row.Act.ToString());
        }
    }

    // Both panels leave the drive first (a panel keeps the folder open to watch it), then Windows ejects it; if something else holds it, Windows says what.
    private async void Eject(string root)
    {
        foreach (var p in new[] { _l, _r }) if (DriveEject.On(root, p.Path)) p.Navigate("");
        if (DriveEject.On(root, Environment.CurrentDirectory)) Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await Task.Delay(300);      // (listings that were under way let go of their folder)
        Cursor = Cursors.AppStarting;
        try { _active.ShowMessage(DriveEject.Run(Handle, root) ? "Ejecting " + root.TrimEnd('\\') + "…" : root.TrimEnd('\\') + " cannot be ejected"); }
        finally { Cursor = Cursors.Default; }
    }

    private async void GitRestore(PaneView pane, GitScope scope)
    {
        if (!DarkDialog.Confirm(this, "Git restore", $"Restore {scope.Name} to the last commit?\n\nChanges are discarded for good, also those already staged for a commit; a file that was only added to git is deleted. New files that git does not track yet are not touched.", "Restore", true)) return;
        using var work = _work.Start("restoring"); using var busy = pane.Busy("Git restore…");
        var (ok, text) = await Task.Run(() => Git.Restore(scope.Dir, scope.Paths));
        pane.Reload();
        if (ok) pane.ShowMessage("Git: restored " + scope.Name);
        else DarkDialog.Info(this, "Git restore", "Nothing was restored.\n\n" + text, 560);
    }

    private async void GitPull(PaneView pane, GitScope scope)
    {
        using var work = _work.Start("pulling"); using var busy = pane.Busy("Git pull…");
        var (ok, text) = await Task.Run(() => Git.Pull(scope.Dir));
        pane.Reload();
        if (ok) pane.ShowMessage(text.Contains("Already up to date") ? "Git: already up to date" : "Git: pulled");
        else DarkDialog.Info(this, "Git pull", "The pull did not work.\n\n" + text, 560);
    }

    private async void GitPush(PaneView pane, GitScope scope)
    {
        if (await Task.Run(() => Git.Look(scope.Dir, scope.Paths)) is not { } now) { pane.ShowMessage("Git does not answer in " + scope.Dir); return; }
        var ask = GitOffer.Before(now, scope); string? message = null;
        if (ask.Step == GitStep.Nothing) { pane.ShowMessage(ask.Text); return; }
        if (ask.Step == GitStep.Push) { if (!DarkDialog.Confirm(this, "Git push", ask.Text, "Push")) return; }
        else if (string.IsNullOrEmpty(message = DarkDialog.Prompt(this, "Git commit & push", ask.Text, "", 0)?.Trim())) return;
        using var work = _work.Start("pushing"); using var busy = pane.Busy("Git commit & push…");
        var (ok, text) = await Task.Run(() => Git.CommitAndPush(scope.Dir, message, now.Upstream.Length > 0, scope.Paths, now.Inner));
        pane.Reload();
        if (ok) pane.ShowMessage(message != null ? "Git: committed and pushed" : "Git: pushed");
        else DarkDialog.Info(this, "Git commit & push", text, 560);
    }

    private void ShowShell(PaneView pane, Point screen, ContextKind kind)
    {
        if (pane.Where.Refusal is { } why) { pane.ShowMessage(why); return; }      // the shell knows neither archives nor OneDrive
        var cur = pane.Current;
        List<string> paths;
        if (kind == ContextKind.Directory || cur == null || cur.IsUp || !pane.ContextOnItem)
        {
            if (pane.Path.Length == 0) return;
            paths = new List<string> { pane.Path };
        }
        else
        {
            var t = pane.Targets();
            if (!t.Contains(cur)) t = new List<Entry> { cur };
            paths = t.Select(pane.PathOf).ToList();
        }
        if (paths.Select(p => Path.GetDirectoryName(p.TrimEnd('\\'))).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) { pane.ShowMessage("The Explorer menu works only for items of one folder"); return; }
        Cursor = Cursors.AppStarting;
        try { using var free = FolderWatch.LetGo(paths); if (ShellMenu.Show(Handle, paths, screen, (ModifierKeys & Keys.Shift) != 0)) RefreshBoth(); }
        finally { Cursor = Cursors.Default; }
    }
}
