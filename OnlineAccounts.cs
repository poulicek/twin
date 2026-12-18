namespace Twin;

// An account the user is signed in to: what the menus call it, the root of its drive, how to sign out of it.
internal sealed record OnlineAccount(string Service, string Name, string Root, Action SignOut)
{
    public string Label => Name.Length > 0 ? $"{Service} – {Name}" : Service;      // the name of the first account is known only after its drive was opened once
}

// An online drive service. The menus are made from this list: a new service is one more line here (and its own kind of place in PaneLocation).
// Root = where its first account is (opening it signs in), Add = signs in to one more account (blocks: pool thread); Several = false: one account only.
internal sealed record OnlineService(string Name, string Root, Func<List<OnlineAccount>> Accounts, Func<(string Root, bool Added)> Add, bool Several = true)
{
    public static readonly OnlineService[] All =
    {
        new(OnlinePath.Title, OnlinePath.Root,
            () => OnlineDrive.SignedIn().Select(who => new OnlineAccount(OnlinePath.Title, OnlineAuth.Name(who), OnlinePath.AccountRoot(who), () => OnlineAuth.SignOut(who))).ToList(),
            OnlineDrive.AddAccount),
        new(OnlinePath.GoogleTitle, OnlinePath.GoogleRoot,
            () => GoogleAuth.SignedIn() ? new() { new OnlineAccount(OnlinePath.GoogleTitle, GoogleAuth.Name(), OnlinePath.GoogleRoot, GoogleAuth.SignOut) } : new(),
            GoogleDrive.AddAccount, Several: false),
    };

    // The account whose sign-in opens this path (also a folder from a sharing link); null = none.
    public static OnlineAccount? AccountOf(string path)
    {
        if (!OnlinePath.Is(path)) return null;
        var root = OnlinePath.IsGoogle(path) ? OnlinePath.GoogleRoot : OnlinePath.AccountRoot(OnlineDrive.AccountOf(path));
        return All.SelectMany(s => s.Accounts()).FirstOrDefault(a => PaneLocation.Same(a.Root, root));
    }
}
