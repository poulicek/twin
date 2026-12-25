using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// What the panels show of git (marks, branch) and what pull / commit & push do. The first tests need no git; the others run a real one in temporary folders.
[TestClass, DoNotParallelize]      // (real git processes would slow the timing tests that run beside them)
public sealed class GitTests
{
    [TestMethod]
    public void Marks_come_from_the_status_of_the_whole_repository()
    {
        var status = "## main...origin/main [ahead 1, behind 2]\0 M src/a.cs\0?? new.txt\0A  src/b.cs\0R  x.txt\0old.txt\0UU c.txt\0?? tmp/\0?? src/n.cs\0";
        var s = GitState.Parse(status, "", new[] { "src", "x.txt", "README", "c.txt", "" });
        Assert.AreEqual("main", s.Branch); Assert.AreEqual("origin/main", s.Upstream); Assert.AreEqual(1, s.Ahead); Assert.AreEqual(2, s.Behind); Assert.AreEqual(7, s.Changes);
        Assert.AreEqual("main ↑1 ↓2", s.Summary);
        Assert.AreEqual(GitMark.Changed, s.Of("src"));        // something inside it changed
        Assert.AreEqual(GitMark.New, s.Of("new.txt"));
        Assert.AreEqual(GitMark.New, s.Of("tmp"));            // a folder that is new as a whole
        Assert.AreEqual(GitMark.Changed, s.Of("x.txt"));      // renamed
        Assert.AreEqual(GitMark.Conflict, s.Of("c.txt"));
        Assert.AreEqual(GitMark.Clean, s.Of("README"));
        Assert.AreEqual(GitMark.None, s.Of("elsewhere"));
        Assert.AreEqual(GitMark.Clean, s.Of("readme"));       // Windows names
        var inside = GitState.Parse(status, "src/", new[] { "a.cs", "z.cs" });
        Assert.AreEqual(GitMark.Changed, inside.Of("a.cs")); Assert.AreEqual(GitMark.Changed, inside.Of("b.cs")); Assert.AreEqual(GitMark.New, inside.Of("n.cs")); Assert.AreEqual(GitMark.Clean, inside.Of("z.cs")); Assert.AreEqual(GitMark.None, inside.Of("new.txt"));
    }

    [TestMethod]
    public void Branch_lines()
    {
        var a = GitState.Parse("## No commits yet on main\0", "", Array.Empty<string>()); Assert.AreEqual("main", a.Branch); Assert.AreEqual("", a.Upstream);
        var b = GitState.Parse("## HEAD (no branch)\0", "", Array.Empty<string>()); Assert.AreEqual("detached", b.Branch);
        var c = GitState.Parse("## dev\0", "", Array.Empty<string>()); Assert.AreEqual("dev", c.Branch); Assert.AreEqual(0, c.Ahead); Assert.AreEqual("dev", c.Summary);
        var d = GitState.Parse("## dev...origin/dev [gone]\0", "", Array.Empty<string>()); Assert.AreEqual("origin/dev", d.Upstream); Assert.AreEqual(0, d.Behind);
    }

    private static void Rm(string dir) { try { foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(dir, true); } catch { } }      // (git objects are read-only)
    private static string Temp(string name) => Directory.CreateTempSubdirectory("twin-git-" + name).FullName;
    private static void G(string dir, params string[] args) { var r = Git.Run(dir, args, 60000, false); Assert.AreEqual(0, r.Code, string.Join(' ', args) + ": " + r.Err); }
    private static void Who(string dir) { G(dir, "config", "user.name", "Test"); G(dir, "config", "user.email", "test@example.com"); G(dir, "config", "commit.gpgsign", "false"); }

    [TestMethod]
    public void A_real_repository_is_read_folder_by_folder()
    {
        if (!Git.Available) Assert.Inconclusive("git is not installed");
        string home = Temp("read"), dir = home + "\\work", plain = Temp("plain"); Directory.CreateDirectory(dir);      // (in a folder of its own: the one above is read, too)
        try
        {
            G(dir, "init"); Who(dir);
            Directory.CreateDirectory(dir + "\\d"); File.WriteAllText(dir + "\\a.txt", "1"); File.WriteAllText(dir + "\\e.txt", "1"); File.WriteAllText(dir + "\\d\\b.txt", "1"); File.WriteAllText(dir + "\\.gitignore", "ig.txt\n");
            G(dir, "add", "-A"); G(dir, "commit", "-m", "first");
            File.WriteAllText(dir + "\\a.txt", "2"); File.WriteAllText(dir + "\\new.txt", "1"); File.WriteAllText(dir + "\\d\\c.txt", "1"); File.WriteAllText(dir + "\\ig.txt", "1");

            var top = Git.Read(dir)!;
            Assert.AreEqual(GitMark.Changed, top.Of("a.txt")); Assert.AreEqual(GitMark.New, top.Of("new.txt")); Assert.AreEqual(GitMark.Clean, top.Of("e.txt"));
            Assert.AreEqual(GitMark.Changed, top.Of("d")); Assert.AreEqual(GitMark.None, top.Of("ig.txt")); Assert.AreEqual(GitMark.None, top.Of(".git")); Assert.AreEqual(3, top.Changes);
            var d = Git.Read(dir + "\\d")!;
            Assert.AreEqual(GitMark.Clean, d.Of("b.txt")); Assert.AreEqual(GitMark.New, d.Of("c.txt")); Assert.AreEqual(3, d.Changes);      // (the count is of the whole repository)
            Assert.IsNull(Git.Read(plain));

            // a repository inside a repository, and one in a folder that is no repository: the folder shows what is in it
            var inner = dir + "\\inner"; Directory.CreateDirectory(inner); G(inner, "init"); Who(inner); File.WriteAllText(inner + "\\f.txt", "1"); G(inner, "add", "-A"); G(inner, "commit", "-m", "x");
            Assert.AreEqual(GitMark.Clean, Git.Read(dir)!.Of("inner"));      // (the repository around it would call it new)
            File.WriteAllText(inner + "\\g.txt", "1"); Assert.AreEqual(GitMark.Changed, Git.Read(dir)!.Of("inner"));
            var outer = Git.Read(Path.GetDirectoryName(dir)!);      // not a repository, but it holds one
            Assert.IsNotNull(outer); Assert.IsFalse(outer!.InRepo); Assert.AreEqual(GitMark.Changed, outer.Of(Path.GetFileName(dir)));
        }
        finally { Rm(home); Rm(plain); }
    }

    [TestMethod]
    public void Commit_covers_only_what_was_asked_for()
    {
        if (!Git.Available) Assert.Inconclusive("git is not installed");
        string bare = Temp("bare2"), a = Temp("scope") + "\\work";
        try
        {
            G(bare, "init", "--bare"); G(Path.GetDirectoryName(a)!, "clone", bare, a); Who(a);
            Directory.CreateDirectory(a + "\\x"); Directory.CreateDirectory(a + "\\y");
            foreach (var f in new[] { "x\\1.txt", "x\\2.txt", "y\\1.txt", "top.txt" }) File.WriteAllText(a + "\\" + f, "a");
            Assert.IsTrue(Git.CommitAndPush(a, "first", false).Ok);
            File.WriteAllText(a + "\\x\\1.txt", "b"); File.Delete(a + "\\x\\2.txt"); File.WriteAllText(a + "\\x\\new.txt", "n");      // in x: changed, deleted, new
            File.WriteAllText(a + "\\y\\1.txt", "b"); File.WriteAllText(a + "\\y\\new.txt", "n"); File.WriteAllText(a + "\\top.txt", "b");
            G(a, "add", "top.txt");      // staged by the user, but not asked for
            Assert.AreEqual(3, Git.Look(a, new[] { a + "\\x" })!.Changes); Assert.AreEqual(1, Git.Look(a, new[] { a + "\\y\\new.txt" })!.Changes); Assert.AreEqual(6, Git.Look(a, new[] { "." })!.Changes);
            var r = Git.CommitAndPush(a, "x only", true, new[] { a + "\\x" }); Assert.IsTrue(r.Ok, r.Text);
            var left = Git.Run(a, new[] { "status", "--porcelain=v1" }).Out;
            Assert.IsFalse(left.Contains("x/")); StringAssert.Contains(left, "y/1.txt"); StringAssert.Contains(left, "?? y/new.txt"); StringAssert.Contains(left, "M  top.txt");      // what was not asked for is as it was
            Assert.AreEqual("x only", Git.Run(bare, new[] { "log", "-1", "--format=%s" }).Out.Trim()); Assert.AreEqual(0, Git.Read(a)!.Ahead);
            Assert.IsTrue(Git.CommitAndPush(a, "the rest", true, new[] { a + "\\y\\new.txt" }).Ok);
            // a commit that is not pushed makes the repository folder (as seen from above) not at rest; the branch is known there
            G(a, "add", "-A"); G(a, "commit", "-m", "tidy"); Assert.IsTrue(Git.CommitAndPush(a, null, true).Ok);      // (nothing left over now)
            var above = Path.GetDirectoryName(a)!; var branch = Git.Read(a)!.Branch;
            Assert.AreEqual(GitMark.Clean, Git.Read(above)!.Of("work")); Assert.AreEqual(branch, Git.Read(above)!.NestedOf("work")?.Branch); Assert.IsNull(Git.Read(above)!.NestedOf("nothing")?.Branch);
            File.WriteAllText(a + "\\y\\late.txt", "l"); G(a, "add", "-A"); G(a, "commit", "-m", "local only");
            Assert.AreEqual(GitMark.Changed, Git.Read(above)!.Of("work")); Assert.AreEqual(0, Git.Read(a)!.Changes);
            Assert.IsTrue(Git.CommitAndPush(a, null, true).Ok); Assert.AreEqual(GitMark.Clean, Git.Read(above)!.Of("work")); Assert.IsTrue(Git.Run(bare, new[] { "ls-tree", "-r", "--name-only", "HEAD" }).Out.Contains("y/new.txt"));
        }
        finally { Rm(bare); Rm(Path.GetDirectoryName(a)!); }
    }

    [TestMethod]
    public void Restore_takes_changed_items_back_to_the_last_commit()
    {
        if (!Git.Available) Assert.Inconclusive("git is not installed");
        var dir = Temp("restore");
        try
        {
            G(dir, "init"); Who(dir); G(dir, "config", "core.autocrlf", "false");
            Directory.CreateDirectory(dir + "\\d");
            foreach (var f in new[] { "m.txt", "s.txt", "del.txt", "d\\x.txt", "other.txt", "p[1].txt", "p1.txt" }) File.WriteAllText(dir + "\\" + f, "a");
            G(dir, "add", "-A"); G(dir, "commit", "-m", "first");
            File.WriteAllText(dir + "\\m.txt", "b"); File.WriteAllText(dir + "\\s.txt", "b"); G(dir, "add", "s.txt"); File.WriteAllText(dir + "\\s.txt", "c");      // changed, and staged and changed again
            File.WriteAllText(dir + "\\added.txt", "n"); G(dir, "add", "added.txt"); File.Delete(dir + "\\del.txt"); File.WriteAllText(dir + "\\d\\x.txt", "b"); File.WriteAllText(dir + "\\d\\u.txt", "u"); File.WriteAllText(dir + "\\other.txt", "b");
            var r = Git.Restore(dir, new[] { dir + "\\m.txt", dir + "\\s.txt", dir + "\\added.txt", dir + "\\del.txt", dir + "\\d" });
            Assert.IsTrue(r.Ok, r.Text);
            Assert.AreEqual("a", File.ReadAllText(dir + "\\m.txt")); Assert.AreEqual("a", File.ReadAllText(dir + "\\s.txt")); Assert.IsTrue(File.Exists(dir + "\\del.txt")); Assert.AreEqual("a", File.ReadAllText(dir + "\\d\\x.txt"));
            Assert.IsFalse(File.Exists(dir + "\\added.txt"));      // it was only added
            Assert.IsTrue(File.Exists(dir + "\\d\\u.txt")); Assert.AreEqual("b", File.ReadAllText(dir + "\\other.txt"));      // what was not asked for stays
            File.WriteAllText(dir + "\\p[1].txt", "b"); File.WriteAllText(dir + "\\p1.txt", "b");      // a name is not a pattern
            Assert.IsTrue(Git.Restore(dir, new[] { dir + "\\p[1].txt" }).Ok); Assert.AreEqual("a", File.ReadAllText(dir + "\\p[1].txt")); Assert.AreEqual("b", File.ReadAllText(dir + "\\p1.txt"));
            var here = Git.Read(dir)!; Assert.AreEqual(GitMark.Changed, here.Of("other.txt")); Assert.IsTrue(here.AnyToRestore);
            Assert.IsTrue(Git.Restore(dir, new[] { "." }).Ok); Assert.AreEqual("a", File.ReadAllText(dir + "\\other.txt")); Assert.AreEqual(GitMark.Clean, Git.Read(dir)!.Of("other.txt"));
            Assert.IsFalse(Git.Restore(dir, new[] { dir + "\\d\\u.txt" }).Ok);      // new files are not git's to restore
        }
        finally { Rm(dir); }
    }

    [TestMethod]
    public void Repositories_inside_stay_out_of_a_commit()
    {
        if (!Git.Available) Assert.Inconclusive("git is not installed");
        string bare = Temp("bare3"), a = Temp("outer") + "/work";
        void Repo(string dir, bool commit) { Directory.CreateDirectory(dir); G(dir, "init"); Who(dir); if (!commit) return; File.WriteAllText(dir + "/f.txt", "1"); G(dir, "add", "-A"); G(dir, "commit", "-m", "x"); }
        try
        {
            G(bare, "init", "--bare"); G(Path.GetDirectoryName(a)!, "clone", bare, a); Who(a); File.WriteAllText(a + "/a.txt", "1"); Assert.IsTrue(Git.CommitAndPush(a, "first", false).Ok);
            Repo(a + "/in [1]", true); Repo(a + "/empty", false); Repo(a + "/new/deep", true);      // an odd name, one without a commit (git would refuse to add it), one further down
            Assert.AreEqual(1, Git.Read(a)!.Changes);      // only "new"; that nothing else is in it shows when it is looked at
            var none = Git.Look(a, new[] { "." })!; Assert.AreEqual(0, none.Changes); CollectionAssert.AreEquivalent(new[] { "in [1]", "empty", "new/deep" }, none.Inner);
            File.WriteAllText(a + "/a.txt", "2"); File.WriteAllText(a + "/new/n.txt", "1");
            var now = Git.Look(a, new[] { "." })!; Assert.AreEqual(2, now.Changes);
            var r = Git.CommitAndPush(a, "second", true, new[] { "." }, now.Inner); Assert.IsTrue(r.Ok, r.Text);
            Assert.AreEqual("a.txt\nnew/n.txt", Git.Run(bare, new[] { "ls-tree", "-r", "--name-only", "HEAD" }).Out.Trim());
            Assert.AreEqual(GitMark.Clean, Git.Read(Path.GetDirectoryName(a)!)!.Of("work"));      // at rest, although they are in there
            // a folder below that has one, asked for from there
            File.WriteAllText(a + "/new/n.txt", "2"); now = Git.Look(a + "/new", new[] { "." })!; Assert.AreEqual(1, now.Changes); Assert.AreEqual("new/deep", now.Inner.Single());
            r = Git.CommitAndPush(a + "/new", "third", true, new[] { "." }, now.Inner); Assert.IsTrue(r.Ok, r.Text); Assert.AreEqual(0, Git.Read(a + "/new")!.Changes);
        }
        finally { Rm(bare); Rm(Path.GetDirectoryName(a)!); }
    }

    [TestMethod]
    public void Commit_push_and_pull_between_two_copies()
    {
        if (!Git.Available) Assert.Inconclusive("git is not installed");
        string bare = Temp("bare"), a = Temp("a") + "\\work", b = Temp("b") + "\\work";
        try
        {
            G(bare, "init", "--bare");
            G(Path.GetDirectoryName(a)!, "clone", bare, a); Who(a);
            File.WriteAllText(a + "\\one.txt", "1");
            Assert.IsTrue(Git.CommitAndPush(a, "one", hasUpstream: false).Ok);      // the first push publishes the branch
            Assert.AreEqual(0, Git.Read(a)!.Changes);
            G(Path.GetDirectoryName(b)!, "clone", bare, b); Who(b);
            File.WriteAllText(a + "\\two.txt", "2");
            var pushed = Git.CommitAndPush(a, "two", hasUpstream: true); Assert.IsTrue(pushed.Ok, pushed.Text);
            G(b, "fetch"); Assert.AreEqual(1, Git.Read(b)!.Behind);      // b is behind by one
            var pulled = Git.Pull(b); Assert.IsTrue(pulled.Ok, pulled.Text);
            Assert.IsTrue(File.Exists(b + "\\two.txt"));
            // nothing to commit: only what is waiting goes up
            File.WriteAllText(b + "\\three.txt", "3"); G(b, "add", "-A"); G(b, "commit", "-m", "three");
            Assert.AreEqual(1, Git.Read(b)!.Ahead); Assert.IsTrue(Git.CommitAndPush(b, null, true).Ok); Assert.AreEqual(0, Git.Read(b)!.Ahead);
            // a failure says why, and a failed commit pushes nothing
            File.WriteAllText(b + "\\four.txt", "4"); G(b, "config", "user.useConfigOnly", "true"); G(b, "config", "user.name", ""); G(b, "config", "user.email", "");
            var bad = Git.CommitAndPush(b, "four", true); Assert.IsFalse(bad.Ok); StringAssert.Contains(bad.Text, "Nothing was pushed");
        }
        finally { foreach (var d in new[] { bare, Path.GetDirectoryName(a)!, Path.GetDirectoryName(b)! }) Rm(d); }
    }
}
