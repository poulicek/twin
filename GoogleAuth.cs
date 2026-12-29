using System.Net.Http;

namespace Twin;

// Sign-in for Google Drive: OAuth 2.0 for installed apps, loopback redirect (127.0.0.1). Only accounts.google.com and oauth2.googleapis.com are contacted.
// Google gives no public client ID that Twin could ship: the user makes an OAuth client of type "Desktop app" in a Google Cloud project of their
// own (see README) and Twin keeps its ID and secret in settings.json (for an installed app the secret is not secret, Google asks for it all the same).
// How signing in works and where the accounts are kept is `OAuthAccounts` (google.dat for the first account, google-<id>.dat for each further one).
internal static class GoogleAuth
{
    private const string DriveScope = "https://www.googleapis.com/auth/drive";

    private static readonly OAuthAccounts Store = new(new OAuthProvider
    {
        Service = "Google Drive", SignInService = "Google", FilePrefix = "google", RedirectHost = "127.0.0.1",
        AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth", TokenUrl = "https://oauth2.googleapis.com/token",
        Scopes = DriveScope + " openid email",
        AuthorizeExtra = [("access_type", "offline"), ("prompt", "select_account consent")],
        Client = () => { var (id, secret) = Client(); return [("client_id", id), ("client_secret", secret)]; },
        HintFirst = true,
        NameClaims = ["email"], UserClaims = ["sub"],
        // Google lets the user untick single permissions on its page: without the one for Drive nothing would work, and nothing is kept
        CheckGrant = root =>
        {
            if (root.TryGetProperty("scope", out var granted) && !(granted.GetString() ?? "").Split(' ').Contains(DriveScope))
                throw new OnlineException("Sign-in failed: the permission to see and manage your Google Drive files was not given. Sign in again and tick it");
        },
    }) { OpenBrowser = url => OnlineAuth.OpenBrowser(url) };

    internal static HttpClient Http { get => Store.Http; set => Store.Http = value; }
    public static Action<string> OpenBrowser { get => Store.OpenBrowser; set => Store.OpenBrowser = value; }
    public static Action<string>? Notify { get => Store.Notify; set => Store.Notify = value; }
    public static Func<(string Id, string Secret)?>? AskClient;      // set by MainForm: asks for the client ID and secret (runs on the UI thread)

    // The accounts beside the first one, by name.
    public static List<string> More() => Store.More();
    public static List<string?> All() => Store.All();
    public static string RootName(string? who) => Store.RootName(who);
    // Changes with the account: what was learned about the old one (its folders) does not count any more.
    public static string Id(string? who = null) => Store.Id(who);
    public static bool SignedIn(string? who = null) => Store.SignedIn(who);
    public static string Name(string? who = null) => Store.Name(who);      // the e-mail address; "" = not signed in
    public static void SignOut(string? who = null) => Store.SignOut(who);

    public static bool Waiting => Store.Waiting;
    public static bool CancelSignIn() => Store.CancelSignIn();

    // A valid access token (refreshed or, when there is no usable refresh token, signed in interactively). Blocks: call it from a pool thread.
    // quiet = never opens a sign-in page.
    public static string GetToken(string? who = null, bool forceRefresh = false, bool quiet = false) => Store.GetToken(who, forceRefresh, quiet);

    // Signs in to one more account and returns its name (null = the first one). An account Twin has already is only renewed (Added = false).
    public static (string? Who, bool Added) Add() => Store.AddByUser("Google account");

    private static (string Id, string Secret) Client()
    {
        var s = OnlineTransport.Config ?? throw new OnlineException("Google Drive is not available");
        if (string.IsNullOrWhiteSpace(s.GoogleClientId) || string.IsNullOrWhiteSpace(s.GoogleClientSecret))
        {
            var got = AskClient?.Invoke();
            if (got is not { } c || string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Secret))
                throw new OnlineException("Google Drive needs the client ID and secret of your own OAuth client (type Desktop app) - see the README");
            s.Change(x => { x.GoogleClientId = c.Id.Trim(); x.GoogleClientSecret = c.Secret.Trim(); });
        }
        return (s.GoogleClientId!, s.GoogleClientSecret!);
    }
}
