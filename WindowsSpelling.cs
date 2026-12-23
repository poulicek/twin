using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Twin;

// Windows' spelling checker with its dictionaries and the user's own one, for each language set up in Windows (Settings > Language, and the keyboards)
// that has a checker. A language that fails knows every word: rather no line than wrong ones.
internal static class WindowsSpelling
{
    public static IReadOnlyList<ISpellLanguage> Languages()
    {
        var res = new List<ISpellLanguage>();
        try
        {
            var factory = (IFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"))!)!;
            var tags = Windows.System.UserProfile.GlobalizationPreferences.Languages.Concat(InputLanguage.InstalledInputLanguages.Cast<InputLanguage>().Select(i => i.Culture.Name));
            foreach (var tag in tags.Where(t => t.Length > 0).Select(Specific).Distinct(StringComparer.OrdinalIgnoreCase).Take(30))
                try
                {
                    factory.IsSupported(tag, out var there);
                    if (there) { factory.Create(tag, out var checker); res.Add(new Language(tag, checker)); }
                }
                catch (Exception ex) when (ex is COMException or ArgumentException) { }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or TypeInitializationException) { }      // (no checker in this Windows)
        return res;
    }

    // "cs" and "cs-CZ" are one language.
    private static string Specific(string tag) { try { return CultureInfo.CreateSpecificCulture(tag).Name; } catch (CultureNotFoundException) { return tag; } }

    private sealed class Language(string tag, IChecker checker) : ISpellLanguage
    {
        public string Tag => tag;

        public bool Knows(string word)
        {
            lock (checker)
                try
                {
                    checker.Check(word, out var errors);
                    bool right = errors.Next(out _) != 0;
                    Marshal.ReleaseComObject(errors);
                    return right;
                }
                catch (Exception ex) when (ex is COMException or ArgumentException) { return true; }
        }

        public IReadOnlyList<string> Suggest(string word)
        {
            var res = new List<string>();
            lock (checker)
                try
                {
                    checker.Suggest(word, out var all);
                    var one = new string[1];
                    while (res.Count < 10 && all.Next(1, one, IntPtr.Zero) == 0) res.Add(one[0]);
                    Marshal.ReleaseComObject(all);
                }
                catch (Exception ex) when (ex is COMException or ArgumentException) { }
            return res;
        }

        public void Add(string word) => Try(() => checker.Add(word));
        public void Ignore(string word) => Try(() => checker.Ignore(word));

        private void Try(Action change) { lock (checker) try { change(); } catch (Exception ex) when (ex is COMException or ArgumentException or UnauthorizedAccessException) { } }
    }

    // As far as they are used (the order of the methods is the interface).
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFactory
    {
        void Supported(out IEnumString tags);
        void IsSupported([MarshalAs(UnmanagedType.LPWStr)] string tag, [MarshalAs(UnmanagedType.Bool)] out bool there);
        void Create([MarshalAs(UnmanagedType.LPWStr)] string tag, out IChecker checker);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IChecker
    {
        void Tag([MarshalAs(UnmanagedType.LPWStr)] out string tag);
        void Check([MarshalAs(UnmanagedType.LPWStr)] string text, out IErrors errors);
        void Suggest([MarshalAs(UnmanagedType.LPWStr)] string word, out IEnumString words);
        void Add([MarshalAs(UnmanagedType.LPWStr)] string word);
        void Ignore([MarshalAs(UnmanagedType.LPWStr)] string word);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IErrors { [PreserveSig] int Next([MarshalAs(UnmanagedType.IUnknown)] out object? error); }
}
