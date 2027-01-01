namespace Twin;

// A new text that has no file yet: the store of its TextDocument. The first save makes the file, named by the title typed so far (TextTitle.Draft); from then
// on it is that file's store. An empty text is never saved, so it makes nothing by itself; a title or a day given to it does (TextEditor.MakeFile). A day picked meanwhile (Day) becomes the file's date of creation. Tests: tests/TextTitleTests.cs.
internal sealed class TextDraft(IPlace place, string dir) : ITextStore
{
    private readonly object _making = new();
    private ITextStore? _file;
    private volatile string? _path;

    public string Dir => dir;
    public string Key { get; } = OnlinePath.Join(dir, TextTitle.New);      // stands for the file in the editor until there is one
    public volatile string Title = "";      // as typed over the text
    private volatile object? _day, _dayMade;                                   // (boxed: read by the thread that saves)
    public DateTime? Day { get => (DateTime?)_day; set => _day = value; }      // the date of creation picked for the file; null = the day it is made
    public string? Path => _path;           // null = no file yet
    public string Name => _path is { } made ? OnlinePath.Leaf(made) : TextTitle.Draft(Title, _ => false);      // of the file, or as its title wants it
    public event Action<string>? Made;      // (on the thread that saves)

    public bool ReadOnly => false;
    public byte[] Read(int limit) => _file?.Read(limit) ?? [];
    public void Write(byte[] bytes) { if (!Create(bytes)) _file!.Write(bytes); }

    // Makes the file with these bytes; false = it is there already.
    public bool Create(byte[] bytes)
    {
        string path;
        lock (_making)
        {
            if (_file != null) return false;
            var name = TextTitle.Draft(Title, n => place.Taken(dir, n));
            void Fill(string at) { using var f = new FileStream(at, FileMode.CreateNew); f.Write(bytes); }
            if (PlaceOperations.Make(place, dir, name, false, Fill) is { } no) throw new IOException(no.Message);
            path = OnlinePath.Join(dir, name);
            _file = TextStores.For(path);
            if (Day is { } day)
                try { CreatedDate.Set(path, day, DateTime.Now); _dayMade = day; }
                catch (Exception) { }      // (the text is saved all the same; the panel tries again and says why: DayLeft)
            _path = path;      // (last: from here on the date is the panel's to change)
        }
        Made?.Invoke(path);
        return true;
    }

    // The date the file made does not have yet: picked too late for the save that made it, or refused then. Answered once.
    public DateTime? DayLeft()
    {
        if (_path == null || Equals(_day, _dayMade)) return null;
        _dayMade = _day;
        return Day;
    }
}
