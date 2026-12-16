using System.Text.Json;

namespace Twin;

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
    public string Theme { get; set; } = "auto";
    public bool ShowHidden { get; set; } = true;
    public bool ShowKeyBar { get; set; }
    public bool SinglePane { get; set; }                   // one panel instead of two (Ctrl+P)
    public bool AutoUpdate { get; set; } = true;           // install promoted GitHub releases in the background (restart to use)
    public string Columns { get; set; } = "ext,size,date,time";
    public string Editor { get; set; } = "notepad.exe";
    public Dictionary<string, string> HotPaths { get; set; } = new();
    public List<string> Favorites { get; set; } = new();
    public string? HomePath { get; set; }                         // the one "home" folder (Ctrl+.); null = the user profile folder
    public string? OnlineClientId { get; set; }                   // application (client) ID of the user's own app registration (online OneDrive)
    public string? OnlineBrowser { get; set; }                    // program that opens the sign-in page (e.g. a browser .exe, optionally followed by arguments); null = system default
    public List<OnlineMount> OnlineMounts { get; set; } = new();  // folders opened from sharing links
    public Dictionary<string, string> FavoriteNames { get; set; } = new();     // friendly names of favourites (path -> name)

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin", "settings.json");

    public static Settings Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
