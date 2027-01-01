using System.Text.RegularExpressions;

namespace Twin;

// The devices behind the seam of the online services: a place whose files are listed and fetched, never on the disk. It has no accounts and nothing is written to it, so it is
// not among OnlineServices.All (the menus of accounts), only found by OnlineServices.For. The commands are refused before (PaneLocation.ReadOnly); what throws here is the last guard.
internal sealed class DeviceService(Devices devices) : IOnlineService
{
    private static OnlineException No() => new(Devices.ReadOnlyText);

    public string Name => "Device";
    public string Scheme => OnlinePath.DeviceScheme;
    public string Root => OnlinePath.DeviceRoot;
    public List<OnlineAccount> Accounts() => new();
    public (string Root, bool Added) Add() => throw No();
    public string? Who(string path) => OnlinePath.DeviceOf(path);
    public string RootName() => Name;
    public string DeleteGoesTo => "";
    public bool Waiting => false;
    public bool CancelSignIn() => false;
    public Func<string>? OfficeAddress(string path, string ext) => null;

    public bool KnownMount(string path) => OnlinePath.DeviceOf(path) != null;      // (a favorite stays while the device is away)
    public bool Ready(string path) => devices.Connected(path);
    public string DisplayName(string path) => string.Join("\\", OnlinePath.Segments(path));
    public bool OwnsLink(string text) => false;
    public string OpenLink(string link, string fromPath) => throw No();
    public string MigrateOld(string path) => path;

    public List<Entry> Read(string path, Regex? filter) => devices.Read(path, filter);
    public IEnumerable<Entry> Search(string root, string text) => throw new OnlineException("Files on a device are found by name only");      // (names: Search reads the folders)
    public string WebUrl(string path) => throw No();
    public void CreateFolder(string parent, string name) => throw No();
    public void CreateFile(string parent, string name, byte[] contents) => throw No();
    public string EnsureFolders(string parent, IEnumerable<string> names) => throw No();
    public void Rename(string path, string newName) => throw No();
    public bool SetsCreated => false;
    public void SetCreated(string path, DateTime made, DateTime now) => throw No();
    public void Delete(string path) => throw No();
    public string Duplicate(OnlineItem item) => throw No();
    public byte[]? Thumbnail(string path, int size) => devices.Thumbnail(path, size);

    private readonly Client _files = new(devices);
    public void Download(OnlineItem item, string localDir, string name) => OnlineTree.DownloadTree(_files, item.Path, item.IsDir, item.Time, localDir, name);
    public void Upload(string local, string dir, string name) => throw No();
    public bool CopiesWithin(string from, string to) => false;
    public void CopyWithin(OnlineItem item, string dir, string name, bool move) => throw No();
    public string CopyToOpen(string path, DateTime time) => OnlineTree.CopyToOpen(_files, path, time);
    public Stream OpenRead(string path) => devices.Open(path);

    private sealed class Client(Devices devices) : OnlineTree.IClient
    {
        public List<Entry> Read(string dir, Regex? filter) => devices.Read(dir, filter);
        public Stream OpenRead(string path) => devices.Open(path);
        public DateTime TimeOf(string path) => devices.TimeOf(path);
        public bool Marked(string path) => false;
        public void CreateFolder(string parent, string name) => throw No();
        public void UploadFile(string local, string dest) => throw No();
        public void Copy(OnlineItem item, string destDir, string name, bool move) => throw No();
        public void Delete(string path) => throw No();
    }
}
