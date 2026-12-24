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
        OpenCopy("Downloading " + e.Name + "…", () => OnlineServices.Of(full).CopyToOpen(full, e.Time));
    }
}
