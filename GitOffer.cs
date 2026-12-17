namespace Twin;

internal enum GitVerb { Pull, Push, Restore }

// What a Git command works on: git runs in Dir for these Paths; Name is what the user is told.
internal sealed record GitScope(string Dir, IReadOnlyList<string> Paths, string Name);

internal sealed record GitEntry(GitVerb Verb, string Text, bool Enabled, GitScope Scope);

// What is asked before a push. Commit: the text asks for a message. Push: a yes / no question. Nothing: the text only says so.
internal enum GitStep { Commit, Push, Nothing }
internal sealed record GitQuestion(GitStep Step, string Text);

// What Git offers in the context menu, and what is asked before it is done. No window and no git in here: the menu draws the entries, the commands run their
// scope, and every rule is a test (tests/GitOfferTests.cs).
//   a repository folder (in a list, or ".." in its top folder): the whole repository - pull, push (commit & push when something is not committed)
//   inside a repository: the marked items, or this folder when the menu is for none - commit & push, restore. No pull (it always takes the whole branch)
//   search results: nothing (hits come from anywhere, the state is that of the folder behind them)
internal static class GitOffer
{
    private static readonly string[] All = { "." };

    // repo = the state of `folder`, the one that is shown. up = the menu is for "..", items = what it is for otherwise (none = the folder).
    public static List<GitEntry> For(GitState? repo, string folder, bool results, bool up, IReadOnlyList<Entry> items, Func<Entry, string> pathOf)
    {
        if (repo == null || results) return new();
        if (up && repo.AtRoot) return Whole(repo, new(folder, All, "this repository"));
        if (items.Count == 1 && items[0].IsDir && repo.NestedOf(items[0].Name) is { } inner) return Whole(inner, new(pathOf(items[0]), All, items[0].Name));
        if (!repo.InRepo) return new();

        if (items.Count == 0)
        {
            var here = new GitScope(folder, All, "this folder");
            return new() { new(GitVerb.Push, "Git commit & push this folder…", repo.AnyToCommit, here), new(GitVerb.Restore, "Git restore changes here…", repo.AnyToRestore, here with { Name = "all changes in this folder" }) };
        }
        var send = items.Where(i => repo.ToCommit(i.Name)).ToList(); var back = items.Where(i => repo.ToRestore(i.Name)).ToList();
        return new()
        {
            new(GitVerb.Push, $"Git commit & push {(send.Count == 1 ? $"“{send[0].Name}”" : "selected")}…", send.Count > 0, new(folder, send.Select(pathOf).ToList(), send.Count == 1 ? send[0].Name : $"{send.Count} selected items")),
            new(GitVerb.Restore, "Git restore…", back.Count > 0, new(folder, back.Select(pathOf).ToList(), back.Count == 1 ? back[0].Name : $"{back.Count} items")),
        };
    }

    private static List<GitEntry> Whole(GitState repo, GitScope scope)
    {
        bool commit = repo.Changes > 0;
        var push = commit ? "Git commit & push…" : repo.Ahead > 0 ? $"Git push ({repo.Ahead} to send)…" : "Git push…";
        return new() { new(GitVerb.Pull, $"Git pull ({repo.Branch})", true, scope), new(GitVerb.Push, push, commit || Waiting(repo), scope) };
    }

    private static bool Waiting(GitState repo) => repo.Ahead > 0 || repo.Upstream.Length == 0;      // commits to send, or a branch that is not published yet

    // now = what git says about the scope at this moment (Git.Look); the menu may have been drawn from an older state.
    public static GitQuestion Before(GitState now, GitScope scope)
    {
        string commits = now.Ahead == 1 ? "commit" : "commits", left = LeftOut(now.Inner);
        if (now.Changes > 0)
            return new(GitStep.Commit, $"Commit {now.Changes} {(now.Changes == 1 ? "change" : "changes")} in {scope.Name} ({now.Branch}) and push; nothing else goes into the commit"
                + (now.Ahead > 0 ? $", but the {now.Ahead} earlier unpushed {commits} {(now.Ahead == 1 ? "goes" : "go")} up with it" : "") + "." + left + " Commit message:");
        if (Waiting(now))
            return new(GitStep.Push, $"Nothing to commit in {scope.Name}.{left} Push " + (now.Upstream.Length == 0 ? $"the branch {now.Branch} to origin" : $"the {now.Ahead} unpushed {commits} of {now.Branch}") + "?");
        return new(GitStep.Nothing, $"Git: nothing to commit in {scope.Name}.{left}".TrimEnd('.'));
    }

    private static string LeftOut(IReadOnlyList<string> inner)
    {
        if (inner.Count == 0) return "";
        return $" Not included: {string.Join(", ", inner.Take(3))}{(inner.Count > 3 ? $" and {inner.Count - 3} more" : "")} ({(inner.Count == 1 ? "a repository of its own" : "repositories of their own")}).";
    }
}
