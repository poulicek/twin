namespace Twin.Tests;

[TestClass]
public sealed class OpenDownloadTests
{
    [TestMethod]
    public void SaysThePercentAndTellsOnlyWhenTheWordsChange()
    {
        int told = 0; var d = new OpenDownload("a.rar", () => told++);
        Assert.AreEqual("Downloading a.rar… (Esc cancels)", d.Text);
        d.Report(420, 1000); d.Report(421, 1000);
        Assert.AreEqual("Downloading a.rar… 42 % (Esc cancels)", d.Text); Assert.AreEqual(1, told);
    }

    [TestMethod]
    public void SaysWhatHasArrivedWhenTheSizeIsNotKnown()
    {
        var d = new OpenDownload("a.txt", () => { });
        d.Report(2048, 0);
        Assert.AreEqual($"Downloading a.txt… {Native.FormatSize(2048)} (Esc cancels)", d.Text);
    }

    private sealed class Window : IWorkProgress { public bool Cancelled { get; set; } public long Done; public void Report(long done, long total) => Done = done; }

    [TestMethod]
    public void EscAndTheWindowBothStopIt()
    {
        var w = new Window(); var d = new OpenDownload("a", () => { }) { Window = w };
        d.Report(5, 10); Assert.AreEqual(5, w.Done); Assert.IsFalse(d.Cancelled);
        w.Cancelled = true; Assert.IsTrue(d.Cancelled);
        w.Cancelled = false; d.Stop(); Assert.IsTrue(d.Cancelled);
    }
}
