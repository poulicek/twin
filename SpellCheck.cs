using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Twin;

// One language of the spelling check (Windows' own: WindowsSpelling).
internal interface ISpellLanguage
{
    string Tag { get; }
    bool Knows(string word);
    IReadOnlyList<string> Suggest(string word);
    void Add(string word);      // to the user's dictionary
    void Ignore(string word);   // until Twin is closed
}

// All languages of the user at once: a word is right when any of them knows it, so nobody has to say which one is being written. A word in a script none
// of them is written in cannot be judged and counts as right. Answers are remembered; `Known` only looks them up, the rest asks the languages and is
// meant for the background. Tests: tests/SpellCheckTests.cs.
internal sealed class SpellCheck
{
    private readonly Lazy<IReadOnlyList<ISpellLanguage>> _languages;
    private readonly ConcurrentDictionary<string, int> _known = new();      // word -> which languages know it (a bit each)

    public SpellCheck(Func<IReadOnlyList<ISpellLanguage>> languages) => _languages = new(languages);

    // null = not asked yet
    public bool? Known(SpellWord w) => _known.TryGetValue(Key(w), out var by) ? by != 0 : null;

    public void Ask(IEnumerable<SpellWord> words)
    {
        if (_known.Count > 100_000) _known.Clear();
        foreach (var w in words) By(w);
    }

    private int By(SpellWord w) => _known.GetOrAdd(Key(w), key =>
    {
        var word = key.TrimEnd('.');
        if (!_languages.Value.Any(l => Script(word[0]) == ScriptOf(l.Tag))) return -1;
        int by = Knowing(word);
        if (by == 0 && key != word) by = Knowing(key);      // (an abbreviation)
        if (by == 0 && word.Contains('-'))                  // each part may be of another language
        {
            var parts = word.Split('-').Select(p => p.Length < 2 ? -1 : Knowing(p)).ToList();
            if (!parts.Contains(0)) by = parts.Aggregate((a, b) => a | b);
        }
        return by;
    });

    private int Knowing(string word)
    {
        int by = 0;
        for (int i = 0; i < _languages.Value.Count; i++) if (_languages.Value[i].Knows(word)) by |= 1 << i;
        return by;
    }

    // At most six, the language of the words around first.
    public IReadOnlyList<string> Suggest(SpellWord word, IEnumerable<SpellWord> around)
    {
        var res = new List<string>();
        foreach (var l in ByUse(around)) res.AddRange(l.Suggest(Plain(word.Text)).Take(res.Count == 0 ? 4 : 2));
        return res.Distinct().Take(6).Select(s => word.Text.Contains('’') ? s.Replace('\'', '’') : s).ToList();
    }

    public void Add(SpellWord word, IEnumerable<SpellWord> around) => Accept(around, l => l.Add(Plain(word.Text)));
    public void Ignore(SpellWord word, IEnumerable<SpellWord> around) => Accept(around, l => l.Ignore(Plain(word.Text)));

    private void Accept(IEnumerable<SpellWord> around, Action<ISpellLanguage> how)
    {
        if (ByUse(around).FirstOrDefault() is { } l) how(l);
        _known.Clear();      // (its other forms may be right now, too)
    }

    private IEnumerable<ISpellLanguage> ByUse(IEnumerable<SpellWord> around)
    {
        var by = around.Select(By).Where(b => b > 0).ToList();
        return _languages.Value.Select((l, i) => (l, Count: by.Count(b => (b & 1 << i) != 0))).OrderByDescending(x => x.Count).Select(x => x.l).ToList();
    }

    private static string Plain(string word) => word.Replace('’', '\'').Normalize(NormalizationForm.FormC);
    private static string Key(SpellWord w) => Plain(w.Text) + (w.Dot ? "." : "");

    // A language calls itself by a name in its own script.
    private static int ScriptOf(string tag)
    {
        try { return Script(new CultureInfo(tag).NativeName[0]); } catch (CultureNotFoundException) { return 0; }
    }

    private static int Script(char c) => c switch
    {
        < '\u0250' or (>= '\u1E00' and < '\u1F00') => 0,      // Latin
        (>= '\u0370' and < '\u0400') or (>= '\u1F00' and < '\u2000') => 1,      // Greek
        >= '\u0400' and < '\u0530' => 2,      // Cyrillic
        >= '\uAC00' and < '\uD7B0' => 3,      // Korean
        _ => 0x100 + (c >> 7),
    };
}
