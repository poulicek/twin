namespace Twin.Tests;

[TestClass]
public sealed class LinkedFilesTests
{
    private readonly List<TaskCompletionSource> _waits = new();
    private readonly List<List<string>> _asked = new();
    private readonly TaskCompletionSource _told = new();
    private readonly ManualResetEventSlim _gate = new(true);      // closed: an answer is held back

    private LinkedFiles Make()
    {
        var links = new LinkedFiles(() => @"C:\n\note.md",
            paths => { _asked.Add(paths); _gate.Wait(); return paths.ToDictionary(p => p, _ => new Found(null, true), StringComparer.OrdinalIgnoreCase); },
            _ => Task.CompletedTask,
            _ => { var t = new TaskCompletionSource(); _waits.Add(t); return t.Task; });
        links.Changed += () => _told.TrySetResult();
        return links;
    }

    [TestMethod]
    public async Task Nothing_is_missing_before_it_was_looked_at()
    {
        var links = Make();
        Assert.IsNull(links.Link("a.png"));
        Assert.IsFalse(links.Missing("a.png"));
        _waits[0].SetResult();
        await _told.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(links.Missing("a.png"));
    }

    [TestMethod]
    public async Task Links_gone_while_waiting_are_not_asked_for()
    {
        var links = Make();
        links.Link("a.png");
        links.Begin();
        links.Link("b.png");
        _waits[0].SetResult();
        await _told.Task.WaitAsync(TimeSpan.FromSeconds(5));
        CollectionAssert.AreEqual(new[] { @"C:\n\b.png" }, _asked.Single());
    }

    [TestMethod]
    public async Task An_answer_for_another_text_is_dropped()
    {
        var links = Make();
        links.Link("a.png");
        _waits[0].SetResult();
        await _told.Task.WaitAsync(TimeSpan.FromSeconds(5));
        int news = 0; links.Changed += () => news++;
        _gate.Reset();
        var look = links.LookAgain();
        _waits[1].SetResult();
        links.Forget();      // another text, while the answer is on its way
        _gate.Set();
        await look.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(2, _asked.Count);
        Assert.AreEqual(0, news); Assert.IsFalse(links.Missing("a.png"));
    }
}
