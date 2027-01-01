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

    private void ShowPlaces(PaneView pane, Point screen)
    {
        pane.Focus();
        using var m = new NativeMenu();
        var cur = pane.Path;
        if (pane.OffersSearch)
        {
            m.Add(Commands.Menu("Search here", Cmd.Search), pane.UserSearch, icon: MenuGlyph("\uE721"));
            m.AddSeparator();
        }
        var drives = DriveInfo.GetDrives();
        var about = Promptly.Ask(drives, d => d.IsReady ? $"   {d.VolumeLabel}  ({Native.FormatSize(d.AvailableFreeSpace)} free)" : "", late: "", failed: "");
        foreach (var (d, more) in drives.Zip(about))
        {
            string label = d.Name.TrimEnd('\\') + more;
            var root = d.Name;
            m.Add(label, () => pane.Navigate(root), isChecked: cur.StartsWith(root, StringComparison.OrdinalIgnoreCase), icon: MenuGlyph("\uEDA2"));
        }
        foreach (var root in Promptly.Ask([Devices.Shared], d => d.Roots(), late: new(), failed: new(), wait: 1000)[0])
            m.Add(OnlinePath.Leaf(root), () => pane.Navigate(root), isChecked: FileRoute.IntoItself(root, true, cur), icon: MenuGlyph("\uE722"));
        m.AddSeparator();
        for (int n = 1; n <= 9; n++)
        {
            var p = _saved.Hot(n);
            if (p == null) continue;
            var name = _saved.OwnHot(n) && !OnlinePath.Is(p) ? p : Places.NameOf(p);
            m.Add($"{name}\t{Commands.JumpKey(Jump.HotGo, n)}", () => pane.Navigate(p), isChecked: string.Equals(p, cur, StringComparison.OrdinalIgnoreCase));
        }
        m.AddSeparator();
        AddOnline(m, pane);
        m.AddSeparator();
        m.Add(Commands.Menu("Favorites", Cmd.Favorites), () => pane.Navigate(FavoritesFolder.Root), isChecked: pane.InFavorites);
        var aim = pane.FavoriteAim();      // what Ctrl+D is about
        if (aim.Count == 0 && cur.Length > 0) aim.Add((cur, true));
        if (aim.Count > 0 && !pane.InFavorites)
        {
            var offer = _saved.Offer(aim, IsPreset, TempCopies.Default);
            m.Add(Commands.Menu(offer.Remove ? "Remove from favorites" : "Add to favorites", Cmd.ToggleFavorite), () => ToggleFavorite(pane), offer.Any, icon: MenuGlyph(offer.Remove ? "\uE735" : "\uE734"));
        }
        if (cur.Length > 0 && !pane.InFavorites)      // last: what saves the folder that is shown
        {
            m.Add(_saved.IsHome(cur) ? "Reset Home folder" : "Set as Home folder", () => ToggleHome(pane), icon: MenuGlyph("\uE80F"));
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
        m.Add("Notes", pane.OpenNotes, icon: MenuGlyph("\uE70B"));
        m.Add("Tiles", pane.ToggleTiles, icon: MenuGlyph("\uE80A"));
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
        var root = System.IO.Path.GetPathRoot(pane.Path) ?? "";
        bool device = pane.ContextOnItem && pane.Current is { } on && Commands.IsDevice(on);
        switch (QuickMenu.Which(kind, pane.NoShellItems || device, pane.InZip, pane.InResults, root.Length > 0))      // (the Explorer menu would work on the folders pointed to)
        {
            case MenuKind.Drive: ShowQuick(pane, screen, new Entry { IsDir = true, IsDrive = true, Name = root, Stem = root, Ext = "" }); break;
            case MenuKind.Quick: ShowQuick(pane, screen); break;
            case MenuKind.Shell: ShowShell(pane, screen, kind); break;
        }
    }

    private void ShowQuick(PaneView pane, Point screen, Entry? driveEntry = null)
    {
        var cur = driveEntry ?? pane.Current;
        bool onItem = driveEntry != null || pane.ContextOnItem && cur is { IsItem: true };
        bool onUp = driveEntry == null && pane.ContextOnItem && cur != null && cur.IsUp;      // "..": the folder that is shown, as an item
        var targets = QuickMenu.Aim(cur, onItem, driveEntry != null ? () => new List<Entry>() : pane.Targets);
        bool single = targets.Count == 1;
        using var m = new NativeMenu();
        // a folder that was still opening may have arrived meanwhile: the items of the menu are not those on the screen then
        var (path, results) = (pane.Path, pane.InResults);
        m.StillValid = () => { if (pane.Path == path && pane.InResults == results) return true; pane.ShowMessage("The panel shows something else now"); return false; };
        // which rows there are is QuickMenu's rule; here they are only drawn and run
        bool drive = onItem && cur!.IsDrive;
        var at = At(pane, targets, clip: true);
        var account = QuickMenu.AsksSignOut(drive, pane.InOnline) ? OnlineServices.SignedAccount(pane.Path) : null;
        var git = QuickMenu.AsksGit(drive, pane.NoShellItems, pane.InZip) ? GitOffer.For(pane.GitInfo, pane.Path, pane.InResults, onUp, targets, pane.PathOf) : new List<GitEntry>();
        var rows = QuickMenu.For(new QuickContext(at, drive, pane.InCloud, account?.Label, git, drive && !Commands.IsDevice(cur!) && DriveEject.Can(cur!.Name), driveEntry != null && pane.OffersSearch, drive && Commands.IsDevice(cur!)));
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
        var aim = new FileCommands.Aim(pane, targets);
        switch (row.Act)
        {
            case QuickAct.SearchHere: return pane.UserSearch;
            case QuickAct.DriveOpen: return () => pane.Open(cur);
            case QuickAct.DriveExplorer: { var d = pane.PathOf(cur!); return () => OpenInExplorer(d); }
            case QuickAct.DriveTerminal: { var d = pane.PathOf(cur!); return () => Native.Terminal(d); }
            case QuickAct.DriveImport: { var d = pane.Where.IsDevice ? pane.Where.Root! : pane.PathOf(cur!); return () => ImportFrom(d); }
            case QuickAct.DriveEject: { var d = pane.PathOf(cur!); return () => Eject(pane, d); }
            case QuickAct.DriveProperties: { var d = pane.PathOf(cur!); return () => Native.Properties(Handle, d); }
            case QuickAct.Open: return () => pane.Open(first);
            case QuickAct.OpenInPad: return pane.PopOut;
            case QuickAct.OpenInBrowser: return () => OpenInBrowser(pane.PathOf(first!));
            case QuickAct.OpenWith: { var f = Full(); return () => Native.OpenWith(Handle, f); }
            case QuickAct.OpenInExplorer: { var f = Full(); return () => OpenInExplorer(f); }
            case QuickAct.OpenInTerminal: { var f = Full(); return () => Native.Terminal(f); }
            case QuickAct.Reveal: return () => RevealInExplorer(pane);
            case QuickAct.Cut: return () => _files.Copy(true, aim);
            case QuickAct.Copy: return () => _files.Copy(false, aim);
            case QuickAct.Paste: return () => _files.Paste(pane);
            case QuickAct.CopyPath: return () => pane.CopyText(string.Join("\r\n", targets.Select(pane.PathOf)), "Path copied");
            case QuickAct.Share: return () => Share(pane, targets);
            case QuickAct.Compress: return () => _files.Compress(aim);
            case QuickAct.ExtractHere: return () => _files.Extract(true, aim);
            case QuickAct.ExtractToFolder: return () => _files.Extract(false, aim);
            case QuickAct.ExtractToOther: case QuickAct.CopyToOther: return () => _files.CopyMove(false, aim);
            case QuickAct.MoveToOther: return () => _files.CopyMove(true, aim);
            case QuickAct.ExtractAll: return () => _files.Extract(false, aim);
            case QuickAct.KeepOnDevice: { var paths = targets.Select(pane.PathOf).ToList(); return () => { Native.CloudPin(paths, true); pane.ShowMessage("Downloading…"); }; }
            case QuickAct.FreeUpSpace: { var paths = targets.Select(pane.PathOf).ToList(); return () => { Native.CloudPin(paths, false); pane.ShowMessage("Freeing up space…"); }; }
            case QuickAct.Rename: return () => pane.BeginRename(targets.Count > 1);
            case QuickAct.Delete: case QuickAct.DeleteFromArchive: return () => Delete(aim, false);
            case QuickAct.Properties: { var f = Full(); return () => Native.Properties(Handle, f); }
            case QuickAct.MarkCopies: return pane.MarkExtraCopies;
            case QuickAct.OpenFolderInBrowser: return () => OpenInBrowser(pane.Path);
            case QuickAct.New: return () => MakeDir(pane);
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
    private async void Eject(PaneView pane, string root)
    {
        foreach (var p in new[] { _l, _r }) if (DriveEject.On(root, p.Path)) p.Navigate("");
        if (DriveEject.On(root, Environment.CurrentDirectory)) Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await Task.Delay(300);      // (listings that were under way let go of their folder)
        Cursor = Cursors.AppStarting;
        try { pane.ShowMessage(DriveEject.Run(Handle, root) ? "Ejecting " + root.TrimEnd('\\') + "…" : root.TrimEnd('\\') + " cannot be ejected"); }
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
        var items = QuickMenu.Aim(cur, kind != ContextKind.Directory && pane.ContextOnItem, pane.Targets);
        var (paths, problem) = QuickMenu.Shell(pane.Path, items.Select(pane.PathOf).ToList());
        if (problem != null) pane.ShowMessage(problem);
        if (paths == null) return;
        Cursor = Cursors.AppStarting;
        try { var list = paths.ToList(); using var free = FolderWatch.LetGo(list); if (ShellMenu.Show(Handle, list, screen, (ModifierKeys & Keys.Shift) != 0)) RefreshBoth(); }
        finally { Cursor = Cursors.Default; }
    }
}
