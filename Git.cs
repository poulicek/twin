using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
namespace Twin;

internal enum GitMark { None, Clean, Changed, New, Conflict }

// What git says about one folder: for each item in it whether it is unchanged, changed, new (not tracked yet) or in conflict, and where the branch stands.
// Items git does not know (or ignores) have no mark. A folder is changed when anything inside it is.
internal sealed class GitState
{
    public string Branch = "", Upstream = "";
    public int Ahead, Behind;
    public int Changes;      // in the whole repository (Git.Look: in what was asked for)
    public readonly List<string> Inner = new();      // repositories inside this one that it does not know ("a/b"): not part of it, never committed
    public bool HasConflict;
    public bool AtRoot;      // the folder is the top of the repository
    public bool InRepo;      // the folder is in a repository (else only folders that are repositories themselves have a mark)
    private readonly Dictionary<string, GitMark> _marks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _tracked = new(StringComparer.OrdinalIgnoreCase);

    public GitMark Of(string name) => _nested.TryGetValue(name, out var n) ? n.Mark : Own(name);
    private GitMark Own(string name) => _marks.TryGetValue(name, out var m) ? m : _tracked.Contains(name) ? GitMark.Clean : GitMark.None;

    // What this repository could commit or restore: for a repository folder in it, that is not what is in there, only what git makes of it (a submodule on another commit).
    public bool ToCommit(string name) => Own(name) is GitMark.Changed or GitMark.New or GitMark.Conflict;
    public bool ToRestore(string name) => Own(name) == GitMark.Changed && !_nested.ContainsKey(name);
    public bool AnyToCommit => _marks.Keys.Any(ToCommit);
    public bool AnyToRestore => _marks.Keys.Any(ToRestore);

    public string Summary => Branch + (Ahead > 0 ? $" ↑{Ahead}" : "") + (Behind > 0 ? $" ↓{Behind}" : "");

    public static string Text(GitMark m) => m switch
    {
        GitMark.Clean => "Unchanged",
        GitMark.Changed => "Changed",
        GitMark.New => "New, not tracked",
        GitMark.Conflict => "Merge conflict",
        _ => "",
    };

    // status = `git status --porcelain=v1 -z -b` of the whole repository, prefix = where the folder is in it ("" = the top, else "a/b/"),
    // tracked = the names in the folder as of the last commit, isRepo = is this untracked folder ("a/b", from the top) a repository of its own?
    internal static GitState Parse(string status, string prefix, IEnumerable<string> tracked, Func<string, bool>? isRepo = null)
    {
        var s = new GitState { InRepo = true, AtRoot = prefix.Length == 0 };
        foreach (var t in tracked) if (t.Length > 0) s._tracked.Add(t);
        var rec = status.Split('\0');
        for (int i = 0; i < rec.Length; i++)
        {
            var r = rec[i];
            if (r.StartsWith("## ")) { s.Branch_(r[3..]); continue; }
            if (r.Length < 4) continue;
            string xy = r[..2], path = r[3..];
            if (xy == "!!") continue;
            if (xy[0] is 'R' or 'C' || xy[1] is 'R' or 'C') i++;      // the old name follows
            if (xy == "??" && path.EndsWith('/') && isRepo?.Invoke(path[..^1]) == true) { s.Inner.Add(path[..^1]); continue; }
            s.Changes++;
            var mark = xy == "??" ? GitMark.New : xy.Contains('U') || xy is "AA" or "DD" ? GitMark.Conflict : GitMark.Changed;
            if (mark == GitMark.Conflict) s.HasConflict = true;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = path[prefix.Length..];
            if (rest.Length == 0) continue;
            int slash = rest.IndexOf('/');
            if (slash < 0) s.Raise(rest, mark);
            else s.Raise(rest[..slash], slash == rest.Length - 1 && mark == GitMark.New ? GitMark.New : mark == GitMark.Conflict ? GitMark.Conflict : GitMark.Changed);
        }
        return s;
    }

    // A folder that is a repository of its own shows what is in it, not what the repository around it makes of the folder (new, or changed as a submodule).
    // (a repository folder: unchanged, unless something in it changed or commits wait to be pushed)
    internal void SetNested(string name, GitMark m, GitState inner) => _nested[name] = (m, inner);
    private readonly Dictionary<string, (GitMark Mark, GitState State)> _nested = new(StringComparer.OrdinalIgnoreCase);
    public GitState? NestedOf(string name) => _nested.GetValueOrDefault(name).State;      // the state of the item, when it is a repository of its own

    private void Raise(string name, GitMark m)
    {
        static int Rank(GitMark x) => x switch { GitMark.Conflict => 3, GitMark.Changed => 2, GitMark.New => 1, _ => 0 };
        if (!_marks.TryGetValue(name, out var old) || Rank(m) > Rank(old)) _marks[name] = m;
    }

    // "main...origin/main [ahead 1, behind 2]", "main", "No commits yet on main", "HEAD (no branch)"
    private void Branch_(string line)
    {
        if (line.StartsWith("No commits yet on ")) { Branch = line["No commits yet on ".Length..]; return; }
        if (line.StartsWith("HEAD (no branch)")) { Branch = "detached"; return; }
        var info = Regex.Match(line, @" \[(.*)\]$");
        var head = info.Success ? line[..info.Index] : line;
        var parts = head.Split("...", 2);
        Branch = parts[0]; Upstream = parts.Length > 1 ? parts[1] : "";
        if (Regex.Match(info.Groups[1].Value, @"ahead (\d+)") is { Success: true } a) Ahead = int.Parse(a.Groups[1].Value);
        if (Regex.Match(info.Groups[1].Value, @"behind (\d+)") is { Success: true } b) Behind = int.Parse(b.Groups[1].Value);
    }
}

// The git of this PC (Git for Windows), run as a program; nothing happens when it is not installed.
internal static class Git
{
    public static string? Exe = Find();
    public static bool Available => Exe != null;

    private static string? Find()
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Concat(new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd"),
        });
        foreach (var d in dirs)
            try { var f = Path.Combine(d.Trim('"'), "git.exe"); if (d.Length > 0 && File.Exists(f)) return f; } catch { }
        return null;
    }

    // Runs git in `dir`. Nothing may ask on a console (there is none): a missing sign-in fails instead of hanging. Reading never locks the repository.
    public static (int Code, string Out, string Err) Run(string dir, IEnumerable<string> args, int timeoutMs = 20000, bool reading = true)
    {
        if (Exe == null) return (-1, "", "Git is not installed");
        var psi = new ProcessStartInfo(Exe)
        {
            WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        if (reading) psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        try
        {
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-2, "", "Git did not answer in time"); }
            return (p.ExitCode, o.GetAwaiter().GetResult(), e.GetAwaiter().GetResult());
        }
        catch (Exception ex) { return (-1, "", ex.Message); }
    }

    // Is there a .git in this folder or above it? (looked for in the file system: asking git costs a process)
    private static bool InsideRepo(string dir)
    {
        try { for (var d = dir; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d)) if (Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git"))) return true; }
        catch { }
        return false;
    }

    // The state of the repository around `dir`, null when `dir` is not in one (or git cannot say).
    public static GitState? Read(string dir)
    {
        if (Exe == null) return null;
        try
        {
            var nested = Task.Run(() => Nested(dir));
            if (!InsideRepo(dir))      // no process for the many folders that are not in a repository
            {
                var only = nested.GetAwaiter().GetResult(); if (only.Count == 0) return null;
                var plain = new GitState(); foreach (var (name, (mark, inner)) in only) plain.SetNested(name, mark, inner);
                return plain;
            }
            var prefix = Task.Run(() => Run(dir, new[] { "rev-parse", "--show-prefix" }));
            var status = Task.Run(() => Run(dir, new[] { "status", "--porcelain=v1", "-z", "-b", "--untracked-files=normal" }));
            var tree = Task.Run(() => Run(dir, new[] { "ls-tree", "--name-only", "-z", "HEAD" }));
            var (pc, po, _) = prefix.GetAwaiter().GetResult(); var (sc, so, _) = status.GetAwaiter().GetResult(); var (_, to, _) = tree.GetAwaiter().GetResult();
            var found = nested.GetAwaiter().GetResult();
            var s = pc == 0 && sc == 0 ? GitState.Parse(so, po.Trim(), to.Split('\0'), IsRepo(Top(dir, po.Trim()))) : found.Count > 0 ? new GitState() : null;
            if (s != null) foreach (var (name, (mark, inner)) in found) s.SetNested(name, mark, inner);
            return s;
        }
        catch { return null; }
    }

    private static bool HasGit(string dir) => System.IO.Path.Exists(Path.Combine(dir, ".git"));      // (a file in a submodule)
    private static Func<string, bool> IsRepo(string top) => p => HasGit(Path.Combine(top, p.Replace('/', Path.DirectorySeparatorChar)));
    private static string Top(string dir, string prefix) { foreach (var _ in prefix.Split('/', StringSplitOptions.RemoveEmptyEntries)) dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? dir; return dir; }

    // The folders in `dir` that are repositories of their own (they have a .git), each with its state: changed when anything in it is, else unchanged.
    private static Dictionary<string, (GitMark Mark, GitState State)> Nested(string dir)
    {
        var repos = new List<string>();
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                var g = Path.Combine(d, ".git");
                if (Directory.Exists(g) || File.Exists(g)) repos.Add(d);
                if (repos.Count >= 40) break;
            }
        }
        catch { }
        var found = new System.Collections.Concurrent.ConcurrentDictionary<string, (GitMark Mark, GitState State)>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(repos, new ParallelOptions { MaxDegreeOfParallelism = 6 }, d =>
        {
            var r = Run(d, new[] { "status", "--porcelain=v1", "-z", "-b", "--untracked-files=normal" });
            if (r.Code != 0) return;
            var st = GitState.Parse(r.Out, "", Array.Empty<string>(), IsRepo(d));
            found[Path.GetFileName(d)] = (st.HasConflict ? GitMark.Conflict : st.Changes > 0 || st.Ahead > 0 ? GitMark.Changed : GitMark.Clean, st);      // commits not pushed yet count: the repository is not at rest
        });
        return new Dictionary<string, (GitMark Mark, GitState State)>(found, StringComparer.OrdinalIgnoreCase);
    }

    // What the user is told: what git said, in a few lines.
    private static string Said((int Code, string Out, string Err) r)
    {
        var t = (r.Err.Trim() + "\n" + r.Out.Trim()).Trim();
        return t.Length > 1500 ? t[..1500] + "…" : t.Length == 0 ? $"git stopped with code {r.Code}" : t;
    }

    // A file's name as git has to take it: "[id].tsx" is that file, not a pattern that also takes "d.tsx".
    private static string Literal(string path) => ":(literal)" + path;

    // Takes the paths back to the last commit, in the working folder and in what was staged (what git calls restore); a file that was only added to git is gone.
    // New files that git does not track are not in its power (and not in the paths).
    public static (bool Ok, string Text) Restore(string dir, IEnumerable<string> paths)
    {
        var r = Run(dir, new[] { "restore", "--staged", "--worktree", "--" }.Concat(paths.Select(Literal)), 120000, false);
        return (r.Code == 0, Said(r));
    }

    public static (bool Ok, string Text) Pull(string dir)
    {
        var r = Run(dir, new[] { "pull", "--no-edit" }, 300000, false);
        return (r.Code == 0, Said(r));
    }

    // The state now, counted within these paths only (null = git cannot say). Every new file counts, and repositories inside (Inner) are found at any depth.
    public static GitState? Look(string dir, IEnumerable<string> paths)
    {
        var r = Run(dir, new[] { "status", "--porcelain=v1", "-z", "-b", "--untracked-files=all", "--" }.Concat(paths.Select(Literal)), 60000);
        return r.Code == 0 ? GitState.Parse(r.Out, "", Array.Empty<string>(), _ => true) : null;      // (asked for all files, git names an untracked folder only when it is a repository)
    }

    // What is in `paths` (new files and deletions too; null = the whole repository) is committed with `message` and nothing else (what was staged elsewhere stays staged);
    // inner = repositories inside that stay out (GitState.Inner; git would record them without their contents). No message = nothing to commit. Then every commit of the branch is pushed (git cannot push less); a branch without an upstream is published on origin.
    public static (bool Ok, string Text) CommitAndPush(string dir, string? message, bool hasUpstream, IEnumerable<string>? paths = null, IEnumerable<string>? inner = null)
    {
        var only = (paths?.Select(Literal) ?? new[] { ":/" }).Concat((inner ?? Array.Empty<string>()).Select(p => ":(top,exclude,literal)" + p)).ToList();
        if (message != null)
        {
            var add = Run(dir, new[] { "add", "-A", "--" }.Concat(only), 120000, false);
            if (add.Code != 0) return (false, "Nothing was committed.\n" + Said(add));
            var commit = Run(dir, new[] { "commit", "-m", message, "--" }.Concat(only), 120000, false);
            if (commit.Code != 0) return (false, "Nothing was pushed.\n" + Said(commit));
        }
        var push = Run(dir, hasUpstream ? new[] { "push" } : new[] { "push", "-u", "origin", "HEAD" }, 300000, false);
        return push.Code == 0 ? (true, Said(push)) : (false, (message != null ? "Committed, but the push failed.\n" : "") + Said(push));
    }
}
