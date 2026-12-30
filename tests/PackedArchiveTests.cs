using System.IO.Compression;

namespace Twin.Tests;

// 7z and RAR: read through Windows' libarchive, never changed. The RAR samples (and the encrypted 7z) are libarchive's own test files
// (github.com/libarchive/libarchive, BSD licence): there is nothing on Windows that writes them.
[TestClass]
public class PackedArchiveTests
{
    private string _dir = "";
    [TestInitialize] public void Before() => _dir = Directory.CreateTempSubdirectory("twin-packed").FullName;
    [TestCleanup] public void After() => Directory.Delete(_dir, true);

    private sealed class StopAt(long at) : IWorkProgress { public long Done; public bool Cancelled => Done >= at; public void Report(long done, long total) => Done = done; }

    private string Sample(string name, byte[] data) { var p = Path.Combine(_dir, name); File.WriteAllBytes(p, data); return p; }
    private static byte[] Noise(int seed, int size) { var b = new byte[size]; new Random(seed).NextBytes(b); return b; }

    // a solid 7z made by Windows' tar.exe
    private static byte[] SevenZip(params (string Name, byte[] Data)[] files)
    {
        var dir = Directory.CreateTempSubdirectory("twin-packed").FullName;
        try
        {
            var from = Directory.CreateDirectory(Path.Combine(dir, "from")).FullName;
            foreach (var (n, d) in files) { var p = Path.Combine(from, n); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, d); }
            var to = Path.Combine(dir, "a.7z");
            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe")) { WorkingDirectory = from };
            foreach (var a in new[] { "--format", "7zip", "-cf", to }.Concat(files.Select(f => f.Name.Split('/')[0]).Distinct())) start.ArgumentList.Add(a);
            using var tar = System.Diagnostics.Process.Start(start)!; tar.WaitForExit();
            Assert.AreEqual(0, tar.ExitCode);
            return File.ReadAllBytes(to);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static readonly byte[] A = Noise(1, 300_000), B = Noise(2, 500_000), C = Noise(3, 200_000);
    private static readonly Lazy<byte[]> Packed = new(() => SevenZip(("a.bin", A), ("docs/b.bin", B), ("docs/deep/c.bin", C)));
    private string Three() => Sample("a.7z", Packed.Value);      // (packed once; a copy for each test)

    [TestMethod] public void Lists_a_folder_of_the_archive()
    {
        var z = Three();
        CollectionAssert.AreEquivalent(new[] { "a.bin", "docs" }, ZipOps.Read(z, "", null).Select(e => e.Name).ToList());
        CollectionAssert.AreEquivalent(new[] { "b.bin", "deep" }, ZipOps.Read(z, "docs", null).Select(e => e.Name).ToList());
        Assert.AreEqual('d', ZipOps.Kind(z, "docs")); Assert.AreEqual('f', ZipOps.Kind(z, "docs/b.bin")); Assert.AreEqual('-', ZipOps.Kind(z, "x"));
        Assert.AreEqual("docs/b.bin", ZipPath.Split(z + @"\docs\b.bin")!.Value.Inner);
    }

    [TestMethod] public void Extracts_in_any_order_of_asking()
    {
        var z = Three(); var to = Path.Combine(_dir, "to");
        var answers = ZipOps.Extract(z, new[] { ("docs", true, to, "docs"), ("a.bin", false, to, "a.bin"), ("gone", false, to, "gone") });
        CollectionAssert.AreEqual(new[] { null, null, "No longer in the archive" }, answers);
        CollectionAssert.AreEqual(A, File.ReadAllBytes(Path.Combine(to, "a.bin")));
        CollectionAssert.AreEqual(B, File.ReadAllBytes(Path.Combine(to, "docs", "b.bin")));
        CollectionAssert.AreEqual(C, File.ReadAllBytes(Path.Combine(to, "docs", "deep", "c.bin")));
    }

    [TestMethod] public void Opens_one_file_from_the_middle()
    {
        var copy = ZipOps.CopyToOpen(Three(), "docs/b.bin");
        CollectionAssert.AreEqual(B, File.ReadAllBytes(copy));
    }

    [TestMethod] public void A_stopped_extraction_leaves_no_half_file()
    {
        var z = Three(); var to = Path.Combine(_dir, "to");
        var answers = ZipOps.Extract(z, new[] { ("docs/deep/c.bin", false, to, "c.bin") }, new StopAt(1));
        Assert.AreEqual("Cancelled", answers[0]);
        Assert.AreEqual(0, Directory.GetFiles(to).Length);
    }

    [TestMethod] public void A_damaged_archive_is_an_error_not_a_file()
    {
        var z = Three(); var bytes = File.ReadAllBytes(z);
        for (int i = 2000; i < 2100; i++) bytes[i] ^= 0x55;
        File.WriteAllBytes(z, bytes);
        var to = Path.Combine(_dir, "to");
        var answers = ZipOps.Extract(z, new[] { ("a.bin", false, to, "a.bin") });
        Assert.IsNotNull(answers[0]);
        Assert.AreEqual(0, Directory.GetFiles(to).Length);
    }

    [TestMethod] public void Reads_a_solid_rar()
    {
        var z = Sample("s.rar", Solid);
        var names = ZipOps.Read(z, "", null).Select(e => e.Name).ToList();
        Assert.AreEqual(7, names.Count);
        var to = Path.Combine(_dir, "to");
        var answers = ZipOps.Extract(z, names.AsEnumerable().Reverse().Select(n => (n, false, to, n)).ToList());
        Assert.IsTrue(answers.All(a => a == null), string.Join("; ", answers));
        Assert.AreEqual(1200, new FileInfo(Path.Combine(to, "test.bin")).Length);
    }

    [TestMethod] public void Reads_names_in_a_rar() =>
        CollectionAssert.Contains(ZipOps.Read(Sample("u.rar", Unicode), "", null).Select(e => e.Name).ToList(), "👋🌎.txt");

    [TestMethod] public void Says_that_passwords_are_not_supported()
    {
        var z = Sample("e.rar", Encrypted); var to = Path.Combine(_dir, "to");
        var answers = ZipOps.Extract(z, new[] { ("a.txt", false, to, "a.txt"), ("b.txt", false, to, "b.txt") });
        CollectionAssert.AreEqual(new[] { null, LibArchive.NoPassword }, answers);
        var hidden = Assert.ThrowsExactly<InvalidDataException>(() => ZipOps.Read(Sample("h.7z", HiddenNames), "", null));
        Assert.AreEqual(LibArchive.NoPassword, hidden.Message);
    }

    [TestMethod] public void Is_never_changed()
    {
        var z = Three(); var before = File.ReadAllBytes(z);
        Assert.AreEqual(ArchiveFormats.ReadOnlyText, Assert.ThrowsExactly<IOException>(() => ZipOps.Delete(z, new[] { ("a.bin", false) })).Message);
        Assert.ThrowsExactly<IOException>(() => ZipOps.Add(z, new[] { (Sample("n", C), "n", false) }));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(z));
    }

    private static readonly byte[] Solid = Convert.FromBase64String(
        "UmFyIRoHAQAJ78hvCwEFBwQGAQGAgIAA5TdjDCYCAwunAwSwCaSDAs1wynyAHQEIdGVzdC5iaW4KAxOLV6xb+BitHs01owEodlVWQfRgWNsMfHGMGDHxxiyyxjGWTGDBZZZZDHxsssmMYskJ8ZCSST" +
        "4yEhJJJISfOSSSEISSQhCSSQkkhCEvfnvmvfNaSlc5nqnT7me2XOjL3N9v7m97810a5zfXrl+/zvlq1rVa6df3Oct+a8/ebrdvo3u5W9/4ZoAEABANSlwHzz9fn7/b6fP4/D3+72+z1en0efzeXyeL" +
        "w9/vdzt9rs9jr9XqdLo8/nc3mcvlcnkcbicLg8Dfb3ebvdbncbfbbTZ7LYa/XazVanUafTaXSaLQ6DPZzN5nMV2Xy2VylVU1GTyOPx2MpqWko8XicRhsLhJ+enZybmpnAX+/Xy9Xm73a6XO5XG3222" +
        "SCoUa+yogW3hbbde0swbc8IjZlzQJhCQzSUcGW0JJtLIxSrP0XCT1Vq/flrHkjIlJW4pW4FLyRYKTKilCp7qVbKlo7wWxli397LoX0vHLl9ZgpSZKgmiq5stXOFxZ0vBPE9nywNAVZQltcOXWoi/GK" +
        "LB0ZZ2kLh0peumKYxpZqnLj5AvlkioagtbUl3aoparLP1hdOtKTriMzcbuknAgMLgQEEgCCkgwLGshN+wB0BCXRlc3QxLmJpbgoDE2dfrFsaWp4QRmJ+aABABADVGzBJC0+9ne/6RJBbxBbbr2oJg2" +
        "54RGzLmgTAEhmko4MtoSTaWRjG/BHxpLn6A2kojZlzQJfCQzSUcGW0JJtLIxjegj40lz1AbSURsy5oEvBIZpKODLaEk2lkYpTvhdljrlxu+Wuxb3V2EX64vXy4r3i4o3X/rjPwrqeSBCcCAwuYAASA" +
        "IKSDAsuvZvHAHQEJdGVzdDIuYmluCgMTel+sWy1UcxdGCRVoAEAEANbPj+/xgYzU/lO+I/x/M/Bo7yzjJwIDC6kABIAgpIMC2SOxn8AdAQl0ZXN0My5iaW4KAxN+X6xb0D0AA0Y6JmgAQAQA4TPj+s" +
        "If382Nq2gcSCNYAcSCNYAcSCNYAb5TviP8fzPwGKwj+ScCAwuYAASAIKSDAtQ+xBDAHQEJdGVzdDQuYmluCgMTgV+sW6EmHRJFChVoAEAEAOCz4/ojAxmx/Kd8R/j+Z+Dn4U6XJwIDC64ABIAgpIMC" +
        "8lXRucAdAQl0ZXN0NS5iaW4KAxNcZ6xbG9RFEEQ1K2gAQAQA4DPj+saf395GaEuH2oQzQIMPtQhmfP4fahDM8ew/4U74j/H8z8BtS83NJwIDC5gABIAgpIMC/0ikNsAdAQl0ZXN0Ni5iaW4KAxNfZ6" +
        "xbO4/UF0UKFWgAQAQA37Pj+iMDGbH8p3xH+P5n4B13VlEDBQQA");

    private static readonly byte[] Unicode = Convert.FromBase64String(
        "UmFyIRoHAQDz4YLrCwEFBwAGAQGAgIAAPP0yECgCAwuNAASNACDmxubrgAAADPCfkYvwn4yOLnR4dAoDAkaJeFby69kBSGVsbG8sIHdvcmxkISPZiwhIAgMcAAQNIAAAAACAAAAd4pK94pOQ4pOh4p" +
        "OTIOKTgeKTmOKTneKTmi50eHQKAwJGiXhW8uvZARAFBAAM8J+Ri/CfjI4udHh0kNHOR2ECAxwABACgCAAAAACAAAA18J2SrvCdk47wnZOC8J2St/CdkZzwnZOB8J2SvvCdkrgg8J2Qv/Cdkr7wnZOD" +
        "8J2TgC50eHQKAwIeXHqeBOzZARAFAgAM8J+Ri/CfjI4udHh0HXdWUQMFBAA=");

    private static readonly byte[] Encrypted = Convert.FromBase64String(
        "UmFyIRoHAQAzkrXlCgEFBgAFAQGAgAA1/zIeHwIDCxIEEiBVblrugAAABWEudHh0CgMCfCGEo4J82gFUaGlzIGlzIGZyb20gYS50eHR6QXGzUAIDPDAEEiAYRaMCgAMABWIudHh0MAEAAw/HRF7hgP" +
        "i1n9YrQzcIvFfN+jTfBqtdBdSTB3cPHY6AU+o1Zx1w8S1La5wanAoDAnJlmKaCfNoBY7pUstAQpUlftLrTwGmoOxu8uzgn14eTeHMvfJPi0ijEAN7+psA7fmxn1AVQANz4jXzxZh8CAwsSBBIgNT2a" +
        "lIAAAAVjLnR4dAoDAj5I6a6CfNoBVGhpcyBpcyBmcm9tIGMudHh07P3wXVICAzygAASSACDD32MSgAMABWQudHh0MAEAAw/HRF7hgPi1n9YrQzcIvFfN883Wsxy0W6d8rDZYjrMOaYNM1EjpFevWrH" +
        "e3owoDAnvFKfSPfNoB22ly9PZWjqb9GWXplbM2hTQ39Sqg0yeHsvXBAjLYql4dd1ZRAwUEAA==");

    private static readonly byte[] HiddenNames = Convert.FromBase64String(
        "N3q8ryccAANRIXJ9gAAAAAAAAAAmAAAAAAAAABpax2mOWrqfd7a1ZaNBMYhQiWvQGsnBfkkay/HQXBOBu2bPs5JKmpm341p7Jd0wnGCbVjFcomL/ZlXY03qBVxd6mIOYY9Q5Tc1UwpeKFzLslyn3LO" +
        "kF4rKHeVOmxeXUqu9CFAVF00x7gs+D622Asq0Cc25+Dpc1cvDJXakl4KDJRM9kxhcGEAEJcAAHCwEAASQG8QcBClMHTxry5UUdLtIMYQoB+2PQJgAA");
}
