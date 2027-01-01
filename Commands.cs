namespace Twin;

internal enum Cmd
{
    Help, Rename, View, OpenWith, Share, Copy, Move, New, NewFile, Delete, DeleteForever, Edit, Reveal,
    Cut, ClipCopy, Paste, Compress, Extract,
    SwitchPanel, PlacesLeft, PlacesRight, Places, ChangeDir, Search, History, OpenInExplorer, Refresh,
    OpenInOther, LocateRight, LocateLeft, SwapPanels, Compare,
    DirSizes, DirSizesAll, Filter, DriveInfo, Hidden,
    TogglePanels, Maximize, Minimize, KeyBar, Previews, Theme, Update,
    Properties, CopyPath, CopyName, Terminal, Favorites, ToggleFavorite, NewPad, PopOut, MarkCopies, Import,
}

// The keys that go to a folder by a digit or by the character a key types on the current layout (Czech: ; is not Oem1); not in the table above.
internal enum Jump { None, HotGo, HotOther, HotSet, Favorite, OtherFolder, Home, Terminal }

// Where a command cannot run. Drives = the list of drives is shown; NoFolder = This PC also while it shows results (there is no folder to work in).
[Flags] internal enum Not { None = 0, Zip = 1, Online = 2, Results = 4, Drives = 8, NoFolder = 16 | Drives, Favorites = 32 }

// What a command works on: nothing but the place, the marked items (else the one under the cursor), or only the one under the cursor.
internal enum On { Place, Items, Cursor }

// Up = the cursor is on ".." and nothing is marked: F5 / F6 then ask which files of the folder are meant.
// Where a command would run: the place a panel shows, what it would work on (".." is no item), and the other panel (null = one panel is shown).
internal sealed record Situation(PaneLocation At, bool Results, IReadOnlyList<Entry> Items, Entry? Cursor, Situation? Other = null, bool Clipboard = true, bool TextShown = false, bool PathCopied = false, bool Duplicates = false, bool Up = false);

// Yes; not now (the menu shows it greyed); never in this place (the menu leaves it out, the key bar dims it). Why is said when a key is pressed anyway.
internal enum Can { Yes, NotNow, Never }
internal readonly record struct Answer(Can Can, string Why = "") { public bool Ok => Can == Can.Yes; }

// The window's keyboard commands: which keys run them and where they are available (`For`). The key handler, the key bar, the F1 list, the Ctrl card
// and the menus all take both from here, so a key or a rule is changed in one line (every rule is tested in tests/CommandsTests.cs). What a command does is in MainForm.Do; moving, marking and
// sorting inside a list are the panel's own keys (PaneView.HandleKey).
internal static class Commands
{
    private const Keys C = Keys.Control, S = Keys.Shift, A = Keys.Alt;

    private sealed record Def(Cmd Cmd, Keys[] Keys, On On = On.Place, Not Not = Not.None, bool TwoPanels = false);

    // the first key is the one shown in menus
    private static readonly Def[] All =
    {
        new(Cmd.Help, new[] { Keys.F1 }),
        new(Cmd.Rename, new[] { Keys.F2, S | Keys.F6 }, On.Cursor, Not.Zip | Not.Drives),
        new(Cmd.View, new[] { Keys.F3 }),
        new(Cmd.NewPad, new[] { C | Keys.N }),
        new(Cmd.PopOut, new[] { TextEditor.PopKey }, On.Cursor, Not.Zip | Not.Drives),
        new(Cmd.OpenWith, Array.Empty<Keys>(), On.Cursor, Not.Zip | Not.Online | Not.Favorites),      // (menus only)
        new(Cmd.Share, new[] { Keys.F4 }, On.Items, Not.Zip | Not.Online | Not.Drives | Not.Favorites),
        new(Cmd.Copy, new[] { Keys.F5 }, On.Items, Not.Drives | Not.Favorites),
        new(Cmd.Move, new[] { Keys.F6 }, On.Items, Not.Drives | Not.Favorites, TwoPanels: true),
        new(Cmd.New, new[] { Keys.F7 }, Not: Not.Zip | Not.Results | Not.NoFolder | Not.Favorites),
        new(Cmd.NewFile, new[] { S | Keys.F4 }, Not: Not.Zip | Not.Online | Not.Results | Not.NoFolder | Not.Favorites),
        new(Cmd.Delete, new[] { Keys.Delete, Keys.F8 }, On.Items, Not.Drives),
        new(Cmd.DeleteForever, new[] { S | Keys.Delete, S | Keys.F8 }, On.Items, Not.Drives),
        new(Cmd.Edit, new[] { C | S | Keys.E }, On.Cursor, Not.Zip | Not.Online | Not.Drives | Not.Favorites),
        new(Cmd.Reveal, new[] { C | Keys.E }, Not: Not.Online | Not.Favorites),

        new(Cmd.Cut, new[] { C | Keys.X }, On.Items, Not.Zip | Not.Drives | Not.Favorites),
        new(Cmd.ClipCopy, new[] { C | Keys.C, C | Keys.Insert }, On.Items, Not.Drives | Not.Favorites),
        new(Cmd.Paste, new[] { C | Keys.V, S | Keys.Insert }, Not: Not.Results | Not.NoFolder),
        new(Cmd.Compress, new[] { A | Keys.F5 }, On.Items, Not.Zip | Not.Online | Not.Results | Not.Drives | Not.Favorites),
        new(Cmd.Extract, new[] { A | Keys.F9 }, Not: Not.Online | Not.Drives | Not.Favorites),

        new(Cmd.SwitchPanel, new[] { Keys.Tab, S | Keys.Tab }),
        new(Cmd.PlacesLeft, new[] { A | Keys.F1 }),
        new(Cmd.PlacesRight, new[] { A | Keys.F2 }),
        new(Cmd.Places, new[] { S | Keys.F9 }),
        new(Cmd.ChangeDir, new[] { C | Keys.G, S | Keys.F7 }),
        new(Cmd.Search, new[] { C | Keys.F }, Not: Not.Favorites),
        new(Cmd.Favorites, new[] { C | S | Keys.O }),
        new(Cmd.ToggleFavorite, new[] { C | Keys.D }, Not: Not.Favorites),      // (Salamander's deselect moved to Ctrl+Shift+A)
        new(Cmd.MarkCopies, new[] { C | S | Keys.D }),      // (among the results of Duplicate files)
        new(Cmd.Import, new[] { C | S | Keys.I }),      // (from a card, wherever the panels are)
        new(Cmd.History, new[] { A | Keys.F12 }),
        new(Cmd.OpenInExplorer, new[] { S | Keys.F3 }, Not: Not.Online | Not.NoFolder | Not.Favorites),
        new(Cmd.Refresh, new[] { C | Keys.R, C | Keys.F9 }),

        new(Cmd.OpenInOther, new[] { A | Keys.O }, TwoPanels: true),
        new(Cmd.LocateRight, new[] { C | S | Keys.Right }, On.Cursor, Not.Online, TwoPanels: true),
        new(Cmd.LocateLeft, new[] { C | S | Keys.Left }, On.Cursor, Not.Online, TwoPanels: true),
        new(Cmd.SwapPanels, new[] { C | Keys.U }, TwoPanels: true),
        new(Cmd.Compare, new[] { C | Keys.F10 }, Not: Not.Online | Not.NoFolder | Not.Favorites, TwoPanels: true),

        new(Cmd.DirSizes, new[] { A | Keys.F10 }, Not: Not.Zip | Not.Online | Not.Drives | Not.Favorites),
        new(Cmd.DirSizesAll, new[] { C | S | Keys.F10 }, Not: Not.Zip | Not.Online | Not.Drives | Not.Favorites),
        new(Cmd.Filter, new[] { C | Keys.F12 }),
        new(Cmd.DriveInfo, new[] { C | Keys.L }, Not: Not.Online | Not.NoFolder | Not.Favorites),
        new(Cmd.Hidden, new[] { C | Keys.H }),

        new(Cmd.TogglePanels, new[] { C | Keys.P, C | S | Keys.P }),
        new(Cmd.Maximize, new[] { C | S | Keys.F11 }),
        new(Cmd.Minimize, new[] { S | Keys.Escape }),
        new(Cmd.KeyBar, new[] { C | Keys.B }),
        new(Cmd.Previews, new[] { C | Keys.Q }),
        new(Cmd.Theme, new[] { C | S | Keys.T }),
        new(Cmd.Update, new[] { C | S | Keys.U }),

        new(Cmd.Properties, new[] { A | Keys.Enter }, Not: Not.Zip | Not.Online | Not.Favorites),
        new(Cmd.CopyPath, new[] { A | Keys.Insert, C | S | Keys.C }, On.Items, Not.Drives),
        new(Cmd.CopyName, new[] { A | S | Keys.Insert }, On.Items, Not.Drives),
        new(Cmd.Terminal, new[] { C | Keys.Divide }, Not: Not.Zip | Not.Online | Not.NoFolder | Not.Favorites),      // (also Ctrl+/ and Num /, by the character: MainForm.Run)
    };

    private static readonly Dictionary<Keys, Cmd> ByKey = All.SelectMany(d => d.Keys.Select(k => (k, d.Cmd))).ToDictionary(x => x.k, x => x.Cmd);
    private static readonly Dictionary<Cmd, Def> ByCmd = All.ToDictionary(d => d.Cmd);

    public static Cmd? Find(Keys keyData) => ByKey.TryGetValue(keyData, out var c) ? c : null;

    // Digits and punctuation: Ctrl+n / Shift+n hot path n, Ctrl+Alt+n hot path n in the other panel, Ctrl+Alt+Shift+n sets it, Ctrl+Shift+n favourite n;
    // Ctrl+. the other panel's folder, Ctrl+; home, Ctrl+/ and Num / terminal. types(c): the key types c on this layout. quick: a quick search is being typed
    // (Shift+n and Num / are then text). Digits typed as text (Shift / AltGr) are sorted out before (MainForm.Types).
    public static (Jump What, int N) JumpOf(Keys keyData, Func<char, bool> types, bool quick)
    {
        var k = keyData & Keys.KeyCode;
        bool ctrl = (keyData & C) != 0, shift = (keyData & S) != 0, alt = (keyData & A) != 0;
        if (k >= Keys.D0 && k <= Keys.D9 && (ctrl || shift))
        {
            int n = k - Keys.D0;
            if (ctrl && shift && alt) return (Jump.HotSet, n);
            if (ctrl && shift) return (Jump.Favorite, n);
            if (shift && (alt || quick)) return (Jump.None, n);
            return (ctrl && alt ? Jump.HotOther : Jump.HotGo, n);
        }
        if (ctrl && !shift && !alt)
        {
            if (types('.')) return (Jump.OtherFolder, 0);
            if (types(';')) return (Jump.Home, 0);
            if (types('/')) return (Jump.Terminal, 0);
        }
        if (k == Keys.Divide && !shift && !alt && (ctrl || !quick)) return (Jump.Terminal, 0);
        return (Jump.None, 0);
    }

    // With one panel these do nothing (setting a hot path needs no other panel).
    public static bool NeedsOther(Jump j) => j is Jump.HotOther or Jump.OtherFolder;

    // The keys of a jump as Help and the Ctrl card show them.
    public static string JumpKey(Jump j) => j switch
    {
        Jump.HotGo => "Ctrl+1 … 9", Jump.HotOther => "Ctrl+Alt+1 … 9", Jump.HotSet => "Ctrl+Alt+Shift+1 … 9", Jump.Favorite => "Ctrl+Shift+1 … 9",
        Jump.OtherFolder => "Ctrl+.", Jump.Home => "Ctrl+;", Jump.Terminal => "Ctrl+/ · Num /", _ => "",
    };

    // The key of one number's jump.
    public static string JumpKey(Jump j, int n) => JumpKey(j).Replace("1 … 9", n.ToString());

    // Can this command run here, and why not? Asked by every way to start one. The place comes first: what never works there is never only greyed.
    public static Answer For(Cmd c, Situation s)
    {
        var d = ByCmd[c];
        // what works although the place refuses the command otherwise: a text that is shown is edited there (a new one, which has no file yet, also popped out), a path on the clipboard is gone to
        if (c is Cmd.Edit or Cmd.PopOut && s.TextShown || c == Cmd.Paste && s.PathCopied) return new(Can.Yes);
        if (c == Cmd.MarkCopies && !s.Duplicates) return new(Can.Never, Duplicates.OnlyThere);
        if (Place(d.Not, s) is { } never) return new(Can.Never, d.Not.HasFlag(Not.Drives) && d.On != On.Place && s is { Results: false, At.Kind: LocationKind.ThisPc } ? "Not available for a drive" : never);
        if (c == Cmd.Compare && s.Other is { } o && Place(d.Not, o) is { } there) return new(Can.Never, there + " (the other panel)");
        if (c == Cmd.Copy && s.Other == null && s.At.Kind == LocationKind.Zip) return new(Can.Never, "Not available inside an archive with one panel");      // (there it makes a copy next to the original)
        if (d.TwoPanels && s.Other == null) return new(Can.Never, "Only with two panels");
        // nothing of a 7z or RAR archive is changed: not by deleting, pasting or moving out, and nothing goes into one
        if (c is Cmd.Delete or Cmd.Paste or Cmd.Move && s.At.ReadOnly) return new(Can.Never, s.At.ReadOnlyWhy);
        // nor of a device, where more could be done if it were a drive; its row on This PC is nothing the shell knows by that name
        if (s.At.IsDevice && (c is Cmd.New or Cmd.Rename or Cmd.Cut or Cmd.DeleteForever || c == Cmd.Copy && s.Other == null)) return new(Can.Never, s.At.ReadOnlyWhy);
        if (c is Cmd.Properties or Cmd.OpenWith or Cmd.Reveal && s.At.Kind == LocationKind.ThisPc && s.Cursor is { } row && IsDevice(row)) return new(Can.Never, "Not available for a device");
        if (c is Cmd.Copy or Cmd.Move && s.Other is { At.ReadOnly: true } into) return new(Can.NotNow, into.At.ReadOnlyWhy);

        // into the favorites only a pointer goes
        if (c == Cmd.Move && s.Other is { At.Kind: LocationKind.Favorites }) return new(Can.Never, "Copy (F5) adds a favorite; nothing is moved there");

        bool filter = c is Cmd.Copy or Cmd.Move && s is { Up: true, Results: false, Items.Count: 0, Other.At.Kind: not LocationKind.Favorites };
        if (d.On == On.Items && s.Items.Count == 0 && !filter || d.On == On.Cursor && s.Cursor == null) return new(Can.NotNow, "Select an item first");
        if (c is Cmd.Copy or Cmd.Move && s.Other is { } to)
        {
            if (to.Results) return new(Can.NotNow, "The other panel shows search results");
            if (to.At.Kind == LocationKind.ThisPc) return new(Can.NotNow, "Open a folder in the other panel first");
        }
        if (c == Cmd.Edit && s.Cursor!.IsDir) return new(Can.NotNow, "Select a file first");
        if (c == Cmd.PopOut && !IsText(s.Cursor!)) return new(Can.NotNow, "Select a text file first");
        if (c == Cmd.Extract && s.At.Kind != LocationKind.Zip && !s.Items.Any(IsArchive)) return new(Can.NotNow, "Select an archive first");
        if (c == Cmd.Paste && !s.Clipboard) return new(Can.NotNow, "Nothing to paste");
        return new(Can.Yes);
    }

    public static bool IsText(Entry e) => e is { IsDir: false, IsUp: false, IsDrive: false } && TextFile.IsMarkdown(e.Name);      // opens in Twinpad
    public static bool IsDevice(Entry e) => e.IsDrive && OnlinePath.IsDevice(e.Name);      // the row of a camera or phone on This PC
    public static bool IsZip(Entry e) => !e.IsDir && !e.IsUp && !e.IsDrive && e.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase);      // files can be added to it
    public static bool IsArchive(Entry e) => !e.IsDir && !e.IsUp && !e.IsDrive && ArchiveFormats.Named(e.Name);      // opens as a folder

    private static string? Place(Not not, Situation s)
    {
        if (s.At.Kind == LocationKind.Zip && not.HasFlag(Not.Zip) || s.At.Kind == LocationKind.Online && not.HasFlag(Not.Online) || s.At.Kind == LocationKind.Favorites && not.HasFlag(Not.Favorites)) return s.At.Refusal;
        if (s.Results && not.HasFlag(Not.Results)) return "Not available in search results";
        return s.At.Kind == LocationKind.ThisPc && not.HasFlag(s.Results ? Not.NoFolder : Not.Drives) ? "Not available on This PC" : null;
    }

    // "Ctrl+Shift+E" (the main key), and all keys of a command: "Del · F8"
    public static string Key(Cmd c) => ByCmd[c].Keys is [var first, ..] ? Text(first) : "";
    public static string AllKeys(Cmd c) => string.Join(" · ", ByCmd[c].Keys.Select(Text));

    // the letter of a Ctrl+letter command (the Ctrl card shows just that)
    public static string Letter(Cmd c) => (ByCmd[c].Keys[0] & Keys.KeyCode).ToString();

    // "Delete\tDel": a menu item's text with its key
    public static string Menu(string text, Cmd c) => Key(c) is { Length: > 0 } key ? text + "\t" + key : text;

    private static string Text(Keys k)
    {
        var code = k & Keys.KeyCode;
        var name = code switch { Keys.Delete => "Del", Keys.Insert => "Ins", Keys.Escape => "Esc", Keys.Left => "←", Keys.Right => "→", Keys.Divide => "/", _ => code.ToString() };
        return ((k & C) != 0 ? "Ctrl+" : "") + ((k & A) != 0 ? "Alt+" : "") + ((k & S) != 0 ? "Shift+" : "") + name;
    }
}
