namespace Twin;

internal static class Program
{
    private static void CleanTemp() { try { TempCopies.Default.CleanUp(Clip.Files); } catch { } }

    // What the first window needs and any thread can load, while this one reads the settings.
    private static void Warm()
    {
        new Thread(Ui.Warm) { IsBackground = true }.Start();
        new Thread(ShellIcons.Warm) { IsBackground = true }.Start();
    }

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (Diagnostics.Run(args)) return;
        var start = PadStart.Of(args, File.Exists);
        if (start.Favorite is { } favorite && TwinWindows.Ask(TwinWindows.Main, favorite, Handed.Favorite)) return;      // (an open window goes there)
        if (start.Import && TwinWindows.Ask(TwinWindows.Main, PadStart.ImportArg, Handed.Import)) return;
        if (!start.Pad) Warm();
        // An unexpected error must never take the file manager down: log it, tell the user, keep running.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"), $"{DateTime.Now:s}\n{e.Exception}\n\n");
                if (Form.ActiveForm is { } owner) DarkDialog.Info(owner, "Unexpected error", e.Exception.Message);
            }
            catch { }
        };
        _ = Task.Run(Updater.CleanUp);
        if (start is { Pad: true, File: { } file } && TwinWindows.Ask(TwinWindows.Pad, file)) return;      // (a pad has it already)
        if (start.Pad) { Application.Run(PadForm.Launch(start.File)); return; }
        bool real = !args.Contains("--shot");      // a screenshot run leaves the temporary copies alone
        if (real)
        {
            var t = new Thread(CleanTemp) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA); t.Start();      // STA: it may have to look at the clipboard
        }
        Application.Run(new MainForm(start.File != null || start.Favorite != null || start.Import ? [] : args, start.File, start.Favorite, start.Import));
        if (real) { AutoPlay.Closed(); CleanTemp(); }
    }
}
