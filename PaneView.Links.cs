using System.Diagnostics;

namespace Twin;

// PaneView: opens what a link or thumbnail in a shown text leads to (TextEditor.Links), as Enter on the file would: a file with its program, a folder in
// the list. A text may come from anybody, so what would run a program, and an address of another program, is asked about first.
internal sealed partial class PaneView
{
    private async void OpenLink(LinkKind kind, string target)
    {
        var list = _of ?? this;
        try
        {
            if (OpenAddress(FindForm()!, kind, target)) return;
            if (OnlinePath.Is(target))
            {
                if (!OnlineServices.Of(target).Ready(target)) { list.ShowMessage(OnlineServices.NotReady(target)); return; }
                List<Entry> listed;
                using (list.Busy("Opening " + OnlinePath.Leaf(target) + "…")) listed = await Task.Run(() => OnlineServices.Of(target).Read(OnlinePath.Parent(target), null));
                var e = listed.Find(x => x.Name.Equals(OnlinePath.Leaf(target), StringComparison.OrdinalIgnoreCase));
                if (e == null) list.ShowMessage("Not found: " + target);
                else if (e.IsDir) list.GoTo(target);
                else if (MayRun(FindForm()!, target)) list.OpenOnlineFile(e, target);
                return;
            }
            var (file, folder) = await Task.Run(() => (File.Exists(target), Directory.Exists(target)));
            if (folder) list.GoTo(target);
            else if (!file) list.ShowMessage("Not found: " + target);
            else if (MayRun(FindForm()!, target)) Native.Open(target, System.IO.Path.GetDirectoryName(target));
        }
        catch (Exception ex) { list.ShowMessage(ex); }
    }

    private void GoTo(string folder)
    {
        if (_viewer != null) LeaveView();
        Navigate(folder, "..");
    }

    // An address that is no file; false = it is one. (Twinpad asks this and MayRun, too.)
    internal static bool OpenAddress(Form window, LinkKind kind, string target)
    {
        if (kind == LinkKind.File) return false;
        if (kind != LinkKind.Other || DarkDialog.Confirm(window, "Open link", $"The link opens another program:\n\n{target}", "Open")) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        return true;
    }

    internal static bool MayRun(Form window, string path) =>
        !Native.Runs(path) || DarkDialog.Confirm(window, "Open link", $"The link runs a program:\n\n{path}", "Run", danger: true);
}
