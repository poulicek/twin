namespace Twin;

// What a key does in the F3 text while it is only read. Host = the key is the list's or the window's (the next file, F5, Tab…), Box = the rich edit box's own (selecting).
internal enum ReadKey { Host, Box, Nothing, LineUp, LineDown, PageUp, PageDown, Top, End, Edit, Find, CloseFind, Next, Previous, Replace, Copy, CopySource, SelectAll, Discard }

// The keys of the text view before it is edited. A key that would change a text while editing does nothing here: it must not reach the files of the list instead
// (Delete, Ctrl+X, Ctrl+V). Pure. Tests: tests/ReadKeysTests.cs.
internal static class ReadKeys
{
    // finding: the find bar is open
    public static ReadKey Of(Keys key, bool finding)
    {
        var k = key & Keys.KeyCode;
        if (k is Keys.ShiftKey or Keys.ControlKey or Keys.Menu) return ReadKey.Box;
        return (key & Keys.Modifiers) switch
        {
            Keys.None => k switch
            {
                Keys.Up => ReadKey.LineUp, Keys.Down => ReadKey.LineDown, Keys.PageUp => ReadKey.PageUp, Keys.PageDown or Keys.Space => ReadKey.PageDown,
                Keys.Home => ReadKey.Top, Keys.End => ReadKey.End, Keys.F2 => ReadKey.Edit,
                Keys.F3 when finding => ReadKey.Next, Keys.Escape when finding => ReadKey.CloseFind,
                Keys.Left or Keys.Right or Keys.Insert or Keys.Tab or Keys.Escape => ReadKey.Host,
                Keys.Apps => ReadKey.Box,
                _ => Function(k),
            },
            Keys.Shift => k switch
            {
                Keys.Space => ReadKey.PageUp,
                Keys.F3 when finding => ReadKey.Previous,
                Keys.F10 => ReadKey.Box,      // (the menu)
                Keys.Tab or Keys.Escape => ReadKey.Host,
                _ => Moves(k) ? ReadKey.Box : Function(k),
            },
            Keys.Control => k switch
            {
                Keys.C or Keys.Insert => ReadKey.Copy, Keys.A => ReadKey.SelectAll, Keys.F => ReadKey.Find, Keys.H => ReadKey.Replace,
                Keys.Home => ReadKey.Top, Keys.End => ReadKey.End,
                Keys.X or Keys.V or Keys.Z or Keys.Y or Keys.S or Keys.Back or Keys.Delete or Keys.Enter => ReadKey.Nothing,
                Keys.Up or Keys.Down or Keys.Left or Keys.Right => ReadKey.Box,
                _ => ReadKey.Host,
            },
            Keys.Control | Keys.Shift => k switch
            {
                Keys.C => ReadKey.CopySource, Keys.Z => ReadKey.Discard,
                _ => Moves(k) ? ReadKey.Box : ReadKey.Host,
            },
            _ => ReadKey.Host,
        };
    }

    private static bool Moves(Keys k) => k is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown;
    private static ReadKey Function(Keys k) => k is >= Keys.F1 and <= Keys.F24 ? ReadKey.Host : ReadKey.Nothing;
}
