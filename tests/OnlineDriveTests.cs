using System.Net;
using System.Net.Http;

namespace Twin.Tests;

// The OneDrive client against answers made up here: no network, no account.
[TestClass]
[DoNotParallelize]
public class OnlineDriveTests
{
    private sealed class Fake(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage r, CancellationToken c) { string body = ""; if (r.Content != null) { using var s = new StreamReader(r.Content.ReadAsStream(c), System.Text.Encoding.Latin1); body = s.ReadToEnd(); } return answer(r, body); }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) => Task.FromResult(Send(r, c));
    }

    private readonly List<string> _log = new(); private readonly List<TimeSpan> _waits = new(); private string _account = "", _sent = "";
    private readonly (HttpClient, Func<string?, bool, string>, Func<string?, string>, Action<TimeSpan>, Settings?) _real = (OnlineTransport.Http, OnlineDrive.Token, OnlineDrive.Account, OnlineTransport.Wait, OnlineTransport.Config);
    [TestInitialize] public void Before() { _account = Guid.NewGuid().ToString(); OnlineDrive.Token = (_, f) => f ? "new" : "old"; OnlineDrive.Account = _ => _account; OnlineTransport.Wait = _waits.Add; OnlineTransport.Config = new(); }
    [TestCleanup] public void After() => (OnlineTransport.Http, OnlineDrive.Token, OnlineDrive.Account, OnlineTransport.Wait, OnlineTransport.Config) = _real;

    private static HttpResponseMessage Ok(string json, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(json) };
    private void Answers(Func<string, HttpRequestMessage, HttpResponseMessage?> rest) => OnlineTransport.Http = new(new Fake((r, body) =>
    {
        _sent = body; var u = Uri.UnescapeDataString(r.RequestUri!.ToString()); _log.Add($"{r.Method} {u} [{r.Headers.Authorization?.Parameter}] {body.Length}");
        return rest(u, r) ?? (u.Contains("/me/drive?") ? Ok($"{{\"id\":\"D-{_account}\"}}") : u.Contains("/me/drive/root") ? Ok("{\"id\":\"R\"}") : Ok("{\"value\":[]}"));
    }));

    [TestMethod] public void Contents_read_as_a_stream_end_with_an_error_when_the_connection_ends_early()
    {
        Answers((u, _) => u.Contains("/content") ? new HttpResponseMessage(HttpStatusCode.OK) { Content = Body("abc", said: 10) } : null);
        using var s = OnlineDrive.OpenRead(@"onedrive:\a.txt");
        Assert.AreEqual(10, s.Length);
        var e = Assert.ThrowsExactly<OnlineException>(() => s.CopyTo(Stream.Null)); Assert.IsTrue(e.Offline);
    }

    private static HttpContent Body(string text, long said) { var c = new StreamContent(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(text))); c.Headers.ContentLength = said; return c; }

    [TestMethod] public void Saving_an_edited_text_replaces_the_file_under_its_own_name()
    {
        Answers((u, r) => r.Method == HttpMethod.Put ? Ok("{}") : null);
        var local = Path.GetTempFileName(); File.WriteAllText(local, "text");
        try { OnlineDrive.Cloud.Upload(local, @"onedrive:\x", "a.txt"); }
        finally { File.Delete(local); }
        var put = _log.Single(l => l.StartsWith("PUT"));
        StringAssert.Contains(put, "/x/a.txt:/content ["); StringAssert.EndsWith(put, " 4");
    }

    [TestMethod] public void A_new_file_never_replaces_one_that_is_there()
    {
        Answers((u, r) => r.Method == HttpMethod.Put ? u.Contains("a.txt:/content?@microsoft.graph.conflictBehavior=fail") ? Ok("{\"error\":{\"code\":\"nameAlreadyExists\",\"message\":\"taken\"}}", HttpStatusCode.Conflict) : Ok("{}") : null);
        Assert.ThrowsExactly<OnlineException>(() => OnlineDrive.CreateFile(@"onedrive:\x", "a.txt", []));
        OnlineDrive.CreateFile(@"onedrive:\x", "b.txt", []);
    }

    [TestMethod] public void The_date_of_creation_is_the_files_own_and_can_be_set()
    {
        Answers((u, r) =>
        {
            if (r.Method == HttpMethod.Patch) return Ok("{}");
            return u.Contains("/children") ? Ok("{\"value\":[{\"name\":\"a.md\",\"createdDateTime\":\"2026-05-01T10:00:00Z\",\"fileSystemInfo\":{\"createdDateTime\":\"2020-02-03T10:00:00Z\"}},{\"name\":\"b.md\",\"createdDateTime\":\"2026-05-01T10:00:00Z\"}]}") : null;
        });
        var made = OnlineDrive.Read(@"onedrive:\x", null).Select(e => e.Created.ToUniversalTime().Year).ToList();
        CollectionAssert.AreEqual(new[] { 2020, 2026 }, made);
        OnlineDrive.SetCreated(@"onedrive:\x\a.md", new DateTime(2021, 3, 4, 5, 6, 7, DateTimeKind.Utc), new DateTime(2026, 7, 8, 9, 10, 11, DateTimeKind.Utc));
        Assert.AreEqual("{\"fileSystemInfo\":{\"createdDateTime\":\"2021-03-04T05:06:07Z\",\"lastModifiedDateTime\":\"2026-07-08T09:10:11Z\"}}", _sent);
        StringAssert.Contains(_log.Single(l => l.StartsWith("PATCH")), "/x/a.md");
    }

    [TestMethod] public void A_sharing_link_opens_as_a_mount_that_a_second_link_reuses()
    {
        Answers((u, _) => u.Contains("/shares/") ? Ok("{\"id\":\"I\",\"name\":\"Trip\",\"folder\":{},\"parentReference\":{\"driveId\":\"Other\"}}") : null);
        var service = OnlineServices.ForLink("https://1drv.ms/f/x")!;
        Assert.AreEqual(@"onedrive:\?Trip", service.OpenLink("https://1drv.ms/f/x", @"C:\x")); Assert.AreEqual(@"onedrive:\?Trip", service.OpenLink("https://1drv.ms/f/y", @"onedrive:\a"));
        Assert.HasCount(1, OnlineTransport.Config!.OnlineMounts);
    }

    // Two windows: a link that another window has kept (a saved place is in it) holds its name; another folder of that name gets a name of its own.
    [TestMethod] public void A_link_kept_by_another_window_keeps_its_name()
    {
        var dir = Directory.CreateTempSubdirectory("twin-oset").FullName;
        try
        {
            var file = Path.Combine(dir, "settings.json"); var a = Settings.Load(file); var b = Settings.Load(file);
            Answers((u, _) => u.Contains("/shares/") ? Ok("{\"id\":\"" + (u.Contains(B64("https://1drv.ms/f/one")) ? "I1" : "I2") + "\",\"name\":\"Trip\",\"folder\":{},\"parentReference\":{\"driveId\":\"Other\"}}") : null);
            OnlineTransport.Config = a; var one = OnlineDrive.OpenLinkAsPlace("https://1drv.ms/f/one", null); new SavedPlaces(a).Add(one + @"\x", null);
            OnlineTransport.Config = b; var two = OnlineDrive.OpenLinkAsPlace("https://1drv.ms/f/two", null); new SavedPlaces(b).Add(two + @"\y", null);
            Assert.AreEqual(@"onedrive:\?Trip", one); Assert.AreEqual(@"onedrive:\?Trip (2)", two);
            var now = Settings.Load(file); Assert.AreEqual("I1", now.OnlineMounts.Single(m => m.Name == "Trip").ItemId); Assert.AreEqual("I2", now.OnlineMounts.Single(m => m.Name == "Trip (2)").ItemId);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static string B64(string s) => "u!" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [TestMethod] public void A_folder_is_read_page_by_page()
    {
        Answers((u, _) => u.Contains("page2") ? Ok("{\"value\":[{\"name\":\"b.txt\",\"size\":5}]}") : u.Contains("/children") ? Ok("{\"value\":[{\"name\":\"a\",\"folder\":{}}],\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/page2\"}") : null);
        var l = OnlineDrive.Read(@"onedrive:\x", null); Assert.AreEqual("a,b.txt", string.Join(",", l.Select(e => e.Name))); Assert.IsTrue(l[0].IsDir); Assert.AreEqual(5, l[1].Size);
    }

    [TestMethod] public void The_size_of_a_picture_or_video_comes_with_the_listing()
    {
        Answers((u, _) => u.Contains("/children") ? Ok("{\"value\":[{\"name\":\"a.jpg\",\"size\":5,\"image\":{\"width\":4000,\"height\":3000}},{\"name\":\"v.mp4\",\"size\":9,\"video\":{\"width\":1920,\"height\":1080}},{\"name\":\"t.txt\",\"size\":1}]}") : null);
        var l = OnlineDrive.Read(@"onedrive:\x", null);
        Assert.AreEqual((4000, 3000), (l[0].Width, l[0].Height)); Assert.AreEqual((1920, 1080), (l[1].Width, l[1].Height)); Assert.AreEqual(0, l[2].Width);      // (none said: 0 = not known)
        StringAssert.Contains(_log.First(x => x.Contains("/children")), "image,video");
    }

    [TestMethod] public void A_thumbnail_is_fetched_from_the_address_Graph_names_without_the_token()
    {
        Answers((u, _) => u.Contains("/thumbnails/0/medium") ? Ok("{\"url\":\"https://thumbs.example/t.jpg\"}") : u.Contains("thumbs.example") ? Ok("PIC") : null);
        CollectionAssert.AreEqual("PIC"u8.ToArray(), OnlineDrive.Thumbnail(@"onedrive:\x\a.jpg"));
        Assert.IsTrue(_log.Single(x => x.Contains("thumbs.example")).Contains("[]")); Assert.IsTrue(_log.Single(x => x.Contains("/thumbnails/")).Contains("[old]"));
        Answers((u, _) => u.Contains("/thumbnails/") ? Ok("{\"error\":{\"message\":\"none\"}}", HttpStatusCode.NotFound) : null);
        Assert.IsNull(OnlineDrive.Thumbnail(@"onedrive:\x\a.jpg"));      // a file without a picture is no failure
    }

    [TestMethod] public void Another_account_means_another_drive()
    {
        Answers((_, _) => null); OnlineDrive.Read(@"onedrive:\", null); OnlineDrive.Read(@"onedrive:\", null); var first = _account;
        Assert.AreEqual(1, _log.Count(x => x.Contains("/me/drive?")));
        _account = Guid.NewGuid().ToString(); _log.Clear(); OnlineDrive.Read(@"onedrive:\", null);
        Assert.IsTrue(_log[^1].Contains("D-" + _account)); Assert.IsFalse(_log.Any(x => x.Contains(first)));
    }

    [TestMethod] public void Busy_servers_are_asked_again_later()
    {
        int n = 0; Answers((u, _) => { if (!u.Contains("/children") || ++n > 2) return null; var r = Ok("", HttpStatusCode.TooManyRequests); if (n == 1) r.Headers.Add("Retry-After", "7"); return r; });
        OnlineDrive.Read(@"onedrive:\", null); CollectionAssert.AreEqual(new[] { 7.0, 4.0 }, _waits.Select(w => w.TotalSeconds).ToArray());
    }

    // The same rule as Google Drive's: 429, 500, 502, 503, 504 are asked again; a refusal (403) is an answer.
    [TestMethod] public void Server_errors_are_asked_again_and_a_refusal_is_not()
    {
        int n = 0; Answers((u, _) => !u.Contains("/children") || ++n > 2 ? null : Ok("", n == 1 ? HttpStatusCode.InternalServerError : HttpStatusCode.BadGateway));
        OnlineDrive.Read(@"onedrive:\", null); Assert.HasCount(2, _waits);
        n = 0; _waits.Clear(); Answers((u, _) => u.Contains("/children") && ++n > 0 ? Ok("{\"error\":{\"code\":\"accessDenied\",\"message\":\"rateLimitExceeded\"}}", HttpStatusCode.Forbidden) : null);
        StringAssert.Contains(Assert.ThrowsExactly<OnlineException>(() => OnlineDrive.Read(@"onedrive:\", null)).Message, "denied"); Assert.AreEqual(1, n); Assert.IsEmpty(_waits);
    }

    [TestMethod] public void A_refused_token_is_renewed_once()
    {
        Answers((u, r) => u.Contains("/children") && r.Headers.Authorization!.Parameter == "old" ? Ok("", HttpStatusCode.Unauthorized) : null); OnlineDrive.Read(@"onedrive:\", null); Assert.IsTrue(_log[^1].Contains("[new]"));
        Answers((u, _) => u.Contains("/children") ? Ok("", HttpStatusCode.Unauthorized) : null); Assert.ThrowsExactly<OnlineException>(() => OnlineDrive.Read(@"onedrive:\", null));
    }

    [TestMethod] public void A_large_file_goes_up_in_pieces_without_the_token()
    {
        var dir = Directory.CreateTempSubdirectory("twin-up").FullName;
        try
        {
            var f = Path.Combine(dir, "big.bin"); File.WriteAllBytes(f, new byte[25 << 20]); long got = 0;
            Answers((u, r) => { if (u.Contains("createUploadSession")) return Ok("{\"uploadUrl\":\"https://upload.example/x\"}"); if (!u.Contains("upload.example")) return null; got += r.Content!.Headers.ContentLength ?? 0; return Ok("{}", got < 25 << 20 ? HttpStatusCode.Accepted : HttpStatusCode.Created); });
            OnlineServices.Cloud.Upload(f, @"onedrive:\x", "big.bin");
            var up = _log.Where(x => x.Contains("upload.example")).ToList(); Assert.HasCount(3, up); Assert.IsTrue(up.All(x => x.Contains("[]"))); Assert.AreEqual(25 << 20, got);
        }
        finally { Directory.Delete(dir, true); }
    }

    // Two windows: this one renews the token of the first account while the other one signs in to a second account. The late answer must not bring the first one back.
    [TestMethod] public void A_renewed_token_of_the_former_account_is_thrown_away()
    {
        var dir = Directory.CreateTempSubdirectory("twin-auth").FullName; var http = OnlineAuth.Http; var asked = new List<string>();
        void Store(string token, string account) { File.WriteAllBytes(dir + "\\online.dat", System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(token + "\n" + account), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)); File.SetLastWriteTimeUtc(dir + "\\online.dat", DateTime.UtcNow.AddMinutes(asked.Count - 10)); }
        OnlineAuth.StoreDir = dir;
        try
        {
            Store("rA", "A");
            OnlineAuth.Http = new HttpClient(new Fake((_, body) => { bool first = body.Contains("rA"); asked.Add(first ? "A" : "B"); if (first) Store("rB", "B"); return Ok("{\"access_token\":\"" + (first ? "aA" : "aB") + "\",\"expires_in\":3600,\"refresh_token\":\"" + (first ? "rA2" : "rB2") + "\"}"); }));
            Assert.AreEqual("aB", OnlineAuth.GetToken()); Assert.AreEqual("B", OnlineAuth.Id()); CollectionAssert.AreEqual(new[] { "A", "B" }, asked);
        }
        finally { OnlineAuth.SignOut(); OnlineAuth.StoreDir = AllTests.NoSignIn; OnlineAuth.Http = http; Directory.Delete(dir, true); }
    }

    [TestMethod] public void A_sign_in_service_that_answers_with_an_error_page_is_no_connection()
    {
        var dir = Directory.CreateTempSubdirectory("twin-page").FullName; var http = OnlineAuth.Http;
        File.WriteAllBytes(dir + "\\online.dat", System.Security.Cryptography.ProtectedData.Protect("r\nA"u8.ToArray(), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
        OnlineAuth.StoreDir = dir;
        try
        {
            OnlineAuth.Http = new HttpClient(new Fake((_, _) => new(HttpStatusCode.BadGateway) { Content = new StringContent("<html>Bad gateway</html>") }));
            Assert.IsTrue(Assert.ThrowsExactly<OnlineException>(() => OnlineAuth.GetToken()).Offline);
        }
        finally { OnlineAuth.SignOut(); OnlineAuth.StoreDir = AllTests.NoSignIn; OnlineAuth.Http = http; Directory.Delete(dir, true); }
    }

    [TestMethod] public void A_dragged_file_keeps_its_date()
    {
        var dir = Directory.CreateTempSubdirectory("twin-down").FullName;
        try
        {
            Answers((u, _) => u.Contains("/content") ? Ok("x") : u.Contains("lastModified") ? Ok("{\"lastModifiedDateTime\":\"2020-05-06T07:08:09Z\"}") : null);
            OnlineServices.Cloud.Download(new OnlineItem(@"onedrive:\a.txt", false, default), dir, "a.txt"); Assert.AreEqual(new DateTime(2020, 5, 6, 7, 8, 9), File.GetLastWriteTimeUtc(dir + "\\a.txt"));
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class Slow(int chunks, int wait) : Stream      // brings some data, then pauses before each further piece
    {
        private int _n;
        public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken c = default) { if (_n >= chunks) await Task.Delay(wait, c); _n++; b.Span[..1000].Fill(1); return 1000; }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException(); public override void Flush() { } public override long Seek(long offset, SeekOrigin origin) => 0; public override void SetLength(long value) { } public override void Write(byte[] buffer, int offset, int count) { }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => 0; public override long Position { get; set; }
    }
    private sealed class StopLater(int ms) : IWorkProgress { private readonly System.Diagnostics.Stopwatch _t = System.Diagnostics.Stopwatch.StartNew(); public int Told; public bool Cancelled => _t.ElapsedMilliseconds > ms; public void Report(long done, long total) => Told++; }

    [TestMethod] public void A_download_can_be_stopped_and_one_that_is_silent_ends()
    {
        var dir = Directory.CreateTempSubdirectory("twin-slow").FullName; var silence = OnlineTransport.Silence;
        try
        {
            Answers((u, _) => u.Contains("/content") ? new(HttpStatusCode.OK) { Content = new StreamContent(new Slow(20, 60_000)) } : null);
            var items = new[] { "a", "b" }.Select(n => new OnlineItem(@"onedrive:\" + n, false, DateTime.Now)); var clock = System.Diagnostics.Stopwatch.StartNew();
            var stop = new StopLater(400); var r = Transfer.Plan(items, dir, true).Run(true, null, stop); Assert.IsTrue(r.Cancelled); Assert.HasCount(2, r.Left); Assert.AreEqual(0, r.Done); Assert.IsEmpty(Directory.GetFiles(dir)); Assert.IsTrue(stop.Told > 5); Assert.IsFalse(_log.Any(x => x.StartsWith("DELETE")));
            Assert.IsTrue(r.Failed.All(f => f.Problem == "Cancelled"));
            OnlineTransport.Silence = TimeSpan.FromMilliseconds(500); r = Transfer.Plan(items, dir, true).Run(true); Assert.IsFalse(r.Cancelled); Assert.HasCount(2, r.Left); StringAssert.Contains(r.Failed[0].Problem, "lost"); Assert.IsEmpty(Directory.GetFiles(dir)); Assert.IsTrue(clock.ElapsedMilliseconds < 8000);
        }
        finally { OnlineTransport.Silence = silence; Directory.Delete(dir, true); }
    }

    [TestMethod] public void A_download_that_ends_early_is_not_a_file()
    {
        var dir = Directory.CreateTempSubdirectory("twin-short").FullName;
        try
        {
            Answers((u, _) => { if (!u.Contains("/content")) return null; var c = new StreamContent(new MemoryStream(new byte[500])); c.Headers.ContentLength = 900; return new(HttpStatusCode.OK) { Content = c }; });
            var r = Transfer.Plan(new[] { new OnlineItem(@"onedrive:\a", false, DateTime.Now) }, dir, true).Run(true); Assert.HasCount(1, r.Failed); Assert.IsEmpty(Directory.GetFiles(dir)); Assert.IsFalse(_log.Any(x => x.StartsWith("DELETE")));
        }
        finally { Directory.Delete(dir, true); }
    }

    // Two accounts from the first page of the sign-in to the files: the browser, the sign-in service and OneDrive are played here.
    [TestMethod] public void Several_accounts_each_with_its_own_sign_in()
    {
        var dir = Directory.CreateTempSubdirectory("twin-two").FullName; var http = OnlineAuth.Http; var browser = OnlineAuth.OpenBrowser; string user = "b", page = ""; using var web = new HttpClient();
        static string B64(string s) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        OnlineAuth.StoreDir = dir; OnlineDrive.Token = (w, f) => OnlineAuth.GetToken(w, f); OnlineDrive.Account = w => OnlineAuth.Id(w);
        try
        {
            OnlineAuth.OpenBrowser = url => { page = Uri.UnescapeDataString(url); var q = System.Text.RegularExpressions.Regex.Match(url, "redirect_uri=([^&]+).*&state=([^&]+)"); _ = web.GetAsync(Uri.UnescapeDataString(q.Groups[1].Value) + "?code=" + user + "&state=" + q.Groups[2].Value); };
            OnlineAuth.Http = new HttpClient(new Fake((_, body) => { var who = System.Text.RegularExpressions.Regex.Match(body, "(?:&code=|refresh_token=r-)(\\w)").Groups[1].Value; return Ok($"{{\"access_token\":\"t-{who}\",\"expires_in\":3600,\"refresh_token\":\"r-{who}\",\"id_token\":\"x.{B64($"{{\"email\":\"{who}@example.com\",\"oid\":\"user-{who}\"}}")}.x\"}}"); }));
            OnlineTransport.Http = new(new Fake((r, _) =>
            {
                var u = Uri.UnescapeDataString(r.RequestUri!.ToString()); var who = r.Headers.Authorization!.Parameter![2..]; _log.Add(who + " " + u);
                if (u.Contains("/shares/")) return who == "a" ? Ok("{}", HttpStatusCode.Forbidden) : Ok("{\"id\":\"I\",\"name\":\"Trip\",\"folder\":{},\"parentReference\":{\"driveId\":\"Other\"}}");
                return u.Contains("/me/drive?") ? Ok($"{{\"id\":\"D-{who}\",\"owner\":{{\"user\":{{\"displayName\":\"Person {who}\"}}}}}}") : u.Contains("/me/drive/root") ? Ok("{\"id\":\"R\"}") : u.Contains("next") ? Ok("{\"value\":[]}") : Ok("{\"value\":[],\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/next\"}");
            }));
            // the first account, from a version that knew no names
            File.WriteAllBytes(dir + "\\online.dat", System.Security.Cryptography.ProtectedData.Protect("r-a\nA"u8.ToArray(), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            Assert.AreEqual(OnlinePath.Title, OnlineDrive.RootName(null)); Assert.IsFalse(OnlineDrive.KnownMount(@"onedrive:\*b@example.com\x"));

            Assert.AreEqual((@"onedrive:\*b@example.com", true), OnlineDrive.AddAccount()); StringAssert.Contains(page, "openid"); Assert.HasCount(2, Directory.GetFiles(dir));
            CollectionAssert.AreEqual(new[] { null, "b@example.com" }, OnlineDrive.SignedIn()); Assert.AreEqual("Person a", OnlineDrive.RootName(null)); Assert.IsTrue(OnlineDrive.Ready(@"onedrive:\*B@example.com\x"));
            _log.Clear(); OnlineDrive.Read(@"onedrive:\*b@example.com\x", null); Assert.IsTrue(_log.Any(x => x.Contains("drives/D-b/")) && _log.All(x => x.StartsWith("b "))); Assert.IsTrue(_log[^1].Contains("next"));
            _log.Clear(); OnlineDrive.Read(@"onedrive:\x", null); Assert.IsTrue(_log.Any(x => x.Contains("drives/D-a/")) && _log.All(x => x.StartsWith("a ")));

            Assert.AreEqual((@"onedrive:\*b@example.com", false), OnlineDrive.AddAccount()); user = "a"; Assert.AreEqual((@"onedrive:\", false), OnlineDrive.AddAccount()); Assert.HasCount(2, Directory.GetFiles(dir));
            var link = OnlineDrive.MountFromLink("https://1drv.ms/f/x"); Assert.AreEqual("b@example.com", link.Account); OnlineDrive.AddMount(link); Assert.AreEqual("b@example.com", OnlineDrive.AccountOf(@"onedrive:\?Trip\y"));

            // its sign-in has run out, and the user picks another account in the browser: it stays what it is
            var real = OnlineAuth.Http; OnlineAuth.Http = new HttpClient(new Fake((r, body) => body.Contains("grant_type=refresh_token") ? Ok("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest) : Ok($"{{\"access_token\":\"t-c\",\"expires_in\":3600,\"refresh_token\":\"r-c\",\"id_token\":\"x.{B64("{\"email\":\"c@example.com\",\"oid\":\"user-c\"}")}.x\"}}")));
            StringAssert.Contains(Assert.ThrowsExactly<OnlineException>(() => OnlineAuth.GetToken("b@example.com", true)).Message, "b@example.com"); StringAssert.Contains(page, "login_hint=b@example.com"); Assert.AreEqual("b@example.com", OnlineAuth.More().Single()); OnlineAuth.Http = real; Assert.AreEqual("t-b", OnlineAuth.GetToken("b@example.com", true));

            // what the menus show, and signing out of exactly that one; the first place is then free for the next account
            CollectionAssert.AreEqual(new[] { "OneDrive – Person a", "OneDrive – b@example.com" }, OnlineServices.All[0].Accounts().Select(x => x.Label).ToArray()); Assert.AreEqual("b@example.com", OnlineServices.SignedAccount(@"onedrive:\?Trip\y")!.Name); Assert.IsNull(OnlineServices.SignedAccount(@"C:\x"));
            OnlineServices.SignedAccount(@"onedrive:\x")!.SignOut(); Assert.AreEqual("OneDrive – b@example.com", OnlineServices.All[0].Accounts().Single().Label); user = "b"; Assert.AreEqual((@"onedrive:\*b@example.com", false), OnlineDrive.AddAccount()); user = "a"; Assert.AreEqual((@"onedrive:\", true), OnlineDrive.AddAccount()); Assert.AreEqual("OneDrive – a@example.com", OnlineServices.SignedAccount(@"onedrive:\x")!.Label); Assert.HasCount(2, Directory.GetFiles(dir));

            OnlineAuth.SignOut("b@example.com"); Assert.IsFalse(OnlineDrive.KnownMount(@"onedrive:\*b@example.com")); Assert.HasCount(1, Directory.GetFiles(dir)); Assert.IsTrue(OnlineAuth.SignedIn()); Assert.ThrowsExactly<OnlineException>(() => OnlineDrive.Read(@"onedrive:\*b@example.com", null)); Assert.IsNull(OnlineDrive.AccountOf(@"onedrive:\?Trip\y"));
        }
        finally { OnlineAuth.StoreDir = AllTests.NoSignIn; OnlineAuth.Http = http; OnlineAuth.OpenBrowser = browser; Directory.Delete(dir, true); }
    }

    [TestMethod] public void The_drive_of_another_account_is_a_root_of_its_own()
    {
        const string root = @"onedrive:\*b@example.com"; Assert.IsTrue(OnlinePath.IsRoot(root)); Assert.IsNull(PaneLocation.ParentOf(root)); Assert.AreEqual(root, PaneLocation.ParentOf(root + @"\a")); Assert.AreEqual(root, PaneLocation.Of(root + @"\a\b").Root);
        Assert.AreEqual("b@example.com|a", string.Join("|", PaneLocation.Of(root + @"\a").Crumbs().Select(c => c.Label))); Assert.AreEqual("b@example.com", PaneLocation.TitleOf(root)); Assert.AreEqual(root + @"\a", OnlinePath.Parse("od:/*b@example.com/a")); Assert.AreEqual("b@example.com › a", OnlineDrive.DisplayName(root + @"\a"));
    }
}

// No test may see (or change) the sign-in of whoever runs the tests.
[TestClass]
public static class AllTests
{
    public static string NoSignIn = "";
    [AssemblyInitialize] public static void Before(TestContext context)
    {
        OnlineAuth.StoreDir = NoSignIn = Directory.CreateTempSubdirectory("twin-nobody").FullName;
        // Tests beside each other hold every thread the pool starts with, and what they wait for in the background would get one only a second later.
        ThreadPool.GetMinThreads(out _, out int io); ThreadPool.SetMinThreads(64, io);
    }
    [AssemblyCleanup] public static void After() => Directory.Delete(NoSignIn, true);
}
