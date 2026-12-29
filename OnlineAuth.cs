using System.Net.Http;

namespace Twin;

// Sign-in for the online OneDrive: Microsoft identity platform v2, personal accounts, no client secret (the app is a public client with a built-in
// application ID). Nothing but login.microsoftonline.com is contacted. How signing in works and where the accounts are kept is `OAuthAccounts`
// (online.dat for the first account, online-<id>.dat for each further one).
internal static class OnlineAuth
{
    private const string Authority = "https://login.microsoftonline.com/consumers/oauth2/v2.0/";
    private const string Scopes = "Files.ReadWrite.All offline_access";

    private static readonly OAuthAccounts Store = new(new OAuthProvider
    {
        Service = "OneDrive", SignInService = "Microsoft", FilePrefix = "online", RedirectHost = "localhost",
        AuthorizeUrl = Authority + "authorize", TokenUrl = Authority + "token",
        Scopes = Scopes + " openid profile email", RefreshScopes = Scopes,      // (who has signed in: the name of the account)
        AuthorizeExtra = [("response_mode", "query"), ("prompt", "select_account")],
        Client = () => [("client_id", ClientId())],
        NameClaims = ["email", "preferred_username", "name"], UserClaims = ["oid", "sub"],
    });

    internal static HttpClient Http { get => Store.Http; set => Store.Http = value; }
    public static Action<string> OpenBrowser { get => Store.OpenBrowser; set => Store.OpenBrowser = value; }      // the system default browser (replaced by the diagnostic)
    public static Action<string>? Notify { get => Store.Notify; set => Store.Notify = value; }                   // progress text for the user ("Sign in in the browser...")
    public static Func<string?>? AskClientId;            // set by MainForm: asks for the application (client) ID (runs on the UI thread)

    internal static string? StoreDir { get => OAuthAccounts.StoreDir; set => OAuthAccounts.StoreDir = value; }      // tests and diagnostics: keeps them away from the real sign-in
    internal static string StoreFolder => OAuthAccounts.StoreFolder;

    // The accounts beside the first one, by name.
    public static List<string> More() => Store.More();
    public static List<string?> All() => Store.All();
    public static string RootName(string? who) => Store.RootName(who);
    // Changes with the account: what was learned about the old one (its drive) does not count any more.
    public static string Id(string? who = null) => Store.Id(who);
    public static bool SignedIn(string? who = null) => Store.SignedIn(who);
    public static string Name(string? who = null) => Store.Name(who);      // "" = not known (yet)
    // The first account was signed in before its name was kept.
    public static void Learn(string? who, string name) => Store.Learn(who, name);
    public static void SignOut(string? who = null) => Store.SignOut(who);

    // A valid access token (refreshed or, when there is no usable refresh token, signed in interactively). Blocks: call it from a pool thread.
    // quiet = never opens a sign-in page.
    public static string GetToken(string? who = null, bool forceRefresh = false, bool quiet = false) => Store.GetToken(who, forceRefresh, quiet);

    // Signs in to a further account and returns its name. `known` gets its token and says whether Twin has that account already, under which name
    // (null = the first one); then nothing is kept. Otherwise it gives a name in case the sign-in service told none.
    public static string? Add(Func<string, (bool Known, string? Who)> known) => Store.Add(known, "OneDrive");

    // Escape while Twin waits for the browser: gives up the sign-in.
    public static bool Waiting => Store.Waiting;
    public static bool CancelSignIn() => Store.CancelSignIn();

    // Application (client) ID of the app registration shipped with Twin. It is public by design (a public client: PKCE, no secret).
    // `Settings.OnlineClientId` overrides it, for a registration of one's own; with neither, Twin asks for one.
    private const string BuiltInClientId = "f8e63399-9e90-42d6-8e03-4c38a7b34b65";

    private static string ClientId()
    {
        var s = OnlineTransport.Config ?? throw new OnlineException("OneDrive is not available");
        if (!Guid.TryParse(s.OnlineClientId, out _) && Guid.TryParse(BuiltInClientId, out _)) return BuiltInClientId;
        if (!Guid.TryParse(s.OnlineClientId, out _))
        {
            var id = AskClientId?.Invoke()?.Trim();
            if (!Guid.TryParse(id, out _)) throw new OnlineException("OneDrive needs the application (client) ID of your own app registration - see the README");
            s.Change(x => x.OnlineClientId = id);
        }
        return s.OnlineClientId!;
    }
}
