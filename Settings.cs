using System.Text.Json;
using System.Text.Json.Serialization;

namespace Twin;

// What Twin remembers, in settings.json. Several windows can be open, so nobody writes the whole file from memory: `Change` applies one
// change to this window's values and to what the file holds at that moment, and takes over the saved places other windows have added.
// A file that cannot be understood is put aside (settings.damaged.json), one that cannot be read right now is not written.
internal sealed class Settings
{
    public string Left { get; set; } = "";
    public string Right { get; set; } = "";
    public string LeftSort { get; set; } = "name";
    public string RightSort { get; set; } = "name";
    public bool LeftDesc { get; set; }
    public bool RightDesc { get; set; }
    public int ActivePane { get; set; }
    public double Split { get; set; } = 0.5;
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; }
    public int W { get; set; } = 1100;
    public int H { get; set; } = 680;
    public bool Maximized { get; set; }
    public int PadX { get; set; } = int.MinValue;          // the window of Twinpad, as it was closed last
    public int PadY { get; set; }
    public int PadW { get; set; } = 760;
    public int PadH { get; set; } = 820;
    public bool PadMaximized { get; set; }
    public int NoteW { get; set; } = PadNote.Side;         // Twinpad as a sticky note, at 96 DPI
    public int NoteH { get; set; } = PadNote.Side;
    public string Theme { get; set; } = "auto";
    public bool ShowHidden { get; set; } = true;
    public bool ShowKeyBar { get; set; }
    public bool ShowPreviews { get; set; } = true;         // the thumbnail card beside the cursor row (Ctrl+Q)
    public bool CheckSpelling { get; set; } = true;        // misspelt words underlined in an edited text (its right-click menu)
    public bool SinglePane { get; set; }                   // one panel instead of two (Ctrl+P)
    public bool AutoUpdate { get; set; } = true;           // install promoted GitHub releases in the background (restart to use)
    public DateTime RecoveredAsked { get; set; }           // when it was asked last whether old copies of texts may go (RecoveredTexts)
    public string Columns { get; set; } = "ext,size,date,time";
    public Dictionary<string, string> HotPaths { get; set; } = new();
    public List<string> Favorites { get; set; } = new();
    public string? HomePath { get; set; }                         // the one "home" folder (Ctrl+;); null = the user profile folder
    public string? OnlineClientId { get; set; }                   // application (client) ID of the user's own app registration (online OneDrive)
    public string? GoogleClientId { get; set; }                   // client ID and secret of the user's own Google Cloud OAuth client (Google Drive)
    public string? GoogleClientSecret { get; set; }
    public List<GoogleLink> GoogleLinks { get; set; } = new();    // Drive folders opened from links (gdrive:\Opened by link\name)
    public List<OnlineMount> OnlineMounts { get; set; } = new();  // folders opened from sharing links
    public bool OnlinePathsV2 { get; set; }                       // saved onedrive: paths were converted to the layout with the own drive as root
    public Dictionary<string, string> FavoriteNames { get; set; } = new();     // friendly names of favourites (path -> name)
    public List<string> FavoriteTiles { get; set; } = new();                   // favourites that open in the tiles view
    public List<string> FavoriteNotes { get; set; } = new();                   // favourites that open with the notes; the rest of them in the list
    public List<string> FavoriteFiles { get; set; } = new();                   // favourites that are files (the rest are folders)
    public List<NamePattern> FolderPatterns { get; set; } = new();             // names with variables used for new folders (F7)
    public List<NamePattern> FilePatterns { get; set; } = new();               // ... and for new files
    public bool SkipInFilter { get; set; } = true;                             // "Skip existing" of an F5 / F6 with a filter (an ordinary one always starts without it)
    public bool ImportOffer { get; set; } = true;                              // a card with photos that is put in is offered to be imported (ImportPreset)
    public List<string> ImportTo { get; set; } = new();                        // where imports went, the last one first
    public string ImportName { get; set; } = "";                              // the name mask of the last one ("" = by year and month)
    public bool ImportSkip { get; set; } = true;
    public List<string> RecentSearches { get; set; } = new();                  // the last typed searches (not paths), newest first, offered by the address bar

    [JsonIgnore] public bool KeepFile;                            // diagnostics: changes stay in memory
    [JsonIgnore] public string? Problem { get; private set; }     // what to tell the user about the file
    [JsonIgnore] public string? File { get; private set; }        // null = only in memory

    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin", "settings.json");
    private readonly List<Action<Settings>> _waiting = new();     // changes the file has not got yet
    private (DateTime, long) _seen;                                       // the file as this window knows it

    public static Settings Load(string? file = null)
    {
        file ??= DefaultFile;
        Settings s; string? problem = null;
        try { s = Read(file, ref problem) ?? new(); } catch { s = new(); problem = "The settings could not be read, the defaults are used for now"; }
        s.File = file; s.Problem = problem; s._seen = Stamp(file);
        return s;
    }

    private static (DateTime, long) Stamp(string file) { try { var f = new FileInfo(file); return (f.LastWriteTimeUtc, f.Exists ? f.Length : 0); } catch { return default; } }

    // null = there is no file, or a damaged one (now put aside). Throws when it cannot be read at the moment.
    private static Settings? Read(string file, ref string? problem)
    {
        for (int attempt = 0; ; attempt++)
            try
            {
                if (!System.IO.File.Exists(file)) return null;
                var s = JsonSerializer.Deserialize(System.IO.File.ReadAllText(file), SettingsJson.Default.Settings) ?? throw new JsonException();
                s.HotPaths ??= new(); s.Favorites ??= new(); s.OnlineMounts ??= new(); s.GoogleLinks ??= new(); s.FavoriteNames ??= new(); s.FavoriteTiles ??= new(); s.FavoriteNotes ??= new(); s.FavoriteFiles ??= new(); s.FolderPatterns ??= new(); s.FilePatterns ??= new(); s.RecentSearches ??= new(); s.ImportTo ??= new(); s.ImportName ??= "";
                return s;
            }
            catch (JsonException)
            {
                var aside = Path.ChangeExtension(file, ".damaged.json");
                System.IO.File.Move(file, aside, overwrite: true);
                problem = "The settings were damaged and start anew; the old ones are in " + aside;
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5) { Thread.Sleep(30); }
    }

    private Settings Copy() => JsonSerializer.Deserialize(JsonSerializer.Serialize(this, SettingsJson.Default.Settings), SettingsJson.Default.Settings)!;

    // The one way to keep something. The same change runs twice, on this window's values and on the file's.
    public void Change(Action<Settings> change)
    {
        var before = File == null || KeepFile ? null : Copy();      // what a missing file starts from
        change(this);
        if (before == null) return;
        _waiting.Add(change);
        using var one = new Mutex(false, "Twin.settings"); bool mine = false;
        try
        {
            try { mine = one.WaitOne(2000); } catch (AbandonedMutexException) { mine = true; }
            string? problem = null;
            var now = Read(File!, ref problem) ?? before;
            foreach (var c in _waiting) c(now);
            now.OnlineMounts = Join(now.OnlineMounts, OnlineMounts).Where(m => now.Points(m)).ToList();      // folders opened from sharing links are not remembered, unless a saved place is in them
            Directory.CreateDirectory(Path.GetDirectoryName(File!)!);
            using (var f = new FileStream(File + ".new", FileMode.Create)) { JsonSerializer.Serialize(f, now, SettingsJson.Default.Settings); f.Flush(true); }
            for (int attempt = 0; ; attempt++)
                try { System.IO.File.Move(File + ".new", File!, overwrite: true); break; }      // never a half-written file
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 20) { Thread.Sleep(25); }      // a virus scanner or a synchronisation is looking at it
            _waiting.Clear(); _seen = Stamp(File!); TakeOver(now);
        }
        catch { }      // kept for the next change
        finally { if (mine) one.ReleaseMutex(); }
    }

    // Another window may have saved places: take them over. Cheap when nothing changed.
    public void Refresh()
    {
        if (File == null || KeepFile || Stamp(File) == _seen) return;
        try { string? problem = null; if (Read(File, ref problem) is { } now) { _seen = Stamp(File); foreach (var c in _waiting) c(now); TakeOver(now); } } catch { }
    }

    private void TakeOver(Settings now)
    {
        Favorites = now.Favorites.ToList(); FavoriteNames = new(now.FavoriteNames); FavoriteTiles = now.FavoriteTiles.ToList(); FavoriteNotes = now.FavoriteNotes.ToList(); FavoriteFiles = now.FavoriteFiles.ToList(); HotPaths = new(now.HotPaths); HomePath = now.HomePath;
        FolderPatterns = now.FolderPatterns.ToList(); FilePatterns = now.FilePatterns.ToList(); RecentSearches = now.RecentSearches.ToList();
        ImportTo = now.ImportTo.ToList(); (ImportName, ImportSkip, ImportOffer) = (now.ImportName, now.ImportSkip, now.ImportOffer); SkipInFilter = now.SkipInFilter;
        RecoveredAsked = now.RecoveredAsked;
        OnlineMounts = Join(OnlineMounts, now.OnlineMounts);
        // Drive links are kept and forgotten only through `Change`, so the file has all of them: its list counts (a merge would bring back one that another window forgot)
        GoogleLinks = now.GoogleLinks.DistinctBy(l => ((l.Account ?? "").ToLowerInvariant(), l.Id)).ToList();
    }

    private static List<OnlineMount> Join(List<OnlineMount> a, List<OnlineMount> b) => a.Concat(b).DistinctBy(m => m.Name.ToLowerInvariant()).ToList();

    private bool Points(OnlineMount m) => Favorites.Concat(HotPaths.Values).Append(HomePath ?? "").Any(p => OnlinePath.Is(p) && string.Equals(OnlinePath.Split(p).Mount, m.Name, StringComparison.OrdinalIgnoreCase));
}

// Made by the compiler: reading them by reflection would hold up the start.
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
