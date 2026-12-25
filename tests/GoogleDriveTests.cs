using System.Net;
using System.Net.Http;

namespace Twin.Tests;

// The paths of Google Drive and its client against answers made up here: no network, no account.
[TestClass]
[DoNotParallelize]
public class GoogleDriveTests
{
    private const string Folder = "application/vnd.google-apps.folder", Doc = "application/vnd.google-apps.document", Shortcut = "application/vnd.google-apps.shortcut";

    private sealed class Fake(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage r, CancellationToken c) { string body = ""; if (r.Content != null) { using var s = new StreamReader(r.Content.ReadAsStream(c), System.Text.Encoding.Latin1); body = s.ReadToEnd(); } return answer(r, body); }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) => Task.FromResult(Send(r, c));
    }

    private readonly List<string> _log = new(); private string _account = "";
    private readonly (HttpClient, Func<string?, bool, string>, Func<string?, string>, Settings?, TimeSpan) _real = (OnlineTransport.Http, GoogleDrive.Token, GoogleDrive.Account, OnlineTransport.Config, GoogleDrive.KeepFor);
    [TestInitialize] public void Before() { _account = Guid.NewGuid().ToString(); GoogleDrive.Token = (_, f) => f ? "new" : "old"; GoogleDrive.Account = _ => _account; OnlineTransport.Config = new(); }
    [TestCleanup] public void After() => (OnlineTransport.Http, GoogleDrive.Token, GoogleDrive.Account, OnlineTransport.Config, GoogleDrive.KeepFor) = _real;

    private static HttpResponseMessage Ok(string json, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(json) };
    private static string F(string id, string name, string mime = "text/plain", long size = 0) => $"{{\"id\":\"{id}\",\"name\":\"{name}\",\"mimeType\":\"{mime}\",\"size\":\"{size}\",\"modifiedTime\":\"2024-01-02T03:04:05Z\"}}";
    private static string Page(params string[] files) => "{\"files\":[" + string.Join(",", files) + "]}";

    private void Answers(Func<string, HttpRequestMessage, HttpResponseMessage?> rest) => OnlineTransport.Http = new(new Fake((r, body) =>
    {
        var u = Uri.UnescapeDataString(r.RequestUri!.ToString()); _log.Add($"{r.Method} {u} [{r.Headers.Authorization?.Parameter}] {body}");
        return rest(u, r) ?? Ok(Page());
    }));

    // the root holds the folder "Docs" (d1) and the Google Doc "Plan"; Docs holds a.txt
    private HttpResponseMessage? Tree(string u) =>
        u.Contains("'root' in parents") ? Ok(Page(F("d1", "Docs", Folder), F("p1", "Plan", Doc))) :
        u.Contains("'d1' in parents") ? Ok(Page(F("f1", "a.txt", "text/plain", 5))) : null;

    // ---- the path rules ----------------------------------------------------------------------------------------------
    [TestMethod] public void Typed_text_becomes_a_Google_Drive_path()
    {
        Assert.AreEqual(@"gdrive:\b\c", OnlinePath.Parse("gd:/a/../b/c"));
        Assert.AreEqual(@"gdrive:\", OnlinePath.Parse("GDRIVE:"));
        Assert.AreEqual(@"onedrive:\x", OnlinePath.Parse("od:x"));
        Assert.IsNull(OnlinePath.Parse(@"C:\x"));
    }

    [TestMethod] public void Parents_roots_and_names_stay_in_Google_Drive()
    {
        Assert.AreEqual(@"gdrive:\a", OnlinePath.Parent(@"gdrive:\a\b")); Assert.AreEqual(@"gdrive:\", OnlinePath.Parent(@"gdrive:\a")); Assert.AreEqual("", OnlinePath.Parent(@"gdrive:\"));
        Assert.IsTrue(OnlinePath.IsRoot(@"gdrive:\")); Assert.IsFalse(OnlinePath.IsRoot(@"gdrive:\a"));
        Assert.AreEqual("?a*", OnlinePath.Leaf(@"gdrive:\x\?a*"));      // names that mean something on OneDrive are plain names here
        Assert.AreEqual((null, "a/b"), OnlinePath.Split(@"gdrive:\a\b"));
        Assert.AreEqual(@"gdrive:\", OnlinePath.RootFor(@"gdrive:\a")); Assert.AreEqual(@"onedrive:\", OnlinePath.RootFor(@"onedrive:\a"));
        Assert.AreEqual(@"gdrive:\OneDrive\x", OnlineServices.MigrateOld(@"gdrive:\OneDrive\x"));      // (the first folder of the old OneDrive layout is no business of Drive)
    }

    [TestMethod] public void The_size_of_a_picture_or_video_comes_with_the_listing()
    {
        Answers((u, _) => u.Contains("'d1' in parents") ? Ok("{\"files\":[{\"id\":\"f1\",\"name\":\"a.jpg\",\"mimeType\":\"image/jpeg\",\"size\":\"5\",\"imageMediaMetadata\":{\"width\":4000,\"height\":3000,\"rotation\":1}},{\"id\":\"f2\",\"name\":\"v.mp4\",\"mimeType\":\"video/mp4\",\"size\":\"9\",\"videoMediaMetadata\":{\"width\":1920,\"height\":1080}},{\"id\":\"f3\",\"name\":\"t.txt\",\"mimeType\":\"text/plain\",\"size\":\"1\"}]}") : Tree(u));
        var l = GoogleDrive.Read(@"gdrive:\Docs", null);
        Assert.AreEqual((3000, 4000), (l[0].Width, l[0].Height));      // (turned a quarter)
        Assert.AreEqual((1920, 1080), (l[1].Width, l[1].Height)); Assert.AreEqual(0, l[2].Width);
    }

    [TestMethod] public void A_thumbnail_comes_from_the_address_Drive_names_in_a_larger_size_without_the_token()
    {
        Answers((u, _) => u.Contains("files/f1?fields=thumbnailLink") ? Ok("{\"thumbnailLink\":\"https://lh3.example/pic=s220\"}") : u.Contains("lh3.example/pic=s400") ? Ok("PIC") : Tree(u));
        CollectionAssert.AreEqual("PIC"u8.ToArray(), GoogleDrive.Thumbnail(@"gdrive:\Docs\a.txt"));
        Assert.IsTrue(_log.Single(x => x.Contains("lh3.example")).Contains("[]"));
        Assert.IsNull(GoogleDrive.Thumbnail(@"gdrive:\Docs"));      // a folder has none
        
    }

    [TestMethod] public void A_Drive_folder_is_a_place_of_its_own()
    {
        var l = PaneLocation.Of(@"gdrive:\a\b");
        Assert.AreEqual(LocationKind.Online, l.Kind); Assert.AreEqual(@"gdrive:\", l.Root); Assert.AreEqual(@"gdrive:\a", l.Parent); Assert.IsNull(PaneLocation.ParentOf(@"gdrive:\"));
        Assert.AreEqual("Not available in Google Drive", l.Refusal); Assert.AreEqual("Not available in OneDrive", PaneLocation.Of(@"onedrive:\a").Refusal);
        CollectionAssert.AreEqual(new[] { "Google Drive", "a", "b" }, l.Crumbs().Select(c => c.Label).ToArray());
        Assert.AreEqual("Google Drive", PaneLocation.TitleOf(@"gdrive:\"));
    }

    [TestMethod] public void A_further_account_has_its_own_root_and_a_name_that_is_never_a_folder()
    {
        Assert.AreEqual((@"*b@example.com", "a/c"), OnlinePath.Split(@"gdrive:\*b@example.com\a\c")); Assert.AreEqual(@"gdrive:\*b@example.com", OnlinePath.RootFor(@"gdrive:\*b@example.com\a"));
        Assert.AreEqual(@"gdrive:\*b@example.com\a", OnlinePath.Parent(@"gdrive:\*b@example.com\a\c")); Assert.IsTrue(OnlinePath.IsRoot(@"gdrive:\*b@example.com")); Assert.AreEqual("b@example.com", OnlinePath.Leaf(@"gdrive:\*b@example.com"));
        Assert.AreEqual(@"gdrive:\*b@example.com\x", OnlinePath.Parse("gd:*b@example.com/x")); Assert.AreEqual((null, "*"), OnlinePath.Split(@"gdrive:\*"));
        Assert.AreEqual(new OnlineAccountKey("gdrive:", null), OnlineServices.AccountOf(@"gdrive:\x")); Assert.AreEqual(new OnlineAccountKey("gdrive:", "b@example.com"), OnlineServices.AccountOf(@"gdrive:\*b@example.com\x")); Assert.AreNotEqual(OnlineServices.AccountOf(@"gdrive:\x"), OnlineServices.AccountOf(@"gdrive:\*b@example.com"));
        Answers((u, _) => u.Contains("'root' in parents") ? Ok(Page(F("s1", "*star", Folder))) : null);
        Assert.AreEqual("\uFF0Astar", GoogleDrive.Read(@"gdrive:\", null).Single(e => e.Name.EndsWith("star")).Name);      // a name of Drive cannot look like the mark of an account
    }

    // ---- the client --------------------------------------------------------------------------------------------------
    [TestMethod] public void A_path_is_followed_name_by_name_and_remembered()
    {
        Answers((u, _) => Tree(u));
        var l = GoogleDrive.Read(@"gdrive:\Docs", null);
        Assert.AreEqual("a.txt", string.Join(",", l.Select(e => e.Name))); Assert.AreEqual(5, l[0].Size);
        GoogleDrive.Read(@"gdrive:\Docs", null);
        Assert.AreEqual(1, _log.Count(x => x.Contains("'root' in parents")));      // the root was listed once
        Assert.IsTrue(_log.All(x => x.Contains("[old]")));
        Assert.IsTrue(GoogleDrive.Read(@"gdrive:\", null) is { Count: 3 });      // (and the list of what was shared with the user)
    }

    [TestMethod] public void Files_of_one_name_are_numbered_and_each_is_reached_also_when_the_older_one_is_gone()
    {
        string Made(string id, int day) => F(id, "a.txt").TrimEnd('}') + $",\"createdTime\":\"2024-01-0{day}T00:00:00Z\"}}";
        bool gone = false; GoogleDrive.KeepFor = TimeSpan.Zero;
        Answers((u, _) => u.Contains("'d1' in parents") ? Ok(gone ? Page(Made("young", 2)) : Page(Made("young", 2), Made("old", 1))) :
            u.Contains("files/young?alt=media") ? Ok("YOUNG") : u.Contains("files/old?alt=media") ? Ok("OLD") : Tree(u));
        string Text(string name) { using var s = new StreamReader(GoogleDrive.OpenRead(@"gdrive:\Docs\" + name)); return s.ReadToEnd(); }
        Assert.AreEqual("a (2).txt,a.txt", string.Join(",", GoogleDrive.Read(@"gdrive:\Docs", null).Select(e => e.Name)));
        Assert.AreEqual("OLD", Text("a.txt")); Assert.AreEqual("YOUNG", Text("a (2).txt"));
        OnlineServices.Cloud.Copy(new OnlineItem(@"gdrive:\Docs\a (2).txt", false, default), @"gdrive:\", "a (2).txt", move: true);
        StringAssert.Contains(_log.Last(x => x.StartsWith("PATCH ")), "\"name\":\"a.txt\"");      // the number is Twin's, not the file's name
        gone = true;
        Assert.AreEqual("YOUNG", Text("a (2).txt"));      // (a move of both goes on after the first is deleted)
    }

    [TestMethod] public void A_Google_Doc_is_a_Word_file_and_a_shortcut_shows_what_it_points_to()
    {
        Answers((u, _) => u.Contains("'root' in parents") ? Ok(Page(F("p1", "Plan", Doc), "{\"id\":\"s1\",\"name\":\"Link\",\"mimeType\":\"" + Shortcut + "\",\"shortcutDetails\":{\"targetId\":\"d9\",\"targetMimeType\":\"" + Folder + "\"}}", F("x1", "a/b.txt"))) : null);
        var l = GoogleDrive.Read(@"gdrive:\", null);
        Assert.AreEqual("Shared with me,Plan.docx,Link,a\u2215b.txt", string.Join(",", l.Select(e => e.Name))); Assert.IsTrue(l[2].IsDir); Assert.IsFalse(l[1].IsDir);
    }

    [TestMethod] public void A_file_that_is_not_there_is_not_found()
    {
        Answers((u, _) => Tree(u));
        var ex = Assert.ThrowsExactly<OnlineException>(() => GoogleDrive.Read(@"gdrive:\Nope", null)); Assert.AreEqual(404, ex.Data["status"]);
    }

    [TestMethod] public void A_refused_token_is_renewed_once()
    {
        Answers((u, r) => u.Contains("'root' in parents") && r.Headers.Authorization!.Parameter == "old" ? Ok("", HttpStatusCode.Unauthorized) : null);
        GoogleDrive.Read(@"gdrive:\", null); Assert.IsTrue(_log[^1].Contains("[new]"));
        Answers((u, _) => u.Contains("'root' in parents") ? Ok("", HttpStatusCode.Unauthorized) : null); Assert.ThrowsExactly<OnlineException>(() => GoogleDrive.Read(@"gdrive:\", null));
    }

    // The same rule as OneDrive's, and Drive's own "too many requests" that comes as a 403: asked again later. Another 403 is an answer.
    [TestMethod] public void Busy_servers_are_asked_again_later()
    {
        var wait = OnlineTransport.Wait; var waits = new List<TimeSpan>(); OnlineTransport.Wait = waits.Add;
        try
        {
            int n = 0; Answers((u, _) => !u.Contains("'root' in parents") || ++n > 3 ? null : n == 1 ? Ok("", HttpStatusCode.ServiceUnavailable) : n == 2 ? Ok("", HttpStatusCode.InternalServerError)
                : Ok("{\"error\":{\"code\":403,\"message\":\"User rate limit exceeded.\",\"errors\":[{\"reason\":\"userRateLimitExceeded\"}]}}", HttpStatusCode.Forbidden));
            GoogleDrive.Read(@"gdrive:\", null); Assert.HasCount(3, waits);
            n = 0; waits.Clear(); Answers((u, _) => u.Contains("'root' in parents") && ++n > 0 ? Ok("{\"error\":{\"code\":403,\"message\":\"The user does not have sufficient permissions for this file.\"}}", HttpStatusCode.Forbidden) : null);
            StringAssert.Contains(Assert.ThrowsExactly<OnlineException>(() => GoogleDrive.Read(@"gdrive:\", null)).Message, "sufficient permissions"); Assert.AreEqual(1, n); Assert.IsEmpty(waits);
        }
        finally { OnlineTransport.Wait = wait; }
    }

    [TestMethod] public void Deleting_moves_to_the_trash()
    {
        Answers((u, _) => Tree(u));
        OnlineServices.Of(@"gdrive:\Docs\a.txt").Delete(@"gdrive:\Docs\a.txt");
        Assert.IsTrue(_log.Any(x => x.StartsWith("PATCH ") && x.Contains("/files/f1?") && x.Contains("\"trashed\":true")));
        Assert.IsFalse(_log.Any(x => x.StartsWith("DELETE ")));
    }

    [TestMethod] public void Renaming_a_Google_Doc_keeps_its_ending_out_of_its_name()
    {
        Answers((u, _) => Tree(u));
        OnlineServices.Of(@"gdrive:\Plan.docx").Rename(@"gdrive:\Plan.docx", "Final.docx");
        Assert.IsTrue(_log.Any(x => x.StartsWith("PATCH ") && x.Contains("/files/p1?") && x.Contains("{\"name\":\"Final\"}")));
        Assert.ThrowsExactly<OnlineException>(() => OnlineServices.Of(@"gdrive:\Docs").Rename(@"gdrive:\Docs", "Plan.docx"));      // taken
    }

    [TestMethod] public void A_new_file_never_replaces_one_that_is_there()
    {
        Answers((u, _) => Tree(u));
        var ex = Assert.ThrowsExactly<OnlineException>(() => OnlineServices.Of(@"gdrive:\Docs").CreateFile(@"gdrive:\Docs", "a.txt", [])); Assert.AreEqual(409, ex.Data["status"]);
        OnlineServices.Of(@"gdrive:\Docs").CreateFile(@"gdrive:\Docs", "b.txt", [1, 2]);
        Assert.IsTrue(_log.Any(x => x.StartsWith("POST ") && x.Contains("uploadType=multipart") && x.Contains("\"parents\":[\"d1\"]") && x.Contains("\"name\":\"b.txt\"")));
    }

    [TestMethod] public void A_move_changes_the_parent_and_the_name()
    {
        Answers((u, _) => Tree(u));
        OnlineServices.Cloud.Copy(new OnlineItem(@"gdrive:\Docs\a.txt", false, default), @"gdrive:\", "b.txt", move: true);
        Assert.IsTrue(_log.Any(x => x.StartsWith("PATCH ") && x.Contains("/files/f1?addParents=root&removeParents=d1") && x.Contains("{\"name\":\"b.txt\"}")));
    }

    // The user said yes to replacing b.txt: the old one goes to the trash only once the copy is there, so a failed copy leaves it where it was.
    [TestMethod] public void A_replaced_file_is_trashed_only_after_the_copy_arrived()
    {
        bool fail = true;
        Answers((u, r) => u.Contains("'root' in parents") ? Ok(Page(F("d1", "Docs", Folder), F("o1", "b.txt"))) : u.Contains("/files/f1/copy") ? (fail ? Ok("{\"error\":{\"message\":\"no\"}}", HttpStatusCode.BadRequest) : Ok("{\"id\":\"n1\"}")) : Tree(u));
        var item = new OnlineItem(@"gdrive:\Docs\a.txt", false, default);
        Assert.ThrowsExactly<OnlineException>(() => OnlineServices.Cloud.Copy(item, @"gdrive:\", "b.txt", false));
        Assert.IsFalse(_log.Any(x => x.Contains("\"trashed\":true")));
        fail = false; _log.Clear(); OnlineServices.Cloud.Copy(item, @"gdrive:\", "b.txt", false);
        int copy = _log.FindIndex(x => x.Contains("/files/f1/copy") && x.Contains("\"name\":\"b.txt\"")), trash = _log.FindIndex(x => x.Contains("/files/o1?") && x.Contains("\"trashed\":true"));
        Assert.IsTrue(copy >= 0 && trash > copy);
        _log.Clear(); OnlineServices.Cloud.Copy(new OnlineItem(@"gdrive:\b.txt", false, default), @"gdrive:\", "b.txt", true);      // onto itself: nothing is trashed
        Assert.IsFalse(_log.Any(x => x.Contains("\"trashed\":true")));
    }

    [TestMethod] public void A_copy_of_a_folder_copies_what_is_in_it()
    {
        Answers((u, r) => Tree(u) ?? (r.Method == HttpMethod.Post && u.Contains("/files?fields=id") ? Ok("{\"id\":\"n1\"}") : null));
        OnlineServices.Cloud.Copy(new OnlineItem(@"gdrive:\Docs", true, default), @"gdrive:\", "Docs - Copy", move: false);
        Assert.IsTrue(_log.Any(x => x.StartsWith("POST ") && x.Contains("\"name\":\"Docs - Copy\"") && x.Contains("\"mimeType\":\"" + Folder + "\"")));
        Assert.IsTrue(_log.Any(x => x.StartsWith("POST ") && x.Contains("/files/f1/copy") && x.Contains("\"parents\":[\"n1\"]")));
    }

    [TestMethod] public void A_Google_Doc_is_downloaded_in_its_Office_format()
    {
        var dir = Directory.CreateTempSubdirectory("twin-gd").FullName;
        try
        {
            Answers((u, _) => Tree(u) ?? (u.Contains("/files/p1/export?mimeType=application/vnd.openxmlformats-officedocument.wordprocessingml.document") ? Ok("hello") : null));
            OnlineServices.Cloud.Download(new OnlineItem(@"gdrive:\Plan.docx", false, default), dir, "Plan.docx");
            Assert.AreEqual("hello", File.ReadAllText(Path.Combine(dir, "Plan.docx")));
            Assert.AreEqual(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc).ToLocalTime(), File.GetLastWriteTime(Path.Combine(dir, "Plan.docx")));
            Assert.IsEmpty(Directory.GetFiles(dir, "*.part"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void A_copy_stays_on_Drives_side_within_an_account_and_goes_through_a_temporary_copy_to_another()
    {
        Answers((u, _) => u.Contains("/files/f1?alt=media") ? Ok("hello") : Tree(u));
        var item = new OnlineItem(@"gdrive:\Docs\a.txt", false, default);
        OnlineServices.Cloud.Copy(item, @"gdrive:\", "b.txt", false);
        Assert.IsTrue(_log.Any(x => x.StartsWith("POST ") && x.Contains("/files/f1/copy"))); Assert.IsFalse(_log.Any(x => x.Contains("alt=media")));

        _log.Clear();
        OnlineServices.Cloud.Copy(item, @"gdrive:\*b@example.com\Docs", "b.txt", true);      // another account: nothing is shared
        Assert.IsFalse(_log.Any(x => x.Contains("/copy"))); Assert.IsTrue(_log.Any(x => x.StartsWith("GET ") && x.Contains("/files/f1?alt=media")));
        Assert.IsTrue(_log.Any(x => x.StartsWith("POST ") && x.Contains("uploadType=multipart") && x.Contains("\"name\":\"b.txt\"")));
        Assert.IsTrue(_log.Any(x => x.StartsWith("PATCH ") && x.Contains("/files/f1") && x.Contains("\"trashed\":true")));      // a move: the original is trashed after the copy arrived
    }

    [TestMethod] public void A_file_shared_by_somebody_else_carries_the_internet_mark()
    {
        var dir = Directory.CreateTempSubdirectory("twin-gmark").FullName;
        try
        {
            Answers((u, _) => u.Contains("sharedWithMe=true") ? Ok(Page(F("s1", "s.txt"))) : u.Contains("/files/s1?alt=media") || u.Contains("/files/f1?alt=media") ? Ok("x") : Tree(u));
            OnlineServices.Cloud.Download(new OnlineItem(@"gdrive:\Shared with me\s.txt", false, default), dir, "s.txt");
            OnlineServices.Cloud.Download(new OnlineItem(@"gdrive:\Docs\a.txt", false, default), dir, "a.txt");
            StringAssert.Contains(File.ReadAllText(Path.Combine(dir, "s.txt") + ":Zone.Identifier"), "ZoneId=3"); Assert.IsFalse(File.Exists(Path.Combine(dir, "a.txt") + ":Zone.Identifier"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void A_large_file_goes_up_in_pieces_without_the_token()
    {
        var dir = Directory.CreateTempSubdirectory("twin-gdup").FullName;
        try
        {
            var f = Path.Combine(dir, "big.bin"); File.WriteAllBytes(f, new byte[25 << 20]); long got = 0;
            Answers((u, r) =>
            {
                if (r.Method == HttpMethod.Post && u.Contains("uploadType=resumable")) { var s = Ok("{}"); s.Headers.Location = new Uri("https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&upload_id=X"); return s; }
                if (!u.Contains("upload_id=X")) return Tree(u);
                got += r.Content!.Headers.ContentLength ?? 0; return Ok("{}", got < 25 << 20 ? (HttpStatusCode)308 : HttpStatusCode.OK);
            });
            OnlineServices.Cloud.Upload(f, @"gdrive:\Docs", "big.bin");
            var up = _log.Where(x => x.Contains("upload_id=X")).ToList(); Assert.HasCount(4, up); Assert.IsTrue(up.All(x => x.Contains("[]"))); Assert.AreEqual(25 << 20, got);
            Assert.IsTrue(_log.Any(x => x.StartsWith("POST ") && x.Contains("\"name\":\"big.bin\"") && x.Contains("\"parents\":[\"d1\"]")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void An_upload_over_a_file_replaces_its_contents()
    {
        var dir = Directory.CreateTempSubdirectory("twin-gdup").FullName;
        try
        {
            var f = Path.Combine(dir, "a.txt"); File.WriteAllText(f, "new");
            Answers((u, _) => Tree(u));
            OnlineServices.Cloud.Upload(f, @"gdrive:\Docs", "a.txt");
            Assert.IsTrue(_log.Any(x => x.StartsWith("PATCH ") && x.Contains("/upload/drive/v3/files/f1?uploadType=media") && x.EndsWith("new")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void Search_hits_come_with_their_folder_below_the_place_searched()
    {
        Answers((u, _) =>
            u.Contains("fullText contains 'x'") ? Ok("{\"files\":[" + F("h1", "x1.txt").TrimEnd('}') + ",\"parents\":[\"d2\"]}," + F("h2", "x2.txt").TrimEnd('}') + ",\"parents\":[\"zz\"]}]}") :
            u.Contains("/files/d2?") ? Ok("{\"id\":\"d2\",\"name\":\"Sub\",\"mimeType\":\"" + Folder + "\",\"parents\":[\"d1\"]}") :
            u.Contains("/files/zz?") ? Ok("{\"id\":\"zz\",\"name\":\"Other\",\"mimeType\":\"" + Folder + "\"}") : Tree(u));
        var hits = OnlineServices.Of(@"gdrive:\Docs").Search(@"gdrive:\Docs", "x").ToList();
        Assert.AreEqual("x1.txt", string.Join(",", hits.Select(h => h.Name))); Assert.AreEqual("Sub", hits[0].Folder);
    }

    [TestMethod] public void A_hit_of_a_name_that_is_there_twice_leads_to_the_one_found()
    {
        string Made(string id, string name, int day, string mime = "text/plain") => F(id, name, mime).TrimEnd('}') + $",\"createdTime\":\"2024-01-0{day}T00:00:00Z\"}}";
        string Hit(string file, string parent) => file.TrimEnd('}') + $",\"parents\":[\"{parent}\"]}}";
        Answers((u, _) =>
            u.Contains("fullText contains 'x'") ? Ok(Page(Hit(Made("young", "scan.pdf", 2), "d1"), Hit(Made("in", "x.txt", 1), "p2"))) :      // only the newer file, and one inside the newer folder
            u.Contains("/files/p2?") ? Ok("{\"id\":\"p2\",\"name\":\"Photos\",\"mimeType\":\"" + Folder + "\",\"parents\":[\"d1\"]}") :
            u.Contains("'d1' in parents") ? Ok(Page(Made("old", "scan.pdf", 1), Made("young", "scan.pdf", 2), Made("p1", "Photos", 1, Folder), Made("p2", "Photos", 2, Folder))) : Tree(u));
        var hits = OnlineServices.Of(@"gdrive:\Docs").Search(@"gdrive:\Docs", "x").ToList();
        Assert.AreEqual(@"scan (2).pdf|,x.txt|Photos (2)", string.Join(",", hits.Select(h => h.Name + "|" + h.Folder)));
    }

    [TestMethod] public void A_sign_in_without_the_Drive_permission_is_dropped()
    {
        Answers((u, _) => Ok("{\"error\":{\"code\":403,\"message\":\"Request had insufficient authentication scopes.\",\"errors\":[{\"reason\":\"insufficientPermissions\"}]}}", HttpStatusCode.Forbidden));
        var ex = Assert.ThrowsExactly<OnlineException>(() => GoogleDrive.Read(@"gdrive:\", null)); StringAssert.Contains(ex.Message, "tick");
    }

    [TestMethod] public void What_was_shared_with_the_user_is_a_folder_of_the_root()
    {
        Answers((u, _) => u.Contains("sharedWithMe=true") ? Ok(Page(F("s1", "Team", Folder))) : u.Contains("'s1' in parents") ? Ok(Page(F("t1", "plan.txt"))) : null);
        Assert.AreEqual("Team", string.Join(",", GoogleDrive.Read(@"gdrive:\Shared with me", null).Select(e => e.Name)));
        Assert.AreEqual("plan.txt", string.Join(",", GoogleDrive.Read(@"gdrive:\Shared with me\Team", null).Select(e => e.Name)));
        Assert.ThrowsExactly<OnlineException>(() => OnlineServices.Of(@"gdrive:\Shared with me").CreateFolder(@"gdrive:\Shared with me", "x"));      // nothing is put into the list itself
        OnlineServices.Of(@"gdrive:\Shared with me\Team").CreateFolder(@"gdrive:\Shared with me\Team", "x");      // a shared folder is a real one
        Assert.IsTrue(_log.Any(x => x.StartsWith("POST ") && x.Contains("\"parents\":[\"s1\"]")));
    }

    [TestMethod] public void A_link_to_a_folder_gives_its_id()
    {
        Assert.AreEqual("1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro", OnlinePath.GoogleLinkId("https://drive.google.com/drive/folders/1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro"));
        Assert.AreEqual("1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro", OnlinePath.GoogleLinkId("https://drive.google.com/drive/u/0/folders/1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro?usp=sharing"));
        Assert.AreEqual("1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro", OnlinePath.GoogleLinkId("https://drive.google.com/open?id=1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro"));
        Assert.IsNull(OnlinePath.GoogleLinkId("https://evil.example/drive.google.com/drive/folders/1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro"));
        Assert.IsNull(OnlinePath.GoogleLinkId("http://drive.google.com/drive/folders/1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro")); Assert.IsNull(OnlinePath.GoogleLinkId("https://drive.google.com/"));
        Assert.IsTrue(OnlinePath.IsLink("https://drive.google.com/drive/folders/1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro")); Assert.IsTrue(OnlinePath.IsLink("https://1drv.ms/f/s!Abc"));
    }

    [TestMethod] public void A_folder_opened_from_a_link_is_an_entry_of_Opened_by_link()
    {
        const string link = "https://drive.google.com/drive/folders/1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro?usp=sharing";
        Answers((u, _) => u.Contains("/files/1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro?") ? Ok("{\"id\":\"1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro\",\"name\":\"Team: photos\",\"mimeType\":\"" + Folder + "\"}") : u.Contains("'1rFR-ZSTw_zbUPTNAf9YW-mL71EtwVnro' in parents") ? Ok(Page(F("t1", "a.jpg"))) : null);
        Assert.IsFalse(GoogleDrive.Read(@"gdrive:\", null).Any(e => e.Name == "Opened by link"));
        var path = GoogleDrive.MountFromLink(link);
        Assert.AreEqual(@"gdrive:\Opened by link\Team photos", path); Assert.AreEqual(path, GoogleDrive.MountFromLink(link)); Assert.HasCount(1, OnlineTransport.Config!.GoogleLinks);
        Assert.AreEqual("a.jpg", string.Join(",", GoogleDrive.Read(path, null).Select(e => e.Name)));
        Assert.IsTrue(GoogleDrive.Read(@"gdrive:\", null).Any(e => e.Name == "Opened by link"));
        Assert.ThrowsExactly<OnlineException>(() => OnlineServices.Of(path).Rename(path, "x"));
        OnlineServices.Of(path).Delete(path); Assert.IsEmpty(OnlineTransport.Config.GoogleLinks);      // only the link is forgotten
        Assert.IsFalse(_log.Any(x => x.StartsWith("PATCH ")));
    }

    // Two windows: a folder opened from a link in one is known in the other at once, a forgotten one is forgotten there too, and a second link of the same name gets a name of its own.
    [TestMethod] public void A_folder_opened_from_a_link_in_another_window_is_known_here()
    {
        var dir = Directory.CreateTempSubdirectory("twin-gset").FullName;
        try
        {
            var file = Path.Combine(dir, "settings.json"); var a = Settings.Load(file); var b = Settings.Load(file);
            Answers((u, _) => u.Contains("/files/LINKLINKLINK1?") ? Ok(F("LINKLINKLINK1", "Trip", Folder)) : u.Contains("/files/LINKLINKLINK2?") ? Ok(F("LINKLINKLINK2", "Trip", Folder)) : null);
            OnlineTransport.Config = a; var one = GoogleDrive.MountFromLink("https://drive.google.com/drive/folders/LINKLINKLINK1");
            b.Refresh(); Assert.AreEqual("LINKLINKLINK1", b.GoogleLinks.Single().Id);
            OnlineTransport.Config = b; var two = GoogleDrive.MountFromLink("https://drive.google.com/drive/folders/LINKLINKLINK2");
            Assert.AreEqual(@"gdrive:\Opened by link\Trip", one); Assert.AreEqual(@"gdrive:\Opened by link\Trip (2)", two);
            a.Refresh(); CollectionAssert.AreEqual(new[] { "LINKLINKLINK1", "LINKLINKLINK2" }, a.GoogleLinks.Select(l => l.Id).ToArray());
            OnlineServices.Of(one).Delete(one); a.Refresh(); Assert.AreEqual("LINKLINKLINK2", a.GoogleLinks.Single().Id); Assert.AreEqual("LINKLINKLINK2", Settings.Load(file).GoogleLinks.Single().Id);
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void The_token_goes_only_to_Google()
    {
        Answers((_, _) => null);
        Assert.IsFalse(_log.Any());
        GoogleDrive.Read(@"gdrive:\", null);
        Assert.IsTrue(_log.All(x => x.Contains("https://www.googleapis.com/")));
    }

    // Two windows: this one renews the token of the first account while the other one signs in to a second account. The late answer must not bring the
    // first one back, and no sign-in page is opened: the other window's account is renewed instead.
    [TestMethod] public void A_renewed_token_of_the_former_account_is_thrown_away()
    {
        var dir = Directory.CreateTempSubdirectory("twin-gauth").FullName; var http = GoogleAuth.Http; var browser = GoogleAuth.OpenBrowser; var asked = new List<string>(); bool opened = false;
        void Store(string token, string account) { File.WriteAllBytes(dir + "\\google.dat", System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(token + "\n" + account), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)); File.SetLastWriteTimeUtc(dir + "\\google.dat", DateTime.UtcNow.AddMinutes(asked.Count - 10)); }
        OnlineAuth.StoreDir = dir; OnlineTransport.Config = new Settings { GoogleClientId = "id", GoogleClientSecret = "secret" };
        try
        {
            Store("rA", "A"); GoogleAuth.OpenBrowser = _ => { opened = true; throw new InvalidOperationException("no browser here"); };
            GoogleAuth.Http = new HttpClient(new Fake((_, body) => { bool first = body.Contains("rA"); asked.Add(first ? "A" : "B"); if (first) Store("rB", "B"); return Ok("{\"access_token\":\"" + (first ? "aA" : "aB") + "\",\"expires_in\":3600}"); }));
            Assert.AreEqual("aB", GoogleAuth.GetToken()); Assert.AreEqual("B", GoogleAuth.Id()); CollectionAssert.AreEqual(new[] { "A", "B" }, asked); Assert.IsFalse(opened);
        }
        finally { GoogleAuth.SignOut(); OnlineAuth.StoreDir = AllTests.NoSignIn; GoogleAuth.Http = http; GoogleAuth.OpenBrowser = browser; Directory.Delete(dir, true); }
    }

    // Two accounts from the first page of the sign-in to the files: the browser, Google's sign-in service and Drive are played here.
    [TestMethod] public void Several_accounts_each_with_its_own_sign_in()
    {
        var dir = Directory.CreateTempSubdirectory("twin-gtwo").FullName; var http = GoogleAuth.Http; var browser = GoogleAuth.OpenBrowser; string user = "b", page = ""; using var web = new HttpClient();
        static string B64(string s) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        OnlineAuth.StoreDir = dir; GoogleDrive.Token = (w, f) => GoogleAuth.GetToken(w, f); GoogleDrive.Account = w => GoogleAuth.Id(w);
        OnlineTransport.Config = new Settings { GoogleClientId = "id", GoogleClientSecret = "secret" };
        try
        {
            GoogleAuth.OpenBrowser = url => { page = Uri.UnescapeDataString(url); var q = System.Text.RegularExpressions.Regex.Match(url, "redirect_uri=([^&]+).*&state=([^&]+)"); _ = web.GetAsync(Uri.UnescapeDataString(q.Groups[1].Value) + "?code=" + user + "&state=" + q.Groups[2].Value); };
            GoogleAuth.Http = new HttpClient(new Fake((_, body) => { var who = System.Text.RegularExpressions.Regex.Match(body, "(?:&code=|refresh_token=r-)(\\w)").Groups[1].Value; return Ok($"{{\"access_token\":\"t-{who}\",\"expires_in\":3600,\"refresh_token\":\"r-{who}\",\"id_token\":\"x.{B64($"{{\"email\":\"{who}@example.com\",\"sub\":\"user-{who}\"}}")}.x\"}}"); }));
            Answers((u, r) =>
            {
                var who = r.Headers.Authorization!.Parameter![2..];
                if (u.Contains("/files/LINKLINKLINK?")) return who == "a" ? Ok("{}", HttpStatusCode.NotFound) : Ok(F("LINKLINKLINK", "Trip", Folder));
                return u.Contains("'root' in parents") ? Ok(Page(F("x", "x", Folder))) : u.Contains("'x' in parents") ? Ok(Page(F("f", "f-" + who + ".txt"))) : null;
            });
            // the first account, from a version that knew its name but not the id of the user
            File.WriteAllBytes(dir + "\\google.dat", System.Security.Cryptography.ProtectedData.Protect("r-a\nA\na@example.com"u8.ToArray(), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            Assert.AreEqual("Google Drive", GoogleDrive.RootName(null)); Assert.IsFalse(OnlineServices.Of(@"gdrive:\*b@example.com\x").KnownMount(@"gdrive:\*b@example.com\x"));

            Assert.AreEqual((@"gdrive:\*b@example.com", true), GoogleDrive.AddAccount()); StringAssert.Contains(page, "openid"); Assert.HasCount(2, Directory.GetFiles(dir));
            CollectionAssert.AreEqual(new[] { null, "b@example.com" }, GoogleDrive.SignedIn()); Assert.AreEqual("a@example.com", GoogleDrive.RootName(null)); Assert.IsTrue(OnlineServices.Of(@"gdrive:\*B@example.com\x").Ready(@"gdrive:\*B@example.com\x"));
            Assert.AreEqual("f-b.txt", GoogleDrive.Read(@"gdrive:\*b@example.com\x", null).Single().Name);      // each path is read with its own account, and remembered apart
            Assert.AreEqual("f-a.txt", GoogleDrive.Read(@"gdrive:\x", null).Single().Name);

            Assert.AreEqual((@"gdrive:\*b@example.com", false), GoogleDrive.AddAccount()); user = "a"; Assert.AreEqual((@"gdrive:\", false), GoogleDrive.AddAccount()); Assert.HasCount(2, Directory.GetFiles(dir));
            Assert.AreEqual(@"gdrive:\*b@example.com\Opened by link\Trip", GoogleDrive.MountFromLink("https://drive.google.com/drive/folders/LINKLINKLINK", null)); Assert.AreEqual("b@example.com", OnlineTransport.Config.GoogleLinks.Single().Account);      // shared with the second account only
            Assert.IsFalse(GoogleDrive.Read(@"gdrive:\", null).Any(e => e.Name == "Opened by link")); Assert.IsTrue(GoogleDrive.Read(@"gdrive:\*b@example.com", null).Any(e => e.Name == "Opened by link"));

            // its sign-in has run out, and the user picks another account in the browser: it stays what it is
            var real = GoogleAuth.Http; GoogleAuth.Http = new HttpClient(new Fake((r, body) => body.Contains("grant_type=refresh_token") ? Ok("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest) : Ok($"{{\"access_token\":\"t-c\",\"expires_in\":3600,\"refresh_token\":\"r-c\",\"id_token\":\"x.{B64("{\"email\":\"c@example.com\",\"sub\":\"user-c\"}")}.x\"}}")));
            StringAssert.Contains(Assert.ThrowsExactly<OnlineException>(() => GoogleAuth.GetToken("b@example.com", true)).Message, "b@example.com"); StringAssert.Contains(page, "login_hint=b%40example.com".Replace("%40", "@")); Assert.AreEqual("b@example.com", GoogleAuth.More().Single()); GoogleAuth.Http = real; Assert.AreEqual("t-b", GoogleAuth.GetToken("b@example.com", true));

            // what the menus show, and signing out of exactly that one; the first place is then free for the next account
            CollectionAssert.AreEqual(new[] { "Google Drive – a@example.com", "Google Drive – b@example.com" }, OnlineServices.All[1].Accounts().Select(x => x.Label).ToArray()); Assert.AreEqual("b@example.com", OnlineServices.SignedAccount(@"gdrive:\*b@example.com\y")!.Name);
            OnlineServices.SignedAccount(@"gdrive:\x")!.SignOut(); Assert.AreEqual("Google Drive – b@example.com", OnlineServices.All[1].Accounts().Single().Label); user = "b"; Assert.AreEqual((@"gdrive:\*b@example.com", false), GoogleDrive.AddAccount()); user = "a"; Assert.AreEqual((@"gdrive:\", true), GoogleDrive.AddAccount()); Assert.AreEqual("Google Drive – a@example.com", OnlineServices.SignedAccount(@"gdrive:\x")!.Label); Assert.HasCount(2, Directory.GetFiles(dir));

            GoogleAuth.SignOut("b@example.com"); Assert.IsFalse(OnlineServices.Of(@"gdrive:\*b@example.com").KnownMount(@"gdrive:\*b@example.com")); Assert.HasCount(1, Directory.GetFiles(dir)); Assert.IsTrue(GoogleAuth.SignedIn()); Assert.ThrowsExactly<OnlineException>(() => GoogleDrive.Read(@"gdrive:\*b@example.com", null));
        }
        finally { OnlineAuth.StoreDir = AllTests.NoSignIn; GoogleAuth.Http = http; GoogleAuth.OpenBrowser = browser; Directory.Delete(dir, true); }
    }
}
