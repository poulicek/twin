using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Which Git entries the context menu has, what they are called, whether they can be used and what they work on. No git and no window needed.
[TestClass]
public sealed class GitOfferTests
{
    private const string Dir = @"C:\r";
    private static Entry E(string name, bool dir = false) { var e = new Entry { IsDir = dir }; e.Rename(name); return e; }
    private static GitState State(string branch, string changes = "", string prefix = "") => GitState.Parse("## " + branch + "\0" + changes, prefix, new[] { "same.txt", "a.txt", "b.txt", "src", "sub" });
    private static List<GitEntry> Offer(GitState? repo, params Entry[] items) => GitOffer.For(repo, Dir, false, false, items, e => Dir + "\\" + e.Name);
    private static List<GitEntry> Up(GitState repo) => GitOffer.For(repo, Dir, false, true, Array.Empty<Entry>(), e => throw new InvalidOperationException());
    // "Git push… -" : the entries in their order, "-" = greyed out
    private static string Show(List<GitEntry> l) => string.Join(" | ", l.Select(e => e.Text + (e.Enabled ? "" : " -")));
    private static string Works(GitEntry e) => $"{e.Scope.Dir}: {string.Join(",", e.Scope.Paths)} = {e.Scope.Name}";

    private const string Rest = "main...origin/main", Ahead2 = "main...origin/main [ahead 2]";
    private const string Some = " M a.txt\0?? n.txt\0 D gone.txt\0UU b.txt\0";

    [TestMethod]
    [DataRow(Rest, "", "Git pull (main) | Git push… -")]                                  // nothing to send
    [DataRow(Ahead2, "", "Git pull (main) | Git push (2 to send)…")]
    [DataRow(Ahead2, Some, "Git pull (main) | Git commit & push…")]                       // "commit" only when something is not committed
    [DataRow("main", "", "Git pull (main) | Git push…")]                                  // a branch that is not published yet
    public void A_repository_folder_is_the_whole_repository(string branch, string changes, string want)
    {
        // seen in the list above it, where the folder around it is no repository ...
        var above = new GitState(); above.SetNested("repo", GitMark.Changed, State(branch, changes));
        var l = Offer(above, E("repo", true)); Assert.AreEqual(want, Show(l)); foreach (var e in l) Assert.AreEqual(@"C:\r\repo: . = repo", Works(e));
        // ... or is one itself
        var around = State(Rest, Some); around.SetNested("repo", GitMark.Changed, State(branch, changes)); Assert.AreEqual(want, Show(Offer(around, E("repo", true))));
        // and as ".." in its top folder
        l = Up(State(branch, changes)); Assert.AreEqual(want, Show(l)); foreach (var e in l) Assert.AreEqual(@"C:\r: . = this repository", Works(e));
    }

    [TestMethod]
    public void Marked_items_are_committed_and_restored_alone()
    {
        var s = State(Ahead2, Some);
        var l = Offer(s, E("a.txt"), E("n.txt"), E("b.txt"), E("same.txt"));
        Assert.AreEqual("Git commit & push selected… | Git restore…", Show(l));
        Assert.AreEqual(@"C:\r: C:\r\a.txt,C:\r\n.txt,C:\r\b.txt = 3 selected items", Works(l[0]));      // what did not change is left out
        Assert.AreEqual(@"C:\r: C:\r\a.txt = a.txt", Works(l[1]));                                        // a new file is not git's to restore
        Assert.AreEqual("Git commit & push “n.txt”… | Git restore… -", Show(Offer(s, E("n.txt"))));
        Assert.AreEqual("Git commit & push selected… - | Git restore… -", Show(Offer(s, E("same.txt"))));      // also when commits wait: those are pushed on the repository folder
    }

    [TestMethod]
    public void Empty_space_and_up_in_a_subfolder_mean_this_folder()
    {
        var l = Offer(State(Rest, Some)); Assert.AreEqual("Git commit & push this folder… | Git restore changes here…", Show(l));
        Assert.AreEqual(@"C:\r: . = this folder", Works(l[0])); Assert.AreEqual(@"C:\r: . = all changes in this folder", Works(l[1]));
        Assert.AreEqual("Git commit & push this folder… | Git restore changes here… -", Show(Offer(State(Rest, "?? n.txt\0"))));
        Assert.AreEqual("Git commit & push this folder… | Git restore changes here…", Show(Offer(State(Rest, " D gone.txt\0"))));      // what was deleted is in no list
        Assert.AreEqual("Git commit & push this folder… - | Git restore changes here… -", Show(Up(State(Ahead2, " M a.txt\0", "src/"))));      // changes elsewhere in the repository
        Assert.AreEqual("Git commit & push this folder… | Git restore changes here…", Show(Up(State(Rest, " M src/a.txt\0", "src/"))));
    }

    [TestMethod]
    public void Nothing_outside_a_repository_and_in_search_results()
    {
        Assert.AreEqual(0, Offer(null).Count); Assert.AreEqual(0, Offer(null, E("a.txt")).Count);
        var above = new GitState(); above.SetNested("repo", GitMark.Changed, State(Rest, Some)); above.SetNested("two", GitMark.Clean, State(Rest));
        Assert.AreEqual(0, Offer(above).Count); Assert.AreEqual(0, Offer(above, E("a.txt")).Count); Assert.AreEqual(0, Offer(above, E("repo", true), E("two", true)).Count); Assert.AreEqual(0, Up(above).Count);
        // a hit may have the name of a repository that is in the folder behind the results
        foreach (var s in new[] { above, State(Rest, Some) })
            foreach (var up in new[] { false, true })
                Assert.AreEqual(0, GitOffer.For(s, Dir, true, up, up ? Array.Empty<Entry>() : new[] { E("repo", true) }, e => @"C:\r\old\" + e.Name).Count);
    }

    [TestMethod]
    public void A_repository_inside_is_not_part_of_the_one_around_it()
    {
        // "in" is a repository this one does not know, "sub" a submodule on another commit
        GitState Around(string changes) { var s = GitState.Parse("## main...origin/main\0" + changes, "", new[] { "a.txt", "sub" }, p => p is "in" or "src/deep"); s.SetNested("in", GitMark.Changed, State(Rest, Some)); s.SetNested("sub", GitMark.Clean, State(Rest)); return s; }
        var only = Around("?? in/\0?? src/deep/\0");
        Assert.AreEqual(0, only.Changes); CollectionAssert.AreEqual(new[] { "in", "src/deep" }, only.Inner); Assert.AreEqual(GitMark.None, only.Of("src")); Assert.AreEqual(GitMark.Changed, only.Of("in"));      // (its own mark stays)
        Assert.AreEqual("Git commit & push this folder… - | Git restore changes here… -", Show(Offer(only)));
        Assert.AreEqual("Git pull (main) | Git push… -", Show(Up(only)));
        var l = Offer(Around("?? in/\0 M a.txt\0 M sub\0"), E("in", true), E("a.txt"), E("sub", true));
        Assert.AreEqual(@"C:\r: C:\r\a.txt,C:\r\sub = 2 selected items", Works(l[0])); Assert.AreEqual(@"C:\r: C:\r\a.txt = a.txt", Works(l[1]));
    }

    [TestMethod]
    public void The_question_fits_what_git_says_now()
    {
        var all = new GitScope(Dir, new[] { "." }, "this folder");
        string Ask(string branch, string changes, GitStep step) { var q = GitOffer.Before(GitState.Parse("## " + branch + "\0" + changes, "", Array.Empty<string>(), _ => true), all); Assert.AreEqual(step, q.Step); return q.Text; }
        Assert.AreEqual("Commit 1 change in this folder (main) and push; nothing else goes into the commit. Commit message:", Ask(Rest, " M a\0", GitStep.Commit));
        Assert.AreEqual("Commit 2 changes in this folder (main) and push; nothing else goes into the commit, but the 2 earlier unpushed commits go up with it. Not included: x/Inner (a repository of its own). Commit message:", Ask(Ahead2, " M a\0?? b\0?? x/Inner/\0", GitStep.Commit));
        Assert.AreEqual("Nothing to commit in this folder. Push the 2 unpushed commits of main?", Ask(Ahead2, "", GitStep.Push));      // committed elsewhere since the menu was drawn
        Assert.AreEqual("Nothing to commit in this folder. Push the branch dev to origin?", Ask("dev", "", GitStep.Push));
        Assert.AreEqual("Git: nothing to commit in this folder", Ask(Rest, "", GitStep.Nothing));
        Assert.AreEqual("Git: nothing to commit in this folder. Not included: a, b, c and 2 more (repositories of their own)", Ask(Rest, "?? a/\0?? b/\0?? c/\0?? d/\0?? e/\0", GitStep.Nothing));
    }
}
