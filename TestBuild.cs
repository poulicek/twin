using System.Reflection;

namespace Twin;

// A build made to try one branch (tools\Test-Build.ps1): it carries a name, shown first in the window title, and never updates itself.
internal static class TestBuild
{
    public static readonly string? Name = typeof(TestBuild).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "TestName")?.Value;

    // place = what the active panel shows, "" = not known yet
    public static string Title(string place, string? name, string app = "Twin") => (string.IsNullOrEmpty(name) ? "" : $"[{name}] ") + (place.Length > 0 ? $"{place} - {app}" : app);
}
