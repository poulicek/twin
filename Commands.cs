namespace Twin;

internal enum Cmd
{
    Help, Rename, OpenWith, Share, Copy, Move, New, NewFile, Delete, DeleteForever, Edit, Reveal,
    Cut, ClipCopy, Paste, Compress, Extract,
    SwitchPanel, PlacesLeft, PlacesRight, Places, ChangeDir, Search, Find, History, OpenInExplorer, Refresh,
    OpenInOther, LocateRight, LocateLeft, SwapPanels, Compare,
    DirSizes, DirSizesMarked, Filter, DriveInfo, Hidden,
    TogglePanels, Maximize, Minimize, KeyBar, Theme, Update,
}

// Where a command can run: everywhere, not in OneDrive Online, or only where there are real files (not inside an archive either).
internal enum Needs { Nothing, NotOnline, RealFiles }

// The window's keyboard commands: which keys run them and where they are available. The key handler, the key bar, the F1 list, the Ctrl card
// and the menus all take the keys from here, so a key is changed in one line. What a command does is in MainForm.Do; moving, marking and
// sorting inside a list are the panel's own keys (PaneView.HandleKey).
internal static class Commands
{
    private const Keys C = Keys.Control, S = Keys.Shift, A = Keys.Alt;

    private sealed record Def(Cmd Cmd, Keys[] Keys, Needs Needs = Needs.Nothing, bool TwoPanels = false);

    // the first key is the one shown in menus
    private static readonly Def[] All =
    {
        new(Cmd.Help, new[] { Keys.F1 }),
        new(Cmd.Rename, new[] { Keys.F2, S | Keys.F6 }),
        new(Cmd.OpenWith, new[] { Keys.F3 }, Needs.RealFiles),
        new(Cmd.Share, new[] { Keys.F4 }, Needs.RealFiles),
        new(Cmd.Copy, new[] { Keys.F5 }),
        new(Cmd.Move, new[] { Keys.F6 }),
        new(Cmd.New, new[] { Keys.F7 }),
        new(Cmd.NewFile, new[] { S | Keys.F4 }, Needs.NotOnline),
        new(Cmd.Delete, new[] { Keys.Delete, Keys.F8 }),
        new(Cmd.DeleteForever, new[] { S | Keys.Delete, S | Keys.F8 }),
        new(Cmd.Edit, new[] { C | S | Keys.E }, Needs.RealFiles),
        new(Cmd.Reveal, new[] { C | Keys.E }, Needs.NotOnline),

        new(Cmd.Cut, new[] { C | Keys.X }),
        new(Cmd.ClipCopy, new[] { C | Keys.C, C | Keys.Insert }),
        new(Cmd.Paste, new[] { C | Keys.V, S | Keys.Insert }),
        new(Cmd.Compress, new[] { A | Keys.F5 }, Needs.NotOnline),
        new(Cmd.Extract, new[] { A | Keys.F9 }, Needs.NotOnline),

        new(Cmd.SwitchPanel, new[] { Keys.Tab, S | Keys.Tab }),
        new(Cmd.PlacesLeft, new[] { A | Keys.F1 }),
        new(Cmd.PlacesRight, new[] { A | Keys.F2 }),
        new(Cmd.Places, new[] { S | Keys.F9 }),
        new(Cmd.ChangeDir, new[] { C | Keys.G, S | Keys.F7 }),
        new(Cmd.Search, new[] { C | Keys.F }),
        new(Cmd.Find, new[] { A | Keys.F7 }, Needs.NotOnline),
        new(Cmd.History, new[] { A | Keys.F12 }),
        new(Cmd.OpenInExplorer, new[] { S | Keys.F3 }, Needs.NotOnline),
        new(Cmd.Refresh, new[] { C | Keys.R, C | Keys.F9 }),

        new(Cmd.OpenInOther, new[] { A | Keys.O }, TwoPanels: true),
        new(Cmd.LocateRight, new[] { C | S | Keys.Right }, Needs.NotOnline, TwoPanels: true),
        new(Cmd.LocateLeft, new[] { C | S | Keys.Left }, Needs.NotOnline, TwoPanels: true),
        new(Cmd.SwapPanels, new[] { C | Keys.U }, TwoPanels: true),
        new(Cmd.Compare, new[] { C | Keys.F10 }, Needs.NotOnline, TwoPanels: true),

        new(Cmd.DirSizes, new[] { A | Keys.F10 }),
        new(Cmd.DirSizesMarked, new[] { C | S | Keys.F10 }),
        new(Cmd.Filter, new[] { C | Keys.F12 }),
        new(Cmd.DriveInfo, new[] { C | Keys.L }, Needs.NotOnline),
        new(Cmd.Hidden, new[] { C | Keys.H }),

        new(Cmd.TogglePanels, new[] { C | Keys.P, C | S | Keys.P }),
        new(Cmd.Maximize, new[] { C | S | Keys.F11 }),
        new(Cmd.Minimize, new[] { S | Keys.Escape }),
        new(Cmd.KeyBar, new[] { C | Keys.B }),
        new(Cmd.Theme, new[] { C | S | Keys.T }),
        new(Cmd.Update, new[] { C | S | Keys.U }),
    };

    private static readonly Dictionary<Keys, Cmd> ByKey = All.SelectMany(d => d.Keys.Select(k => (k, d.Cmd))).ToDictionary(x => x.k, x => x.Cmd);
    private static readonly Dictionary<Cmd, Def> ByCmd = All.ToDictionary(d => d.Cmd);

    public static Cmd? Find(Keys keyData) => ByKey.TryGetValue(keyData, out var c) ? c : null;

    public static bool NeedsTwoPanels(Cmd c) => ByCmd[c].TwoPanels;

    // Why the command cannot run in that place (null = it can).
    public static string? Refusal(Cmd c, PaneLocation at) => ByCmd[c].Needs switch
    {
        Needs.RealFiles => at.Refusal,
        Needs.NotOnline when at.Kind == LocationKind.Online => at.Refusal,
        _ => null,
    };

    // "Ctrl+Shift+E" (the main key), and all keys of a command: "Del · F8"
    public static string Key(Cmd c) => Text(ByCmd[c].Keys[0]);
    public static string AllKeys(Cmd c) => string.Join(" · ", ByCmd[c].Keys.Select(Text));

    // the letter of a Ctrl+letter command (the Ctrl card shows just that)
    public static string Letter(Cmd c) => (ByCmd[c].Keys[0] & Keys.KeyCode).ToString();

    // "Delete\tDel": a menu item's text with its key
    public static string Menu(string text, Cmd c) => text + "\t" + Key(c);

    private static string Text(Keys k)
    {
        var code = k & Keys.KeyCode;
        var name = code switch { Keys.Delete => "Del", Keys.Insert => "Ins", Keys.Escape => "Esc", Keys.Left => "←", Keys.Right => "→", _ => code.ToString() };
        return ((k & C) != 0 ? "Ctrl+" : "") + ((k & A) != 0 ? "Alt+" : "") + ((k & S) != 0 ? "Shift+" : "") + name;
    }
}
