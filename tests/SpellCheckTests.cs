using Twin;

namespace Twin.Tests;

[TestClass]
public class SpellCheckTests
{
    internal sealed class Language(string tag, string words) : ISpellLanguage
    {
        private readonly HashSet<string> _words = words.Split(' ').ToHashSet(StringComparer.OrdinalIgnoreCase);
        public int Asked;
        public string Tag => tag;
        public bool Knows(string word) { Asked++; return _words.Contains(word); }
        public IReadOnlyList<string> Suggest(string word) => _words.Where(w => w[0] == word[0]).ToList();
        public void Add(string word) => _words.Add(word);
        public void Ignore(string word) => _words.Add(word);
    }

    private static readonly Language En = new("en-US", "word well this is don't known"), Cs = new("cs-CZ", "slovo to je např. wagon");
    private static SpellCheck Both() => new(() => new[] { En, Cs });
    private static SpellWord W(string text, bool dot = false) => new(0, text.Length, text, dot);
    private static bool Right(string text, bool dot = false) { var c = Both(); c.Ask(new[] { W(text, dot) }); return c.Known(W(text, dot))!.Value; }

    [TestMethod] public void A_word_of_any_language_is_right()
    {
        Assert.IsTrue(Right("word")); Assert.IsTrue(Right("slovo")); Assert.IsFalse(Right("slvo"));
        Assert.IsTrue(Right("don’t"));
        Assert.IsTrue(Right("např", dot: true)); Assert.IsFalse(Right("např"));
        Assert.IsTrue(Right("word-slovo")); Assert.IsFalse(Right("word-slvo"));
    }

    [TestMethod] public void A_script_of_no_language_is_not_judged()
    {
        Assert.IsTrue(Right("слово"));
        var none = new SpellCheck(() => Array.Empty<ISpellLanguage>());
        none.Ask(new[] { W("abcd") });
        Assert.IsTrue(none.Known(W("abcd")));
    }

    [TestMethod] public void Answers_are_remembered()
    {
        var own = new Language("en-US", "word");      // (the shared ones are asked by other tests meanwhile)
        var c = new SpellCheck(() => new[] { own });
        Assert.IsNull(c.Known(W("word")));
        c.Ask(new[] { W("word") });
        int asked = own.Asked;
        c.Ask(new[] { W("word") });
        Assert.AreEqual(asked, own.Asked);
    }

    [TestMethod] public void The_language_around_is_offered_first()
    {
        Assert.AreEqual("wagon", Both().Suggest(W("wgon"), new[] { W("to"), W("je"), W("this") })[0]);
        Assert.AreEqual("word", Both().Suggest(W("wrod"), new[] { W("this"), W("is"), W("je") })[0]);
    }

    [TestMethod] [DataRow(false)] [DataRow(true)] public void An_added_or_ignored_word_is_right_from_then_on(bool ignored)
    {
        var c = new SpellCheck(() => new[] { new Language("en-US", "word") });
        c.Ask(new[] { W("twin") }); Assert.IsFalse(c.Known(W("twin")));
        if (ignored) c.Ignore(W("twin"), Array.Empty<SpellWord>()); else c.Add(W("twin"), Array.Empty<SpellWord>());
        c.Ask(new[] { W("twin") }); Assert.IsTrue(c.Known(W("twin")));
    }
}
