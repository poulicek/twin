namespace Twin;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (Diagnostics.Run(args)) return;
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
        Application.Run(new MainForm(args));
    }
}
