namespace Twin;

// Which text the F3 view holds and what becomes of it: opened, read again, made Markdown, renamed by the title over it.
// Only the state and its transitions; PaneView (TextEdit, Title) carries them out. Tests: tests/ViewedTextTests.cs.
internal sealed class ViewedText
{
    private string _stamp = "";      // the version of the file that was seen last
    private string _was = "";        // the text file the shown Markdown was made from, until the list moves to it

    public string Path { get; private set; } = "";         // the file shown ("" = none)
    public string Titled { get; private set; } = "";       // the file whose title the field over the text holds ("" = it is not shown)

    public enum Step { Nothing, Open, Recheck }

    // Does showing `path` leave the file shown? (What is typed as its title is carried out first.)
    public bool Leaves(string path) => path != _was && path != Path;

    // The list's cursor is on `path`, of the version `stamp`: what the editor has to do for it.
    public Step Show(string path, string stamp)
    {
        if (path == _was) return Step.Nothing;      // (the list still has the text file that became the one shown)
        _was = "";
        var step = path != Path ? Step.Open : stamp != _stamp ? Step.Recheck : Step.Nothing;
        (Path, _stamp) = (path, stamp);
        return step;
    }

    public void Converted(string from, string to) => (Path, _was) = (to, from);

    // The file got another name. True = the title field is about it.
    public bool Renamed(string from, string to)
    {
        if (Path == from) Path = to;
        if (Titled != from) return false;
        Titled = to;
        return true;
    }

    public void Leave() => Path = "";

    // The title field is to show the file shown. False = it does already.
    public bool Retitle() { if (Titled == Path) return false; Titled = Path; return true; }
    public void DropTitle() => Titled = "";
}
