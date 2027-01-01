using Microsoft.Win32;

namespace Twin;

// Twin among the actions Windows offers when a card, a camera or a phone is plugged in (AutoPlay), for this user. Windows' own helper starts the command as it is written here and does not say
// which device it was: Twin looks for it, as with Ctrl+Shift+I. Taken away by the uninstaller (installer/Twin.iss: the same names). Tests: tests/AutoPlayTests.cs.
internal static class AutoPlay
{
    private const string At = @"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\";

    // A card with pictures, with videos, one of a camera; then devices without a drive letter: a source of pictures, and what they say they hold (WPD_CONTENT_TYPE_IMAGE, _VIDEO).
    internal static readonly string[] Events =
    {
        "ShowPicturesOnArrival", "PlayVideoFilesOnArrival", "CameraMemoryOnArrival",
        @"WPD\ImageSource", @"WPD\Source\{EF2107D5-A52A-4243-A26B-62D4176D7603}", @"WPD\Source\{9261B03C-3D78-4519-85E3-02C5E1F50BB9}",
    };

    private static bool IsTest => !string.IsNullOrEmpty(TestBuild.Name);
    private static string Name => IsTest ? "Twin.Import." + TestBuild.Name : "Twin.Import";

    // At every start: the program may have been moved.
    public static void Offer()
    {
        try { Write(Registry.CurrentUser, Name, TestBuild.Title("", TestBuild.Name), Environment.ProcessPath!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }      // (Twin's own offer and Ctrl+Shift+I are still there)
    }

    // A test build is offered only while it is open: its program is gone one day.
    public static void Closed()
    {
        if (!IsTest) return;
        try { Remove(Registry.CurrentUser, Name); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    internal static void Write(RegistryKey root, string name, string program, string exe)
    {
        using (var k = root.CreateSubKey(At + @"Handlers\" + name))
        {
            k.SetValue("Action", "Import photos and videos");
            k.SetValue("Provider", program);
            k.SetValue("DefaultIcon", exe + ",0");
            k.SetValue("ProgID", "Shell.HWEventHandlerShellExecute");
            k.SetValue("InitCmdLine", $"\"{exe}\" {PadStart.ImportArg}");
        }
        foreach (var e in Events) { using var k = root.CreateSubKey(At + @"EventHandlers\" + e); k.SetValue(name, ""); }
    }

    // Only Twin's own entries: the keys of the events belong to everybody.
    internal static void Remove(RegistryKey root, string name)
    {
        foreach (var e in Events) { using var k = root.OpenSubKey(At + @"EventHandlers\" + e, true); k?.DeleteValue(name, false); }
        root.DeleteSubKeyTree(At + @"Handlers\" + name, false);
    }
}
