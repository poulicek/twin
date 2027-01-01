namespace Twin;

// The two places a text is edited in: a file of this PC (also an online-only one of a synced folder: reading it fetches it) and a file of an online
// drive (downloaded to read, uploaded to save). Tests: tests/TextDocumentTests.cs.
internal static class TextStores
{
    public static ITextStore For(string path) => OnlinePath.Is(path) ? new Online(path) : new Local(path);

    // A file of this PC the user has chosen for a text: made, or written over (Windows' dialog has asked).
    public static ITextStore Put(string path, byte[] bytes)
    {
        var store = new Local(path);
        if (File.Exists(path)) store.Write(bytes);
        else { using var f = new FileStream(path, FileMode.CreateNew); f.Write(bytes); }
        return store;
    }

    private static byte[] Beginning(Stream from, int limit)
    {
        var buffer = new byte[64 * 1024];
        var all = new MemoryStream();
        for (int n; all.Length <= limit && (n = from.Read(buffer, 0, (int)Math.Min(buffer.Length, limit + 1 - all.Length))) > 0;) all.Write(buffer, 0, n);
        return all.ToArray();
    }

    private sealed class Local(string path) : ITextStore
    {
        public bool ReadOnly => (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;

        public byte[] Read(int limit)
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Beginning(s, limit);
        }

        // Written beside the file and put in its place, so that a crash leaves the old or the new one. A link is written through instead.
        public void Write(byte[] bytes)
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new FileNotFoundException("The file is gone", path);
            if (info.LinkTarget != null) { File.WriteAllBytes(path, bytes); return; }
            var part = path + ".twin~";
            try { File.WriteAllBytes(part, bytes); File.Replace(part, path, null, ignoreMetadataErrors: true); }
            finally { if (File.Exists(part)) File.Delete(part); }
        }
    }

    // Only with an account that is signed in: editing never opens a sign-in page.
    private sealed class Online(string path) : ITextStore
    {
        private IOnlineService Service => OnlineServices.Require(path);

        public bool ReadOnly => OnlinePath.IsDevice(path);      // (an online folder that may not be written to says so at the first save)

        public byte[] Read(int limit) { using var s = Service.OpenRead(path); return Beginning(s, limit); }

        public void Write(byte[] bytes)
        {
            var folder = TempCopies.Default.NewFolder("edit");
            try
            {
                var local = Path.Combine(folder, "text");
                File.WriteAllBytes(local, bytes);
                Service.Upload(local, OnlinePath.Parent(path), OnlinePath.Leaf(path));
            }
            finally { try { Directory.Delete(folder, true); } catch { } }
        }
    }
}
