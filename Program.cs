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
        Warm();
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
        Updater.CleanUp();
        var start = PadStart.Of(args, File.Exists);
        if (start.Pad) { Application.Run(new PadForm(start.File)); return; }
        bool real = !args.Contains("--shot");      // a screenshot run leaves the temporary copies alone
        if (real)
        {
            var t = new Thread(CleanTemp) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA); t.Start();      // STA: it may have to look at the clipboard
        }
        Application.Run(new MainForm(start.File != null ? [] : args, start.File));
        if (real) CleanTemp();
    }
}
