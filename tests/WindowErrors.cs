using System.Runtime.CompilerServices;

namespace Twin.Tests;

// An error inside a window's event must fail its test. Left to itself WinForms shows its own error box, which waits for somebody to close it.
internal static class WindowErrors
{
    [ModuleInitializer]      // (before the first window of any test thread)
    internal static void Throw() => Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: false);
}
