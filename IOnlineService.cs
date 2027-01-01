using System.Text.RegularExpressions;

namespace Twin;

// An online drive service (OneDrive, Google Drive): everything the rest of Twin needs from one, so that nothing outside the adapters asks which it is.
// A path finds its service in `OnlineServices.For`; what delete means, how names look and how accounts are told apart is the adapter's own business.
// DeviceService puts cameras and phones behind it, read-only. Two adapters of online drives satisfy it (OnlineDrive for OneDrive, GoogleDrive for Google Drive); a new service is a third one, plus its kind of place in PaneLocation.
internal interface IOnlineService : IOnlineWrites
{
    // ---- the service and its accounts (the menus are made from these) -------------------------------------------------
    string Name { get; }
    string Scheme { get; }                                     // what its paths start with ("onedrive:")
    string Root { get; }                                       // where its first account is (opening it signs in)
    List<OnlineAccount> Accounts();                            // the accounts Twin is signed in to
    (string Root, bool Added) Add();                           // signs in to one more account (blocks: pool thread)
    string? Who(string path);                                  // the account whose sign-in opens this path (null = the first one)
    string RootName();                                         // what the root of the first account is called (just the service while there is one account)
    string DeleteGoesTo { get; }                               // where a deleted item goes ("recycle bin", "trash"); the confirmation says so
    bool Waiting { get; }                                      // a sign-in waits for the browser
    bool CancelSignIn();                                       // Esc while it waits: gives it up; false = none waited

    // Editing a file in Office straight from the service: null = not possible here (a temporary copy opens), else gives the address Office takes (blocks: pool thread).
    Func<string>? OfficeAddress(string path, string ext);

    // ---- places -------------------------------------------------------------------------------------------------------
    bool KnownMount(string path);                              // is the account / link of this path known (no network)
    bool Ready(string path);                                   // can it be opened without asking the user to sign in
    string DisplayName(string path);                           // for menus: favorites, the Ctrl card
    bool OwnsLink(string text);                                // is this typed text a sharing link of this service
    string OpenLink(string link, string fromPath);             // the place a sharing link leads to (blocks: pool thread); `fromPath` = where the user is, its account is asked first
    string MigrateOld(string path);                            // paths saved by older versions

    // ---- items (all of them block: pool thread) ------------------------------------------------------------------------
    List<Entry> Read(string path, Regex? filter);
    IEnumerable<Entry> Search(string root, string text);       // the service's own search; which hits count is Search.cs's decision
    string WebUrl(string path);
    string EnsureFolders(string parent, IEnumerable<string> names);
    bool SetsCreated { get; }                                  // can a file get another date of creation
    void SetCreated(string path, DateTime made, DateTime now); // and that it was changed `now`
    void Delete(string path);                                  // to the recycle bin / trash of the service
    string Duplicate(OnlineItem item);                         // a copy next to the original; returns the new name
    byte[]? Thumbnail(string path, int size);                  // the service's own small picture of a file (image bytes, about `size` pixels or more); null = it has none

    // ---- transfers ----------------------------------------------------------------------------------------------------
    void Download(OnlineItem item, string localDir, string name);
    void Upload(string local, string dir, string name);
    bool CopiesWithin(string from, string to);                 // can this service copy / move between these two paths on its own side (else: through a temporary copy)
    void CopyWithin(OnlineItem item, string dir, string name, bool move);
    string CopyToOpen(string path, DateTime time);             // a temporary local copy of a file, for its program
    Stream OpenRead(string path);                              // the contents of a file dragged out of Twin, as they arrive
}

internal sealed class OneDriveService : IOnlineService
{
    public string Name => OnlinePath.Title;
    public string Scheme => OnlinePath.Scheme;
    public string Root => OnlinePath.Root;
    public List<OnlineAccount> Accounts() => OnlineDrive.SignedIn().Select(who => new OnlineAccount(OnlinePath.Title, OnlineAuth.Name(who), OnlinePath.AccountRoot(who), () => OnlineAuth.SignOut(who))).ToList();
    public (string Root, bool Added) Add() => OnlineDrive.AddAccount();
    public string? Who(string path) => OnlineDrive.AccountOf(path);
    public string RootName() => OnlineDrive.RootName(null);
    public string DeleteGoesTo => "recycle bin";
    public bool Waiting => OnlineAuth.Waiting;
    public bool CancelSignIn() => OnlineAuth.CancelSignIn();
    public Func<string>? OfficeAddress(string path, string ext) =>
        OfficeUri.SchemeOf(ext) is { } scheme && OfficeUri.Installed(scheme) ? () => OfficeUri.Uri(scheme, OnlineDrive.FileUrl(path)) : null;

    public bool KnownMount(string path) => OnlineDrive.KnownMount(path);
    public bool Ready(string path) => OnlineDrive.Ready(path);
    public string DisplayName(string path) => OnlineDrive.DisplayName(path);
    public bool OwnsLink(string text) => OnlinePath.IsOneDriveLink(text);
    public string OpenLink(string link, string fromPath) => OnlineDrive.OpenLinkAsPlace(link, OnlineServices.For(fromPath) == this ? OnlineDrive.AccountOf(fromPath) : null);
    public string MigrateOld(string path) => OnlineDrive.MigrateOld(path);

    public List<Entry> Read(string path, Regex? filter) => OnlineDrive.Read(path, filter);
    public IEnumerable<Entry> Search(string root, string text) => OnlineDrive.Search(root, text);
    public string WebUrl(string path) => OnlineDrive.WebUrl(path);
    public void CreateFolder(string parent, string name) => OnlineDrive.CreateFolder(parent, name);
    public void CreateFile(string parent, string name, byte[] contents) => OnlineDrive.CreateFile(parent, name, contents);
    public string EnsureFolders(string parent, IEnumerable<string> names) => OnlineDrive.EnsureFolders(parent, names);
    public void Rename(string path, string newName) => OnlineDrive.Rename(path, newName);
    public bool SetsCreated => true;
    public void SetCreated(string path, DateTime made, DateTime now) => OnlineDrive.SetCreated(path, made, now);
    public void Delete(string path) => OnlineDrive.Delete(path);
    public string Duplicate(OnlineItem item) => OnlineDrive.Duplicate(item);
    public byte[]? Thumbnail(string path, int size) => OnlineDrive.Thumbnail(path, size);

    public void Download(OnlineItem item, string localDir, string name) => OnlineDrive.Cloud.Download(item, localDir, name);
    public void Upload(string local, string dir, string name) => OnlineDrive.Cloud.Upload(local, dir, name);
    public bool CopiesWithin(string from, string to) => true;      // (between drives, links and accounts it makes the temporary copy itself)
    public void CopyWithin(OnlineItem item, string dir, string name, bool move) => OnlineDrive.Cloud.Copy(item, dir, name, move);
    public string CopyToOpen(string path, DateTime time) => OnlineDrive.CopyToOpen(path, time);
    public Stream OpenRead(string path) => OnlineDrive.OpenRead(path);
}

internal sealed class GoogleDriveService : IOnlineService
{
    public string Name => OnlinePath.GoogleTitle;
    public string Scheme => OnlinePath.GoogleScheme;
    public string Root => OnlinePath.GoogleRoot;
    public List<OnlineAccount> Accounts() => GoogleDrive.SignedIn().Select(who => new OnlineAccount(OnlinePath.GoogleTitle, GoogleAuth.Name(who), OnlinePath.GoogleAccountRoot(who), () => GoogleAuth.SignOut(who))).ToList();
    public (string Root, bool Added) Add() => GoogleDrive.AddAccount();
    public string? Who(string path) => GoogleDrive.Who(path);
    public string RootName() => GoogleDrive.RootName(null);
    public string DeleteGoesTo => "trash";
    public bool Waiting => GoogleAuth.Waiting;
    public bool CancelSignIn() => GoogleAuth.CancelSignIn();
    public Func<string>? OfficeAddress(string path, string ext) => null;      // (Office opens no address of Drive)

    public bool KnownMount(string path) => GoogleDrive.KnownMount(path);
    public bool Ready(string path) => GoogleDrive.Ready(path);
    public string DisplayName(string path) => GoogleDrive.DisplayName(path);
    public bool OwnsLink(string text) => OnlinePath.IsGoogleLink(text);
    public string OpenLink(string link, string fromPath) => GoogleDrive.MountFromLink(link, OnlineServices.For(fromPath) == this ? GoogleDrive.Who(fromPath) : null);
    public string MigrateOld(string path) => path;      // (the layout of OneDrive's old versions is no business of Drive)

    public List<Entry> Read(string path, Regex? filter) => GoogleDrive.Read(path, filter);
    public IEnumerable<Entry> Search(string root, string text) => GoogleDrive.Search(root, text);
    public string WebUrl(string path) => GoogleDrive.WebUrl(path);
    public void CreateFolder(string parent, string name) => GoogleDrive.CreateFolder(parent, name);
    public void CreateFile(string parent, string name, byte[] contents) => GoogleDrive.CreateFile(parent, name, contents);
    public string EnsureFolders(string parent, IEnumerable<string> names) => GoogleDrive.EnsureFolders(parent, names);
    public void Rename(string path, string newName) => GoogleDrive.Rename(path, newName);
    public bool SetsCreated => false;      // (Drive takes that date only with a new file)
    public void SetCreated(string path, DateTime made, DateTime now) => throw new OnlineException("Google Drive does not change the date of creation");
    public void Delete(string path) => GoogleDrive.Delete(path);
    public string Duplicate(OnlineItem item) => GoogleDrive.Duplicate(item);
    public byte[]? Thumbnail(string path, int size) => GoogleDrive.Thumbnail(path, size);

    public void Download(OnlineItem item, string localDir, string name) => GoogleDrive.Cloud.Download(item, localDir, name);
    public void Upload(string local, string dir, string name) => GoogleDrive.Cloud.Upload(local, dir, name);
    public bool CopiesWithin(string from, string to) => GoogleDrive.Who(from) is var a && string.Equals(a, GoogleDrive.Who(to), StringComparison.OrdinalIgnoreCase);      // (another account: no shared items)
    public void CopyWithin(OnlineItem item, string dir, string name, bool move) => GoogleDrive.CopyWithin(item, dir, name, move);
    public string CopyToOpen(string path, DateTime time) => GoogleDrive.CopyToOpen(path, time);
    public Stream OpenRead(string path) => GoogleDrive.OpenRead(path);
}
