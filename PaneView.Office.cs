namespace Twin;

// PaneView: Enter on a file of an online drive: in Office where the service can do that, else a temporary copy.
internal sealed partial class PaneView
{
    // An Office document opens in Office straight from the drive (so it is saved and synchronized there); if that is not possible, a temporary copy opens.
    private async void OpenOnlineFile(Entry e, string full)
    {
        if (OnlineServices.Of(full).OfficeAddress(full, e.Ext) is { } address)
        {
            try
            {
                using (Busy("Opening " + e.Name + " in Office…"))
                {
                    var uri = await Task.Run(address);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
                }
                return;
            }
            catch { }      // (no address, or Office did not start: the copy below)
        }
        DownloadToOpen(e, full);
    }

    private readonly Dictionary<string, OpenDownload> _downloads = new(StringComparer.OrdinalIgnoreCase);      // on their way, by path

    private void DownloadToOpen(Entry e, string full) => FetchToOpen(e, full, "Downloading", OnlinePath.Parent(full), progress =>
    {
        var service = OnlineServices.Of(full);
        using (OnlineTransport.Watch(progress)) return service.CopyToOpen(full, e.Time);
    });

    private void ExtractToOpen(Entry e, string full, ArchiveAddress at)
    {
        var inner = at.EntryOf(e);
        FetchToOpen(e, full, "Extracting", at.Zip, progress => ZipOps.CopyToOpen(at.Zip, inner, progress));
    }

    // The temporary copy, with its percent in the status line and in Windows' progress window; Esc or Cancel there stops it.
    private async void FetchToOpen(Entry e, string full, string verb, string source, Func<IWorkProgress, string> copy)
    {
        if (_downloads.ContainsKey(full)) return;      // (Enter again while it is on its way)
        var download = new OpenDownload(e.Name, () => { if (IsHandleCreated) try { BeginInvoke(() => Invalidate()); } catch (InvalidOperationException) { } }, verb);
        _downloads.Add(full, download);
        using var busy = Busy(download.Text);
        try
        {
            var tmp = await ProgressWindow.Run(FindForm()?.Handle ?? Handle, ProgressWindow.Doing.Copying, source, System.IO.Path.GetTempPath(), 1, window =>
            {
                download.Window = window;
                return copy(download);
            });
            if (download.Cancelled) throw new OperationCanceledException();      // (asked for after the last piece had arrived)
            Native.Open(tmp, System.IO.Path.GetDirectoryName(tmp)!);
        }
        catch (OperationCanceledException) { ShowMessage(verb == "Downloading" ? "Download cancelled" : "Cancelled"); }
        catch (Exception ex) { ShowMessage(ex); }
        finally { _downloads.Remove(full); Invalidate(); }
    }

    private bool StopDownloads()
    {
        if (_downloads.Count == 0) return false;
        foreach (var d in _downloads.Values) d.Stop();
        return true;
    }
}
