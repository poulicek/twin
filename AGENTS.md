# AGENTS.md

Instruction manual for agents working on Twin, a minimal dual-pane file manager for Windows (Altap Salamander 4 keys, dark / light, full Unicode). Keep it short; details live in the linked files.

## Read next

- [ARCHITECTURE.md](ARCHITECTURE.md) - entry points and the module map: where a feature belongs.
- [PROJECT_CONTEXT.md](PROJECT_CONTEXT.md) - behaviour that is easy to break, keys, command-line checks, releases, what is not planned.
- [GLOSSARY.md](GLOSSARY.md) - the words to use. `docs/agents/` - issue tracker (GitHub Issues of `poulicek/twin` through `gh`) and domain docs.

## Rules

- Rules go in a pure module with a test first (`tests/`); `MainForm` / `PaneView` only forward input, draw and call Windows. Do not add a branch to a menu or key handler when a table (`Commands`, `QuickMenu`) owns the rule.
- Keep files small: a class above ~600 lines is split into partial files by concern (see `MainForm.*.cs`, `Pane*.cs`).
- Do not repeat a rule in a second place; ask the module that owns it (`OnlineServices`, `PaneLocation`, `FileRoute`, `ItemPlaces`).
- No packages in the app. Use what Windows offers before drawing something new.
- **Docs are part of the change.** When you add, move, split or remove a module or a behaviour, update its line in ARCHITECTURE.md / PROJECT_CONTEXT.md in the same commit. State what is true now; no history.
- **Every worktree is tried on its own.** Test builds are made with `tools\Test-Build.ps1` from that worktree's branch alone: never merge or combine branches for a build. Merge into `main` only when the user explicitly asks for it.
- **Launch a test build after each round that changes the app**, without being asked: the tests of what changed pass, commit, then `tools\Test-Build.ps1 -Name <short session name> -Launch`. `-Launch` closes the previous test builds of the same worktree, so only the newest stays open; when it warns that one is still open, tell the user and do not kill it.
- **A branch merged into `main` is deleted** right after the merge, as part of it: `git switch --detach` in the worktree that has it checked out, then `git branch -d <branch>` from the `main` checkout (never `-D`: a refusal means it is not merged). Work that goes on in that worktree starts a new branch from `main`. Local branches only; a branch on GitHub is deleted only when asked.
- **A worktree session that has finished its merge into `main` offers to archive itself**, once, as the last step: the merge is done, the branch deleted, nothing is left uncommitted or running (a test build it started is closed first, or named). Archive only on the user's yes.
- **All tests run locally before a release is published**, on the commit that gets the tag, and before the tag is pushed (GitHub only builds and uploads); one that fails stops the release. Otherwise all of them run only when the user asks, not before a commit, a test build or a merge: run just the tests of what you changed and of the functionality it directly affects (`--filter`). A new test is run with them; do not widen the run to be sure, say what was not run.
- A test with a window runs on `UiThread` (`tests/UiThread.cs`: `Run`, `Settle` = all that was posted is done, `Until` = for a timer or the background; no fixed waits), one of the text view through `InWindow` (`tests/TextEditorWindow.cs`). Look for a test that can take the new case before adding a window.
- **A release** follows [docs/agents/release.md](docs/agents/release.md), from merging what is left to the published version, and only when asked.
- Commit after each round; push and release only when asked. Nothing personal in the repo (names, employer, local paths).

## Stack and commands

- .NET 10 WinForms, no packages in the app. TFM `net10.0-windows10.0.17763.0`, single-file framework-dependent win-x64. WFO1000 is suppressed (no designer), WFDEV005 too (`GetData` of the shell's own formats). A build has no warnings: keep it so.
- Build: `dotnet build Twin.csproj -c Release`. Tests: `dotnet test tests/Twin.Tests.csproj -c Release` (give test programs their own TEMP / TMP); that is all of them, before a release or on request (faster: `tools\Test-All.ps1`). Otherwise add `--filter "FullyQualifiedName~TextEditorTests|FullyQualifiedName~Variables_are_filled_in"` (classes or single tests). There is no linter.
- A Twin started from `bin\Release` locks that folder: build and test into another one (`-p:OutDir=<other folder>\`, trailing backslash) instead of stopping it.
- Sources are CRLF in a Windows checkout and LF in the repo (git converts); keep each file's line endings when editing.
- Build to try: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-Build.ps1 -Name <short session name> -Launch`. It goes to `bin\test\<name>\` and shows `[<name>]` in the window title; the installed Twin stays as it is.
- Local install (only when asked to install): `powershell -NoProfile -ExecutionPolicy Bypass -File Publish.ps1`. In a tool shell of the Claude desktop app, writes to %LOCALAPPDATA% land in a per-package copy; Publish.ps1 goes around it through the admin share.
- Data in `%LOCALAPPDATA%\Twin`: `settings.json`, `online.dat` (OneDrive sign-in, DPAPI), `google.dat` (Google Drive sign-in, DPAPI), `update.log`, `error.log` (unhandled UI errors), `recovered\` (edited texts that could not be saved).
- Use what Windows offers (dialogs, menus, progress window, file operations) before drawing something new.


## Agent skills (details)

### Issue tracker

Issues are GitHub Issues of `poulicek/twin`, used through the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Domain docs

Single-context: `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
