namespace Twin;

// PaneView: Enter on a file of OneDrive online (Google Drive and everything else open a temporary copy).
internal sealed partial class PaneView
{
    // An Office document opens in Office straight from OneDrive (so it is saved and synchronized there); if that is not possible, a temporary copy opens.
    private async void OpenOnlineFile(Entry e, string full)
    {
        if (OnlineServices.Of(full) is OneDriveService && OfficeUri.SchemeOf(e.Ext) is { } scheme && OfficeUri.Installed(scheme))
        {
            try
            {
                using (Busy("Opening " + e.Name + " in Office…"))
                {
                    var url = await Task.Run(() => OnlineServices.Of(full).WebUrl(full));
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OfficeUri.Uri(scheme, url)) { UseShellExecute = true });
                }
                return;
            }
            catch { }      // (no address, or Office did not start: the copy below)
        }
        OpenCopy("Downloading " + e.Name + "…", () => OnlineServices.Of(full).CopyToOpen(full, e.Time));
    }
}
