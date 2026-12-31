# Release

The whole way from finished branches to a published version. Start it only when the user asks for a release. A step that fails stops it; nothing is tagged or promoted past a failure.

1. **Merge what is left.** `git worktree list`, `git branch --no-merged main` (`archive/*` stays) and the status of every worktree. Uncommitted work, or a branch whose session is still at work: ask. Merge with `--no-ff`, then delete the branch (`git branch -d`).
2. **Clean up.** Remove worktrees that are merged and clean (ignored `bin` / `obj` go with them), old test builds in `bin\test`, leftovers of tests. When `git worktree remove` says "Permission denied" (a synced folder marks its folders read-only), clear the attributes and delete the rest by PowerShell, after a look at what is left.
3. **Architecture review.** The skill `mattpocock-skills:improve-codebase-architecture`, on what changed since the last tag first. Check each finding in the code, fix the true ones without asking which, say which were left out and why. No speculative refactors.
4. **Tests, sparingly.** A new test only for a bug that was fixed or a new rule; first look for one that can take the case. While fixing run only the affected ones.
5. **Docs.** ARCHITECTURE.md, PROJECT_CONTEXT.md, README.md and the help card say what is true now.
6. **Version.** `<Version>` in `Twin.csproj`: the middle number for anything new, the last for fixes only. Commit `Version X.Y.Z`.
7. **All tests, on that commit:** `powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-All.ps1` (about a minute). It must end with "All passed". A test that fails is fixed or explained, never skipped; after a fix, all of them again.
8. **Scan.** `git diff vLAST..HEAD` and the commit messages hold nothing personal (names, employer, local paths) and no secrets.
9. **Push.** `git push origin main`, `git tag vX.Y.Z`, `git push origin refs/tags/vX.Y.Z`. Single refs only, never `--all` or `--tags`.
10. **Watch the build of the tag** (`gh run watch <id> --exit-status`). It publishes a pre-release, which no installed copy takes yet.
11. **Check what was published.** Download both files with their `.sha256` and compare; the version of the exe in the zip is X.Y.Z; it starts and draws: `Twin.exe --shot <png> --dark <left> <right>`, and `--light`. Look at both pictures.
12. **Promote.** `gh release edit vX.Y.Z --prerelease=false --latest --notes-file <file>`. The notes are written for users (New / Changed / Fixed), not the list of commits. Then `gh api repos/poulicek/twin/releases/latest` names X.Y.Z. From here on installed copies update themselves.
13. **Leave it tidy.** Downloads and temporary folders deleted, `git status` clean, `main` level with `origin/main`.

A published version is never replaced under the same number: what is wrong with it is fixed in the next one.
