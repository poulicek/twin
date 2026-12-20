using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Twin;

// What the file / navigation commands do (called by Do): explorer, edit, new, online accounts, dialogs.
internal sealed partial class MainForm
{
    // ---- file operations ----------------------------------------------------------------------------------------
    private void RefreshBoth(IReadOnlyCollection<string>? removed = null) { _l.Refresh2(removed); _r.Refresh2(removed); }

    // Ctrl+E: open File Explorer with the item under the cursor selected (search results too); on ".." the current folder itself.
    private void RevealInExplorer()
    {
        try
        {
            string? target = _active.Current is { IsUp: false, IsDrive: false } c ? _active.PathOf(c) : _active.Path;
            if (string.IsNullOrEmpty(target)) { Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true }); return; }
            if (_active.ZipInfo is { } zi) target = zi.Zip;      // inside an archive: select the archive itself
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { _active.ShowMessage(ex); }
    }

    private static void OpenInExplorer(string folder) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    // F3: the "Open with" dialog for the file under the cursor; a folder opens in File Explorer.
    private void OpenWithSelected()
    {
        if (_active.Current is { IsDir: false, IsUp: false } c) Native.OpenWith(Handle, _active.PathOf(c));
        else if (_active.Current is { IsDir: true, IsUp: false } d) OpenInExplorer(_active.PathOf(d));      // folders and drives
    }

    private void EditFile(string? path = null)
    {
        if (path == null) { if (_active.Current is not { IsDir: false } c) return; path = _active.PathOf(c); }
        // the program Windows has registered for editing this file type (Paint for pictures, Word for documents, Notepad for text, ...); no such program = the normal Open, for programs and scripts (that would run them) the choice of a program
        try { Process.Start(new ProcessStartInfo(path) { Verb = "edit", UseShellExecute = true, WorkingDirectory = _active.Path }); }
        catch { try { if (Native.Runs(path)) Native.OpenWith(Handle, path); else Native.Open(path, _active.Path); } catch (Exception ex) { _active.ShowMessage(ex); } }
    }

    private void NewFile()
    {
        var n = DarkDialog.Prompt(this, "New file", "File name ([D] date, [C] number, [F] folder):", "New file.txt", 8)?.Trim();
        if (string.IsNullOrEmpty(n)) return;
        if (NewName.Plain(n, "New file", _active.Path) is var name && name != n && NewName.Problem(n, name) is { } problem) { _active.ShowMessage(problem); return; }
        try
        {
            var full = Path.Combine(_active.Path, name);
            var place = new DiskPlace();      // (not online: Commands) an existing file is reused and opened, whatever else the name is
            if (!place.IsFile(_active.Path, name)) place.MakeFile(_active.Path, name, p => File.Create(p).Dispose(), false);
            _active.Arrived(full);
            EditFile(full);
        }
        catch (Exception ex) { _active.ShowMessage(ex); }
    }

    // ---- OneDrive (onedrive:\) ------------------------------------------------------------------------------------
    // Typed sharing link: the folder opens at once, named by OneDrive (a second link to the same folder reuses it); it is remembered in the settings.
    private async void OpenOnlineLink(PaneView pane, string link)
    {
        using var busy = pane.Busy("Opening the link…");
        try
        {
            var service = OnlineServices.ForLink(link) ?? throw new OnlineException("That is not a link Twin can open");
            var from = pane.Path;
            pane.Navigate(await Task.Run(() => service.OpenLink(link, from)));
        }
        catch (Exception ex) { pane.ShowMessage(ex); }
    }

    // The item's page on the website of OneDrive / Google Drive, in the default browser.
    private async void OpenInBrowser(string path)
    {
        using var busy = _active.Busy("Opening in the browser…");
        try { var url = await Task.Run(() => OnlineServices.Of(path).WebUrl(path)); OnlineAuth.OpenBrowser(url); }
        catch (Exception ex) { _active.ShowMessage(ex); }
    }

    // The online part of the places menu: a row for every account (a service without one: the row signs in), then what can be done with the accounts.
    private void AddOnline(NativeMenu m, PaneView pane)
    {
        var all = OnlineServices.All.Select(s => (Service: s, Accounts: s.Accounts())).ToList();
        bool At(string root) => OnlinePath.Is(pane.Path) && PaneLocation.Same(pane.Where.Root!, root);      // not for a folder from a sharing link: that is a place of its own
        foreach (var (service, accounts) in all)
        {
            if (accounts.Count == 0) m.Add(service.Name, () => pane.Navigate(service.Root), isChecked: At(service.Root), icon: MenuGlyph("\uE753"));
            foreach (var a in accounts) m.Add(a.Label, () => pane.Navigate(a.Root), isChecked: At(a.Root), icon: MenuGlyph("\uE753"));
        }
        if (all.All(x => x.Accounts.Count == 0)) return;
        var sub = m.AddSubmenu("Online accounts");
        foreach (var (service, accounts) in all) sub.Add($"Add {service.Name} account…", () => AddAccount(pane, service), !OnlineServices.All.Any(s => s.Waiting));
        sub.AddSeparator();
        foreach (var a in all.SelectMany(x => x.Accounts)) sub.Add($"Sign out of {a.Label}…", () => SignOut(a));
    }

    private async void AddAccount(PaneView pane, IOnlineService service)
    {
        using var busy = pane.Busy("Waiting for the sign-in…");
        try
        {
            var (root, added) = await Task.Run(service.Add);
            var label = OnlineServices.SignedAccount(root)?.Label ?? service.Name;
            pane.Navigate(root);
            pane.ShowMessage(added ? $"Added {label}" : $"Twin is already signed in to {label}");
        }
        catch (Exception ex) { pane.ShowMessage(ex); }
    }

    private void SignOut(OnlineAccount a)
    {
        if (!DarkDialog.Confirm(this, "Sign out", $"Sign out of this account?\n\n   {a.Label}\n\nPanels showing it go back to a local folder. Your files are not touched; you can sign in again later.", "Sign out", false)) return;
        var shown = new[] { _l, _r }.Where(p => OnlineServices.SignedAccount(p.Path)?.Root == a.Root).ToList();
        a.SignOut();
        foreach (var p in shown) p.Navigate(Places.Home);
        _active.ShowMessage($"Signed out of {a.Label}");
    }

    // F7: a name row opens at once (folder by default); Up / Down pick the type from the suggestions (ZIP from the marked items,
    // folder, the file types Explorer offers), typing an extension narrows them
    private void MakeDir()
    {
        var pane = _active;
        var marked = pane.InOnline ? new List<Entry>() : pane.Marked();      // (no ZIP of the marked items on OneDrive)
        var list = new List<NewChoice>();
        if (marked.Count > 0)
        {
            // marked items: the default is a ZIP of them (named after the item / the folder), the empty-ZIP file type is left out
            var paths = marked.Select(pane.PathOf).ToList();
            string stem = marked.Count == 1 ? marked[0].Stem : Path.GetFileName(pane.Path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(stem)) stem = "Archive";
            list.Add(new NewChoice
            {
                Label = marked.Count == 1 ? "ZIP archive from the selected item" : $"ZIP archive from {marked.Count} items", Ext = "zip", Icon = ShellIcons.ForExt("zip").Icon,
                IsDefault = true, DefaultStem = stem, Pack = p => _files.PackAs(pane, p, paths),
            });
        }
        list.Add(new NewChoice { Label = "Folder", Icon = ShellIcons.FolderIcon(), IsFolder = true });
        foreach (var t in ShellNew.Items())
            if (!(marked.Count > 0 && t.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase)))
                list.Add(new NewChoice { Label = string.Concat(t.Desc.Split(Path.GetInvalidFileNameChars())), Ext = t.Ext, Icon = t.Icon, Make = t.Create });
        pane.BeginNewItem(list, NamePatterns.Top(_s.FolderPatterns), NamePatterns.Top(_s.FilePatterns));
    }

    // Right-click on a column header: choose which columns are shown (applies to both panels).
    private void ShowColumns(PaneView pane, Point screen)
    {
        using var m = new NativeMenu();
        void Item(string text, Func<bool> get, Action<bool> set) => m.Add(text, () =>
        {
            set(!get());
            var cols = string.Join(",", new[] { _l.ColExt ? "ext" : "", _l.ColSize ? "size" : "", _l.ColBytes ? "bytes" : "", _l.ColDate ? "date" : "", _l.ColTime ? "time" : "", _l.ColAttr ? "attr" : "", _l.ColStatus ? "" : "nostatus", _l.ColGit ? "" : "nogit" }.Where(x => x.Length > 0));
            _s.Change(s => s.Columns = cols);
            _r.ColExt = _l.ColExt; _r.ColSize = _l.ColSize; _r.ColBytes = _l.ColBytes; _r.ColDate = _l.ColDate; _r.ColTime = _l.ColTime; _r.ColAttr = _l.ColAttr; _r.ColStatus = _l.ColStatus; _r.ColGit = _l.ColGit;
            _l.ApplyColumns(); _r.ApplyColumns();
        }, true, get());
        m.Add("Name", () => { }, false, true);
        Item("Extension", () => _l.ColExt, v => _l.ColExt = v);
        Item("Size", () => _l.ColSize, v => _l.ColSize = v);
        Item("Size in bytes", () => _l.ColBytes, v => _l.ColBytes = v);
        Item("Date", () => _l.ColDate, v => _l.ColDate = v);
        Item("Time", () => _l.ColTime, v => _l.ColTime = v);
        Item("Attributes", () => _l.ColAttr, v => _l.ColAttr = v);
        Item("OneDrive status", () => _l.ColStatus, v => _l.ColStatus = v);
        if (Git.Available) Item("Git status", () => _l.ColGit, v => _l.ColGit = v);
        m.Show(Handle, screen);
    }

    private void ChangeDir()
    {
        _active.Focus();
        _active.BeginPathEdit();        // edit the address bar in place (accepts ~, shell:downloads, %ENV%, relative paths)
    }

    private void Filter()
    {
        var t = DarkDialog.Prompt(this, "Filter", "Show only files matching (empty = all, e.g. *.cs;*.md):", _active.FilterText);
        if (t != null) _active.SetFilter(t);
    }

    private void CompareDirs()
    {
        var (l, r) = (PaneList.DiffersFrom(_r.Items), PaneList.DiffersFrom(_l.Items));
        _l.MarkFiles(l); _r.MarkFiles(r);
        _active.ShowMessage("Marked files that are missing, newer or different in the other panel");
    }

    private void LocateInOther(bool towardRight)
    {
        var o = _active == _l ? _r : _l;
        if (_active.Current is not { IsUp: false } c) return;
        var full = _active.PathOf(c);
        if (c.IsDir) o.Navigate(full); else o.Locate(full);
        // the arrow toward the other panel also activates it
        if (towardRight == (_active == _l)) o.Focus();
    }

    private void DriveInfoDialog()
    {
        var root = Path.GetPathRoot(_active.Path);
        if (string.IsNullOrEmpty(root)) return;
        try
        {
            var d = new DriveInfo(root);
            DarkDialog.Info(this, "Drive information", $"{d.Name}  {d.VolumeLabel}\n\nFile system:  {d.DriveFormat}\nType:  {d.DriveType}\nTotal:  {Native.FormatSize(d.TotalSize)}\nFree:  {Native.FormatSize(d.AvailableFreeSpace)}");
        }
        catch (Exception ex) { _active.ShowMessage(ex); }
    }

    private void ShowHelp() { using var d = new HelpDialog(); d.ShowDialog(this); }
}
