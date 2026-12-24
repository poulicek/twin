namespace Twin.Tests;

[TestClass]
public sealed class TextSavesTests
{
    private sealed class Store : ITextStore
    {
        public byte[] Bytes = "a"u8.ToArray();
        public ManualResetEventSlim Open = new(true);
        public bool ReadOnly => false;
        public byte[] Read(int limit) => Bytes;
        public void Write(byte[] bytes) { Open.Wait(); Bytes = bytes; }
    }

    private readonly string _keep = Directory.CreateTempSubdirectory("twin-saves").FullName;

    [TestCleanup]
    public void Remove() => Directory.Delete(_keep, true);

    private static (Store, TextDocument) Text()
    {
        var store = new Store();
        return (store, TextDocument.Open(store).Doc!);
    }

    [TestMethod]
    public async Task A_save_that_went_well_is_forgotten()
    {
        var saves = new TextSaves();
        var (store, doc) = Text();
        doc.Edit("b");
        Assert.AreEqual(SaveResult.Saved, (await saves.Save("x.txt", doc)).Result);
        Assert.AreEqual("", await saves.Finish("x.txt", doc, "x.txt", _keep));
        Assert.AreEqual(0, saves.Count);
        CollectionAssert.AreEqual("b"u8.ToArray(), store.Bytes);
    }

    [TestMethod]
    public async Task A_problem_is_told_once()
    {
        var saves = new TextSaves();
        var (store, doc) = Text();
        doc.Edit("b");
        store.Bytes = "other"u8.ToArray();
        var last = saves.Finish("x.txt", doc, "x.txt", _keep);
        StringAssert.Contains(await last, "x.txt not saved");
        StringAssert.Contains(saves.Wait(TimeSpan.FromSeconds(5), _keep), "x.txt not saved");
        saves.Told(last);
        Assert.AreEqual("", saves.Wait(TimeSpan.FromSeconds(5), _keep));
    }

    [TestMethod]
    public async Task Work_on_a_file_waits_for_its_save_and_hands_on_what_it_throws()
    {
        var saves = new TextSaves();
        var (store, doc) = Text();
        store.Open.Reset();
        doc.Edit("b");
        var save = saves.Save("x.txt", doc);
        bool ran = false;
        var move = saves.Run("x.txt", doc, () => { ran = true; throw new IOException("no"); });
        Assert.IsFalse(ran);
        store.Open.Set();
        await save;
        await Assert.ThrowsExactlyAsync<IOException>(() => move);
        await saves.After("x.txt");
        Assert.AreEqual("", saves.Wait(TimeSpan.FromSeconds(5), _keep));
    }

    [TestMethod]
    public void What_does_not_end_in_time_is_kept_as_a_copy()
    {
        var saves = new TextSaves();
        var (store, doc) = Text();
        store.Open.Reset();
        doc.Edit("b");
        _ = saves.Save("x.txt", doc);
        StringAssert.Contains(saves.Wait(TimeSpan.FromMilliseconds(50), _keep), "not saved in time");
        Assert.AreEqual(1, Directory.GetFiles(_keep).Length);
        store.Open.Set();
    }
}
