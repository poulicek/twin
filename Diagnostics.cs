namespace Twin;

// Command-line checks that run one part of Twin without its window and write the result to a file (the --shot family, which renders the
// window itself, is in MainForm).
internal static class Diagnostics
{
    // True when the arguments asked for a check (Twin then exits).
    public static bool Run(string[] args)
    {
        if (args.Length == 2 && args[0] == "--masktest") { var en = new Entry { Name = "holiday photo.JPG", Stem = "holiday photo", Ext = "JPG", Time = new DateTime(2026, 3, 5, 14, 7, 9) }; var dn = new Entry { Name = "Docs", Stem = "Docs", IsDir = true, Time = DateTime.Now }; File.WriteAllLines(args[1], new[] { "[Name].[E]", "[F] - [C:3] - [Name:U].[E:L]", "[D] [T] [Name:T]", "x [live] [C:2:10]" }.SelectMany(m => new[] { RenameMask.Expand(m, en, @"C:\pics", 4), RenameMask.Expand(m, dn, @"C:\pics", 0) })); return true; }
        if (args.Length == 2 && args[0] == "--updatetest")      // diagnostic: one manual update check, result into <out>
        {
            var up = new Updater(false); var res = new List<string>(); up.Result += res.Add;
            up.CheckAsync(manual: true).GetAwaiter().GetResult(); File.WriteAllLines(args[1], res); return true;
        }
        if (args.Length == 2 && args[0] == "--onlinetest")      // diagnostic: path syntax of the online OneDrive, no network
        {
            var l = new List<string>();
            foreach (var t in new[] { "onedrive:", "OneDrive:\\", "od:/Docs//x", "onedrive:\\OneDrive\\a\\..\\b", "onedrive:\\OneDrive\\x\\y", "onedrive:\\?Photos", "onedrive:\\?Photos\\Trip\\a.jpg", "C:\\Windows" })
            {
                var p = OnlinePath.Parse(t);
                l.Add($"{t} -> {p ?? "null"}" + (p == null ? "" : $" | parent={OnlinePath.Parent(p)} | leaf={OnlinePath.Leaf(p)} | split={OnlinePath.Split(p)}"));
            }
            foreach (var u in new[] { "https://1drv.ms/f/s!Abc", "https://onedrive.live.com/?id=1", "https://evil.example/1drv.ms", "http://1drv.ms/x", "C:\\x" }) l.Add($"{u} link={OnlinePath.IsLink(u)}");
            OnlineTransport.Config = new Settings { OnlineMounts = { new OnlineMount { Name = "Photos" } } };
            foreach (var o in new[] { "onedrive:\\OneDrive\\Docs", "onedrive:\\Photos\\Trip", "onedrive:\\OneDrive", "onedrive:\\", "C:\\x" }) l.Add($"migrate {o} -> {OnlineServices.MigrateOld(o)}");
            File.WriteAllLines(args[1], l); return true;
        }
        if (args.Length == 3 && args[0] == "--onlinedrag")      // diagnostic: drops fake OneDrive items (virtual files) on the shell target of <folder>; result in <out>
        {
            var fake = new Dictionary<string, List<Entry>>
            {
                ["onedrive:\\Docs"] = new() { new Entry { Name = "a.txt", Stem = "a", Ext = "txt", Size = 5, Time = DateTime.Now }, new Entry { Name = "sub", Stem = "sub", IsDir = true, Time = DateTime.Now } },
                ["onedrive:\\Docs\\sub"] = new() { new Entry { Name = "b.txt", Stem = "b", Ext = "txt", Size = 3_000_000, Time = DateTime.Now } },
            };
            OnlineData.ListDir = p => fake[p];
            OnlineData.Open = p => new System.IO.Compression.DeflateStream(new MemoryStream(Packed(p.EndsWith("b.txt") ? 3_000_000 : 5)), System.IO.Compression.CompressionMode.Decompress);      // like a connection: no length, no seeking
            static byte[] Packed(int n) { var m = new MemoryStream(); using (var z = new System.IO.Compression.DeflateStream(m, System.IO.Compression.CompressionLevel.Fastest)) z.Write(System.Text.Encoding.ASCII.GetBytes(new string('x', n))); return m.ToArray(); }
            var data = new OnlineData(new List<OnlineData.Src> { new("onedrive:\\Docs\\a.txt", false, DateTime.Now, 5), new("onedrive:\\Docs", true, DateTime.Now, -1) });
            var ptr = System.Runtime.InteropServices.Marshal.GetComInterfaceForObject<OnlineData, System.Runtime.InteropServices.ComTypes.IDataObject>(data);
            Application.OleRequired();
            var res = new List<string>(); var target = ShellDrag.FolderTarget(IntPtr.Zero, args[1]);
            if (target == null) res.Add("no shell target");
            else
            {
                uint e = 7; var ok = target.DragEnter(ptr, 0, 0, ref e); res.Add($"enter hr={ok} effect={e}");
                e = 1; ok = target.Drop(ptr, 0, 0, ref e); res.Add($"drop hr={ok} effect={e}");
            }
            res.AddRange(Directory.Exists(args[1]) ? Directory.GetFileSystemEntries(args[1], "*", SearchOption.AllDirectories).Select(f => "created " + f + (File.Exists(f) ? " " + new FileInfo(f).Length : "")) : new[] { "no folder" });
            File.WriteAllLines(args[2], res); return true;
        }
        if (args.Length == 3 && args[0] == "--onlinesearch")      // diagnostic: OneDrive search below Documents; args: names|content query. Needs an existing sign-in.
        {
            OnlineTransport.Config = new Settings(); var hits = new List<string>(); var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (!OnlineAuth.SignedIn()) throw new Exception("not signed in (this diagnostic never opens a sign-in)");
                var search = Search.Start(new SearchQuery("onedrive:\\Documents", args[2], Content: args[1] == "content"), true); var found = new List<Entry>();
                while (search.Running) { Thread.Sleep(50); search.Take(found); }
                hits.AddRange(found.Select(search.Query.PathOf)); if (search.Error != null) hits.Add("ERROR " + search.Error);
            }
            catch (Exception e) { hits.Add("ERROR " + e.Message); }
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "twin-onlinesearch.txt"), $"{sw.ElapsedMilliseconds} ms\r\n" + string.Join("\r\n", hits)); return true;
        }
        if (args.Length == 2 && args[0] == "--authtest")      // diagnostic: a pending sign-in must not block SignedIn, and Esc (CancelSignIn) must end it
        {
            var log = new List<string>(); OnlineAuth.StoreDir = Path.Combine(Path.GetTempPath(), "twin-authtest"); OnlineTransport.Config = new Settings(); OnlineAuth.OpenBrowser = u => log.Add("browser asked to open " + u.Length + " chars");
            string? res = null; var t = new Thread(() => { try { OnlineAuth.GetToken(); res = "token"; } catch (Exception ex) { res = ex.Message; } }); t.Start();
            var sw = System.Diagnostics.Stopwatch.StartNew(); long worst = 0;
            while (sw.ElapsedMilliseconds < 3000) { var a = sw.ElapsedMilliseconds; _ = OnlineAuth.SignedIn(); worst = Math.Max(worst, sw.ElapsedMilliseconds - a); Thread.Sleep(50); }
            string? res2 = null; var t2 = new Thread(() => { try { OnlineAuth.GetToken(); res2 = "token"; } catch (Exception ex) { res2 = ex.Message; } }); t2.Start();      // a retry while the first waits
            Thread.Sleep(500); log.Add("opened browser " + log.Count(l => l.StartsWith("browser")) + "x");
            log.Add("waiting=" + OnlineAuth.Waiting + " slowest SignedIn=" + worst + " ms"); log.Add("cancel=" + OnlineAuth.CancelSignIn());
            bool ended = t.Join(5000) & t2.Join(5000); log.Add("ended=" + ended + " result=" + res + " retry=" + res2 + " waiting=" + OnlineAuth.Waiting);
            File.WriteAllLines(args[1], log); return true;
        }
        if (args.Length == 2 && args[0] == "--newtypes") { File.WriteAllLines(args[1], ShellNew.Items().Select(t => $"{t.Desc}|.{t.Ext}|tpl={t.Template}|data={t.Data?.Length}|icon={t.Icon != null}")); return true; }
        if (args.Length == 3 && args[0] == "--ziptest")      // diagnostic: compress <path> and list the entries into <out>
        {
            try { var z = ZipOps.Compress(new[] { args[1] }); using var za = System.IO.Compression.ZipFile.OpenRead(z); File.WriteAllText(args[2], z + "\n" + string.Join("\n", za.Entries.Select(e => e.FullName))); }
            catch (Exception ex) { File.WriteAllText(args[2], ex.ToString()); }
            return true;
        }
        if (args.Length == 3 && args[0] == "--sharetest")
        {
            var f = new Form { Width = 300, Height = 200 }; f.Show(); Application.DoEvents();
            bool a = ShellMenu.InvokeByName(f.Handle, new[] { args[1] }, new[] { "Share" });
            bool b = Native.Share(f.Handle, new[] { args[1] });
            File.WriteAllText(args[2], $"menu={a}\ndtm={b} err={Native.LastShareError}\n"); return true;
        }
        if (args.Length == 3 && args[0] == "--menudump")      // diagnostic: list the shell menu of a path and whether a Share command is found
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("share found: " + ShellMenu.InvokeByName(IntPtr.Zero, new[] { args[1] }, new[] { "Share", "Sd\u00edlet" }, sb, true));
            File.WriteAllText(args[2], sb.ToString()); return true;
        }
        if (args.Length == 2 && args[0] == "--locationtest")      // diagnostic: what Twin makes of a path (kind, folder above, root, breadcrumbs, title); no network
        {
            File.WriteAllLines(args[1], new[] { "", "C:\\", "C:\\Windows", "C:\\Windows\\Fonts\\", "\\\\srv\\share\\x", "C:\\no.zip\\x", "onedrive:\\", "onedrive:\\Docs", "onedrive:\\Docs\\x", "onedrive:\\?Photos", "onedrive:\\?Photos\\Trip" }
                .Select(PaneLocation.Of).Select(l => $"{l.Path} | {l.Kind} | parent={l.Parent ?? "none"} | root={l.Root ?? "none"} | {string.Join(" > ", l.Crumbs().Select(c => $"{c.Label} ({c.Path})"))} | {PaneLocation.TitleOf(l.Path)} | {l.Refusal}"));
            return true;
        }
        return false;
    }
}
