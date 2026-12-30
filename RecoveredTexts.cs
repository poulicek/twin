using System.Text.RegularExpressions;

namespace Twin;

// The copies of texts that could not be saved (TextDocument.KeepCopy, in TextEditor.KeepIn). One may be all there is of somebody's work, so none is deleted unasked: Twin asks after its start
// about those older than `Age`, and again so long after an answer that kept them. Tests: tests/RecoveredTextsTests.cs.
internal static class RecoveredTexts
{
    public static readonly TimeSpan Age = TimeSpan.FromDays(30);
    private const int Named = 5;      // so many are named in the question
    private static readonly Regex Own = new(@"^\d{8}-\d{6} ");      // (the name KeepCopy gives: anything else in the folder is not Twin's)

    // The copies to ask about now, oldest first. asked: when it was asked last.
    public static List<string> Old(string dir, DateTime now, DateTime asked)
    {
        if (now - asked < Age && asked <= now || !Directory.Exists(dir)) return [];
        return [.. new DirectoryInfo(dir).GetFiles().Where(f => Own.IsMatch(f.Name) && now - Last(f) > Age).OrderBy(Last).Select(f => f.FullName)];
    }

    // (one that was worked on since counts from then)
    private static DateTime Last(FileInfo f) => f.LastWriteTime > f.CreationTime ? f.LastWriteTime : f.CreationTime;

    public static string Question(IReadOnlyList<string> files)
    {
        bool one = files.Count == 1;
        var names = string.Join("\n", files.Take(Named).Select(f => "   " + Path.GetFileName(f)));
        if (files.Count > Named) names += $"\n   … and {files.Count - Named} more";
        return $"{(one ? "A copy of a text" : $"{files.Count} copies of texts")} that could not be saved {(one ? "is" : "are")} older than {Age.Days} days:\n\n{names}\n\nDelete {(one ? "it" : "them")} for good?";
    }

    // Returns how many could not be deleted.
    public static int Delete(IEnumerable<string> files) => files.Count(f =>
    {
        try { File.Delete(f); return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    });
}
