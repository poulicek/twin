namespace Twin;

// What a quick-menu row does. MainForm.ShowQuick maps each one to its action; the model only decides which rows exist.
internal enum QuickAct
{
    Separator,
    // a drive: Search here (from a narrow address bar), Open, Open in File Explorer, Open in Terminal, Import and Eject (a removable one), Properties
    SearchHere, DriveOpen, DriveExplorer, DriveTerminal, DriveImport, DriveEject, DriveProperties,
    // items
    Open, Preview, OpenInBrowser, OpenWith, OpenInExplorer, OpenInTerminal, Reveal,
    Cut, Copy, Paste, CopyPath, Share, Compress, ExtractHere, ExtractToFolder, ExtractToOther, ExtractAll,
    KeepOnDevice, FreeUpSpace, Rename, Delete, MarkCopies, DeleteFromArchive, CopyToOther, MoveToOther, Properties,
    // the place itself
    OpenFolderInBrowser, New, Refresh, ExplorerHere, TerminalHere, PropertiesHere, SignOut,
    Git, MoreOptions,
}

// One row: Text is the label with its shortcut ("Cut\tCtrl+X"); Git carries the entry of a Git row.
internal sealed record QuickRow(QuickAct Act, string Text = "", bool Enabled = true, GitEntry? Git = null);

// Which menu a right click asks for.
internal enum MenuKind { None, Drive, Quick, Shell }

// What the quick menu is made from. At = the place, whether it shows search results, the items the menu is for (none = the folder) and the cursor, the other
// panel (null = one panel) and whether there is something to paste (as Commands.For asks). Drive = the menu is for a drive. InCloud = a synced
// OneDrive folder (pin / free up). SignOut = the name of the signed-in online account here, if any. Git = GitOffer's entries for this menu.
// Device = that drive is a camera or phone. CanEject = the drive can be ejected (a USB stick or disk). Search = the menu is that of a narrow address bar, the way to the search there. Up = it is for ".." of a folder on the disk: the items are then that folder itself (PaneLocation.Itself; none = a drive). Preview = what the row of the preview says (null = there is nothing to show).
internal sealed record QuickContext(Situation At, bool Drive, bool InCloud, string? SignOut, IReadOnlyList<GitEntry> Git, bool CanEject = false, bool Search = false, string? Preview = null, bool Device = false, bool Up = false);

// Which rows the quick menu (right click) has, in which order, with which labels, and whether they can be used. A command that never works in the place is
// left out, one that cannot run now is greyed (Commands.For). No window in here: MainForm draws the rows and runs them; every rule is a test
// (tests/QuickMenuTests.cs), so a new kind of place adds rows here instead of a branch in MainForm.
internal static class QuickMenu
{
    // The items a context menu is for: the marked ones when the cursor item is among them, else the cursor item alone; none when the click was not
    // on an item, or on ".." (the folder shown).
    public static List<Entry> Aim(Entry? cursor, bool onItem, Func<List<Entry>> marked)
    {
        if (!onItem || cursor is not { IsItem: true }) return new();
        var items = marked();
        return items.Contains(cursor) ? items : new() { cursor };
    }

    // The quick menu is instant, the full Explorer menu (every shell extension) is slow and knows no online drive. The icon in the address bar asks for the menu
    // of the drive the panel is on: none where the panel is not on one (online, an archive, search results, no root).
    public static MenuKind Which(ContextKind asked, bool online, bool zip, bool results, bool onDrive)
    {
        if (asked == ContextKind.Drive) return online || zip || results || !onDrive ? MenuKind.None : MenuKind.Drive;
        return asked == ContextKind.Quick || online ? MenuKind.Quick : MenuKind.Shell;
    }

    // Is there a row to sign out / are there Git rows to ask for? A drive has neither, and Git knows only the disk.
    public static bool AsksSignOut(bool drive, bool online) => !drive && online;
    public static bool AsksGit(bool drive, bool online, bool zip) => !drive && !online && !zip;

    // What the Explorer menu is for: the items, none = the folder that is shown. Null = no menu, with the reason when there is one to say.
    public static (IReadOnlyList<string>? Paths, string? Problem) Shell(string folder, IReadOnlyList<string> items)
    {
        if (items.Count == 0) return folder.Length == 0 ? (null, null) : ([folder], null);
        bool one = items.Select(p => Path.GetDirectoryName(p.TrimEnd('\\'))).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
        return one ? (items, null) : (null, "The Explorer menu works only for items of one folder");
    }

    public static List<QuickRow> For(QuickContext c)
    {
        var rows = new List<QuickRow>();
        var at = c.At; var targets = at.Items; bool single = targets.Count == 1;
        void Line() => rows.Add(new(QuickAct.Separator));
        void Row(QuickAct a, string text, bool enabled = true) => rows.Add(new(a, text, enabled));
        // an entry for a command: left out where the command never works, greyed when it cannot run now
        void Add(QuickAct a, string text, Cmd cmd, bool also = true) { if (Commands.For(cmd, at) is { Can: not Can.Never } r) Row(a, Commands.Menu(text, cmd), r.Ok && also); }

        void Preview() { if (single && c.Preview is { } says) Add(QuickAct.Preview, says, Cmd.View); }

        if (c.Drive)      // a drive is not a file: nothing here may delete, move or pack it
        {
            if (c.Search) { Row(QuickAct.SearchHere, Commands.Menu("Search here", Cmd.Search)); Line(); }
            Row(QuickAct.DriveOpen, "Open\tEnter");
            if (c.Device) { Row(QuickAct.DriveImport, "Import photos and videos…"); return rows; }      // (the shell knows it by another name)
            Row(QuickAct.DriveExplorer, Commands.Menu("Open in File Explorer", Cmd.OpenWith));
            Row(QuickAct.DriveTerminal, "Open in Terminal");
            Line();
            if (c.CanEject) { Row(QuickAct.DriveImport, "Import photos and videos…"); Row(QuickAct.DriveEject, "Eject"); }
            Row(QuickAct.DriveProperties, Commands.Menu("Properties", Cmd.Properties));
            Line();
            Row(QuickAct.MoreOptions, "Show more options\tShift+F10");
            return rows;
        }

        switch (at.At.Kind)
        {
            case LocationKind.Favorites:
                if (targets.Count > 0)
                {
                    Row(QuickAct.Open, "Open\tEnter", single);
                    Add(QuickAct.Rename, "Rename", Cmd.Rename, single);
                    Add(QuickAct.CopyPath, "Copy as path", Cmd.CopyPath);
                    Add(QuickAct.Delete, "Remove from favorites", Cmd.Delete);
                    Line();
                }
                Add(QuickAct.Paste, "Paste", Cmd.Paste);
                Add(QuickAct.Refresh, "Refresh", Cmd.Refresh);
                return rows;

            case LocationKind.Online:
                if (targets.Count > 0)
                {
                    Row(QuickAct.Open, "Open\tEnter", single);
                    Preview();
                    if (!at.At.IsDevice) Row(QuickAct.OpenInBrowser, "Open in browser", single);
                    Add(QuickAct.Cut, "Cut", Cmd.Cut);
                    Add(QuickAct.Copy, "Copy", Cmd.ClipCopy);
                    Add(QuickAct.Rename, "Rename", Cmd.Rename);
                    Add(QuickAct.Delete, "Delete", Cmd.Delete);
                    Line();
                    if (at.Other != null) Add(QuickAct.CopyToOther, "Copy to the other panel", Cmd.Copy);      // (with one panel there is no other)
                    Add(QuickAct.MoveToOther, "Move to the other panel", Cmd.Move);
                    Line();
                }
                Add(QuickAct.Paste, "Paste", Cmd.Paste);
                if (at.At.IsDevice) Row(QuickAct.DriveImport, "Import photos and videos…"); else Row(QuickAct.OpenFolderInBrowser, "Open this folder in browser");
                Add(QuickAct.New, "New", Cmd.New);
                Add(QuickAct.Refresh, "Refresh", Cmd.Refresh);
                if (c.SignOut != null) { Line(); Row(QuickAct.SignOut, $"Sign out of {c.SignOut}…"); }
                return rows;

            case LocationKind.Zip:
                if (targets.Count > 0)
                {
                    Row(QuickAct.Open, "Open\tEnter", single);
                    Preview();
                    Add(QuickAct.Copy, "Copy", Cmd.ClipCopy);
                    Add(QuickAct.ExtractToOther, "Extract to the other panel", Cmd.Copy);
                    Add(QuickAct.DeleteFromArchive, "Delete from archive", Cmd.Delete);
                    Line();
                }
                Add(QuickAct.Paste, "Paste", Cmd.Paste);
                Add(QuickAct.ExtractAll, "Extract all to a folder", Cmd.Extract);
                Add(QuickAct.Refresh, "Refresh", Cmd.Refresh);
                return rows;
        }

        void Git() { Line(); foreach (var g in c.Git) rows.Add(new(QuickAct.Git, g.Text, g.Enabled, g)); }
        void Cloud() { if (c.InCloud) { Line(); Row(QuickAct.KeepOnDevice, "Always keep on this device"); Row(QuickAct.FreeUpSpace, "Free up space"); } }
        if (c.Up)      // the folder that is shown, as a folder in a list; not cut, renamed or deleted from within, nor packed (the ZIP would be made out of sight, beside it). No keys on what they do only for an item
        {
            Add(QuickAct.ExplorerHere, "Open in File Explorer", Cmd.OpenInExplorer);
            Add(QuickAct.TerminalHere, "Open in Terminal", Cmd.Terminal);
            Line();
            if (single) Row(QuickAct.Copy, "Copy");
            Add(QuickAct.Paste, "Paste", Cmd.Paste);
            if (single)
            {
                Row(QuickAct.CopyPath, "Copy as path");
                Row(QuickAct.Share, "Share");
            }
            Git();
            if (single) Cloud();
            Line();
            Add(QuickAct.New, "New", Cmd.New);
            Add(QuickAct.Refresh, "Refresh", Cmd.Refresh);
            Line();
            Add(QuickAct.PropertiesHere, "Properties", Cmd.Properties);
        }
        else if (targets.Count > 0)
        {
            var first = targets[0];
            if (!single || !first.IsDir) Row(QuickAct.Open, "Open\tEnter", single || Opening.Several(at.Cursor, targets, at.At.Kind == LocationKind.Folder).Count > 0);
            Preview();
            if (single)
            {
                if (first.IsDir) Add(QuickAct.OpenInExplorer, "Open in File Explorer", Cmd.OpenWith); else Add(QuickAct.OpenWith, "Open with…", Cmd.OpenWith);
                if (first.IsDir) Row(QuickAct.OpenInTerminal, "Open in Terminal"); else Add(QuickAct.Reveal, "Show in File Explorer", Cmd.Reveal);
            }
            Line();
            Add(QuickAct.Cut, "Cut", Cmd.Cut);
            Add(QuickAct.Copy, "Copy", Cmd.ClipCopy);
            Add(QuickAct.Paste, "Paste", Cmd.Paste);
            Add(QuickAct.CopyPath, "Copy as path", Cmd.CopyPath);
            Add(QuickAct.Share, "Share", Cmd.Share);
            Line();
            if (!targets.All(Commands.IsArchive)) Add(QuickAct.Compress, "Compress to ZIP", Cmd.Compress);
            else
            {
                Row(QuickAct.ExtractHere, "Extract here");
                Add(QuickAct.ExtractToFolder, "Extract to folder", Cmd.Extract);
            }
            Git();
            Cloud();
            Line();
            Add(QuickAct.Rename, "Rename", Cmd.Rename);      // several marked items: one mask for all
            Add(QuickAct.Delete, "Delete", Cmd.Delete);
            Add(QuickAct.MarkCopies, "Mark extra copies", Cmd.MarkCopies);
            Line();
            Add(QuickAct.Properties, "Properties", Cmd.Properties);
        }
        else
        {
            Add(QuickAct.MarkCopies, "Mark extra copies", Cmd.MarkCopies);
            Line();
            Add(QuickAct.New, "New", Cmd.New);
            Add(QuickAct.Paste, "Paste", Cmd.Paste);
            Add(QuickAct.Refresh, "Refresh", Cmd.Refresh);
            Add(QuickAct.TerminalHere, "Open in Terminal", Cmd.Terminal);
            Git();
            Line();
            if (at.At.Path.Length > 0) Row(QuickAct.PropertiesHere, "Properties");
        }
        Line();
        Row(QuickAct.MoreOptions, "Show more options\tShift+F10");
        return rows;
    }
}
