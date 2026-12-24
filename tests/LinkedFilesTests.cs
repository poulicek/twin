namespace Twin.Tests;

[TestClass]
public sealed class LinkedFilesTests
{
    private readonly List<TaskCompletionSource> _waits = new();
    private readonly List<List<string>> _asked = new();
    private readonly TaskCompletionSource _told = new();

    private LinkedFiles Make()
    {
        var links = new LinkedFiles(() => @"C:\n\note.md",
            paths => { _asked.Add(paths); return paths.ToDictionary(p => p, _ => new Found(null, true), StringComparer.OrdinalIgnoreCase); },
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
    public void An_answer_for_another_text_is_dropped()
    {
        var links = Make();
        links.Link("a.png");
        links.Forget();
        _waits[0].SetResult();
        Assert.AreEqual(0, _asked.Count);
    }
}
