using System.Text.RegularExpressions;

namespace Twin;

// What typed search text means beyond its letters. * and ? are wildcards; text with the marks of a regular expression is one as well. Both add to the
// literal search, they never replace it: "report (1)" or "[draft]" are still found by their letters. Pure.
internal static partial class SearchPattern
{
    public static bool HasWildcard(string text) => text.IndexOfAny(['*', '?']) >= 0;

    // ^ at the start, $ at the end, |, \d \w \s \. , .* or .+ with more after it, a range in [ ], {n}, a quantifier after ) or ], (?
    public static bool IsRegex(string text) => Marks().IsMatch(text.Trim());

    // A regular expression that must not be taken for a path, although it has a \ or : in it. Not one that starts like a path (C:, \, ~, %, a service).
    public static bool IsRegexNotPath(string text) => !Rooted().IsMatch(text) && NotPath().IsMatch(text);

    // Something the service's own search of an online drive cannot answer: the folders have to be read.
    public static bool Is(string text) => HasWildcard(text) || IsRegex(text);

    public static string Wild(string word) => Regex.Escape(word).Replace("\\*", ".*").Replace("\\?", ".");

    [GeneratedRegex(@"^\^|\$$|\||\\[dwsbDWSB.]|\.[*+](?=[^;\s.])|\[\^?[^\]]*\w-\w[^\]]*\]|\{\d+(,\d*)?\}|[\])][+*?]|\(\?")]
    private static partial Regex Marks();
    [GeneratedRegex(@"^\^|\$$|\||\\[dwsDWS][+*?{]|\(\?")]
    private static partial Regex NotPath();
    [GeneratedRegex(@"^([A-Za-z]{1,}:|\\(?![dwsDWS][+*?{])|/|~|%)")]
    private static partial Regex Rooted();
}
