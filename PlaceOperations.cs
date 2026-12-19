namespace Twin;

// Making and renaming the items of a folder, the same for every kind of place: the control asks, the place (disk or an online service) does it,
// and the answer says what to show. The names are vetted here once, each place by its own rules (see IPlace.Problem / Taken).
internal interface IPlace
{
    string? Problem(string name);                                // what is wrong with a new name before the place is asked (null = nothing; the disk leaves it to Windows: "a\b" makes folders on the way)
    bool Taken(string folder, string name);                      // is the name in use, as this place compares names
    bool IsFile(string folder, string name);                     // a file of that name exists
    void MakeFolder(string folder, string name);                 // a name with steps ("a\b") makes the folders on the way (disk)
    void MakeFile(string folder, string name, Action<string> make, bool parents);      // make writes the file at the path it is given; parents: the folders on the way are made first
    void Rename(string path, bool isDir, string newName);       // the item stays in its folder
    void Move(string from, string to, bool isDir);               // one step of Renaming.Run (the same folder; online only the name counts)
}

// Folders and files of the disk. Windows compares names without regard to case.
internal sealed class DiskPlace : IPlace
{
    public string? Problem(string name) => null;
    public bool Taken(string folder, string name) => Path.Exists(Path.Combine(folder, name));
    public bool IsFile(string folder, string name) => File.Exists(Path.Combine(folder, name));
    public void MakeFolder(string folder, string name) => Directory.CreateDirectory(Path.Combine(folder, name));
    public void MakeFile(string folder, string name, Action<string> make, bool parents)
    {
        var full = Path.Combine(folder, name);
        if (parents) Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        make(full);
    }
    public void Rename(string path, bool isDir, string newName) => Move(path, Path.Combine(Path.GetDirectoryName(path)!, newName), isDir);
    public void Move(string from, string to, bool isDir) { if (isDir) Directory.Move(from, to); else File.Move(from, to); }
}

// The three calls an online service answers to (IOnlineService has them).
internal interface IOnlineWrites
{
    void CreateFolder(string parent, string name);
    void CreateFile(string parent, string name, byte[] contents);      // refused when the name is taken
    void Rename(string path, string newName);
}

// An online folder: a name is taken when the listing shown has it (the server may not list a new item yet), compared without regard to case; no invalid characters.
internal sealed class OnlinePlace : IPlace
{
    private readonly Func<string, bool> _listed;
    private readonly Func<string, IOnlineWrites> _service;
    public OnlinePlace(Func<string, bool> listed, Func<string, IOnlineWrites>? service = null) { _listed = listed; _service = service ?? (p => OnlineServices.Of(p)); }

    public string? Problem(string name) => name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "Invalid characters in name" : null;
    public bool Taken(string folder, string name) => _listed(name);
    public bool IsFile(string folder, string name) => false;
    public void MakeFolder(string folder, string name) => _service(folder).CreateFolder(folder, name);
    public void MakeFile(string folder, string name, Action<string> make, bool parents)
    {
        var tmp = TempCopies.Default.NewFolder("new");
        try { var f = Path.Combine(tmp, name); make(f); _service(folder).CreateFile(folder, name, File.ReadAllBytes(f)); }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }
    public void Rename(string path, bool isDir, string newName) => _service(path).Rename(path, newName);
    public void Move(string from, string to, bool isDir) => Rename(from, isDir, Path.GetFileName(to));
}

internal static class PlaceOperations
{
    // Why a new name is refused: the message and whether it is the name being taken.
    public readonly record struct Refusal(string Message, bool Taken);

    public static Refusal? Vet(IPlace place, string folder, string name)
    {
        if (place.Problem(name) is { } p) return new(p, false);
        return place.Taken(folder, name) ? new("Already exists: " + name, true) : null;
    }

    // Vets the name, then makes the folder (isFolder) or the file (make writes it).
    public static Refusal? Make(IPlace place, string folder, string name, bool isFolder, Action<string>? make = null)
    {
        if (Vet(place, folder, name) is { } r) return r;
        if (isFolder) place.MakeFolder(folder, name); else place.MakeFile(folder, name, make ?? (_ => { }), true);
        return null;
    }

    // One item, or all of them or none (Renaming.Run; the same mover as a single rename).
    public static void Rename(IPlace place, string path, bool isDir, string newName) => place.Rename(path, isDir, newName);
    public static void RenameMany(IPlace place, IReadOnlyList<Renaming.Item> plan) => Renaming.Run(plan, place.Move);
}
