namespace Twin;

// One account of one online service, as a value: which service (its path scheme) and which account (null = the first one).
// Two paths are on the same account exactly when their keys are equal; this is what decides copy or move, and what the menus match against.
internal readonly record struct OnlineAccountKey(string Scheme, string? Who)
{
    public bool Google => Scheme == OnlinePath.GoogleScheme;
    public string Root => Scheme == OnlinePath.DeviceScheme ? OnlinePath.DeviceRoot + Who : Google ? OnlinePath.GoogleAccountRoot(Who) : OnlinePath.AccountRoot(Who);

    public bool Equals(OnlineAccountKey other) => Scheme == other.Scheme && string.Equals(Who, other.Who, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(Scheme, Who?.ToLowerInvariant());
}

// The online services Twin knows, and the one place that asks which of them (and which account) a path belongs to.
internal static class OnlineServices
{
    public static readonly IOnlineService[] All = { new OneDriveService(), new GoogleDriveService() };      // (the order of the menus)
    private static readonly IOnlineService Device = new DeviceService(Devices.Shared);      // (has no account, so the menus leave it out)

    // null = not an online path
    public static IOnlineService? For(string path) => OnlinePath.IsDevice(path) ? Device : All.FirstOrDefault(s => path.StartsWith(s.Scheme, StringComparison.OrdinalIgnoreCase));

    // for a path that is known to be an online one
    public static IOnlineService Of(string path) => For(path) ?? throw new InvalidOperationException("Not an online path: " + path);

    // the service of a path, only with an account that is signed in: what asks this never opens a sign-in page
    public static IOnlineService Require(string path) => Of(path) is var s && s.Ready(path) ? s : throw new OnlineException(NotReady(path));

    public static string NotReady(string path) => OnlinePath.DeviceOf(path) is { } name ? name + " is not connected" : "Not signed in";

    // the service a typed sharing link belongs to; null = none
    public static IOnlineService? ForLink(string text) => All.FirstOrDefault(s => s.OwnsLink(text));

    // The account whose sign-in opens this path (a folder from a OneDrive sharing link: the account it was opened with); null = not an online path.
    public static OnlineAccountKey? AccountOf(string path) => For(path) is { } s ? new(s.Scheme, s.Who(path)) : null;

    // The signed-in account of the menus whose drive this path is on (also a folder from a sharing link); null = none.
    public static OnlineAccount? SignedAccount(string path) =>
        AccountOf(path) is { } key ? All.SelectMany(s => s.Accounts()).FirstOrDefault(a => PaneLocation.Same(a.Root, key.Root)) : null;

    // paths saved by older versions (any path: not an online one stays as it is)
    public static string MigrateOld(string path) => For(path)?.MigrateOld(path) ?? path;

    // ---- transfers between any two places, the service's own copy where it has one -------------------------------------
    public static readonly Transfer.ICloud Cloud = new Steps();

    private sealed class Steps : Transfer.ICloud
    {
        public List<Entry> List(string dir) => Of(dir).Read(dir, null);
        public void Download(OnlineItem item, string localDir, string name) => Of(item.Path).Download(item, localDir, name);
        public void Upload(string local, string dir, string name) => Of(dir).Upload(local, dir, name);
        public void Delete(string path) => Of(path).Delete(path);

        // within one service where it can, else (another service, or another account that shares nothing) through a temporary copy
        public void Copy(OnlineItem item, string dir, string name, bool move)
        {
            var from = Of(item.Path);
            if (from == Of(dir) && from.CopiesWithin(item.Path, dir)) { from.CopyWithin(item, dir, name, move); return; }
            var tmp = TempCopies.Default.NewFolder("transfer");
            try
            {
                from.Download(item, tmp, name);
                Of(dir).Upload(System.IO.Path.Combine(tmp, name), dir, name);
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
            if (move) from.Delete(item.Path);
        }
    }
}
