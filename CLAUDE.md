# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Twin

Minimal dual-pane file manager for Windows with the default keys of Altap Salamander 4, dark and light mode, full Unicode and quick jumps to system folders.
These notes say what is true now and why. When something changes, change its line here; do not append history (git has it).

## Stack

- .NET 10 WinForms, no packages in the app. TFM `net10.0-windows10.0.17763.0`, single-file framework-dependent win-x64. WFO1000 is suppressed (no designer).
- Build: `dotnet build Twin.csproj -c Release`. Tests: `dotnet test tests/Twin.Tests.csproj -c Release` (give test programs their own TEMP / TMP); one test or class: add `--filter "FullyQualifiedName~Variables_are_filled_in"`. There is no linter.
- A Twin started from `bin\Release` locks that folder: build and test into another one (`-p:OutDir=<other folder>\`, trailing backslash) instead of stopping it.
- Sources are CRLF in a Windows checkout and LF in the repo (git converts); keep each file's line endings when editing.
- Local install: `powershell -NoProfile -ExecutionPolicy Bypass -File Publish.ps1`. In a tool shell of the Claude desktop app, writes to %LOCALAPPDATA% land in a per-package copy; Publish.ps1 goes around it through the admin share.
- Data in `%LOCALAPPDATA%\Twin`: `settings.json`, `online.dat` (OneDrive sign-in, DPAPI), `google.dat` (Google Drive sign-in, DPAPI), `update.log`, `error.log` (unhandled UI errors).
- Use what Windows offers (dialogs, menus, progress window, file operations) before drawing something new.

## Where things belong (read this before adding a feature)

- `MainForm.cs` - the window: two panels, splitter, key handling (`Run`), what each command does (`Do`), menus, one / two panels, start-up. `PaneView.cs` - one panel: one custom double-buffered control that draws the address row, column header, rows, scrollbar and status line, and handles the mouse and the keys of the list. Partial files: `PaneSearch.cs`, `PaneRename.cs`, `PaneDrop.cs`, `PaneBusy.cs`.
- `OnlinePath.cs` also knows `gdrive:` (Google Drive: no mounts besides further accounts, `gdrive:\*name\`; every other segment is a name, so `Leaf` does not trim `?`; names of Drive are shown with `*` as a look-alike, so none can look like an account); `OnlinePath.Is` is true for both, `IsGoogle` tells them apart. The shared code (`Transfer`, `Search`, `FileCommands`, `PaneView`) never asks which service: `OnlineDrive`'s public methods hand a `gdrive:` path to `GoogleDrive` (it is the one place that dispatches; a new one starts there).
- `GoogleDrive.cs` - the Drive API v3 client behind those paths. Drive is id-based: a path is resolved name by name (`Resolve`, answers kept 1 minute in `_known`, all of it forgotten at every change), Google Docs are shown with an Office ending (`Node.Ext`) and downloaded through `export`, delete = trash, a shortcut has its own `Id` (renamed / deleted) and a `Target` (listed / downloaded). Transport, waiting and cancelling are `OnlineDrive`'s (`Http`, `Await`, `Pause`, `Work`); OneDrive <-> Drive goes through a temporary copy (`GoogleDrive.Across`). `GoogleAuth.cs` - its sign-in (PKCE, loopback `127.0.0.1`, client ID and secret from the user's own Google Cloud project in `Settings`, `google.dat`, further accounts `google-<id>.dat`, like `OnlineAuth`; every call takes `who`, null = the first account; the cache of resolved paths is per account). Tested in `tests/GoogleDriveTests.cs`.
- `Native.cs` - Windows calls: known folders, `FileOp`, properties, open with, share, `ShellIcons`. `Places.cs` - system folders, default hot paths, `Resolve` for typed paths (`~`, `%ENV%`, `shell:downloads`, place names, relative, a file -> its folder).
- `Thumbs.cs` - shell thumbnails (`IShellItemImageFactory`, thumbnail-only) loaded in the background; `PaneView.DrawPreview` shows one as a small card by the cursor row after 450 ms, only in the active pane, never with several items marked, for folders, the OneDrive listing or inside an archive. In a synced OneDrive folder the shell first answers WTS_E_EXTRACTIONPENDING (ask again) and gives thumbnails of online-only files without downloading them. Never ask for them on a hidden desktop (GUI checks): OneDrive fails there and Windows remembers the failure for that file, in File Explorer too.
- `Theme.cs` (palettes, fonts, dark title bar and menus; mode "auto" follows Windows live through `Theme.Changed`: a control that keeps colours of its own, like a `TextBox` or `Label`, must set them again there), `Controls.cs`, `DarkDialog.cs`, `NativeMenu.cs`, `HelpDialog.cs` (F1), `HintOverlay.cs` (Ctrl card), `KeyBar.cs`.
- `PaneLocation.cs` - what kind of place a path is (This PC / folder / ZIP / OneDrive) and what follows: parent, root, breadcrumbs, title, listing, can it be watched, why a command is refused. `PaneView.Where` is the panel's location. A new kind of place starts here; do not test path prefixes elsewhere.
- `OnlinePath.cs` - the `onedrive:` path rules (pure text). `OnlineDrive.cs` is only the network client and the opened links.
- `Transfer.cs` - every copy / move with an archive or OneDrive on one side (folder to folder is the shell's, `FileCommands.ShellCopy`): `Plan` fixes the full paths, merges folders, finds `Clashes` and gives a second item of one name "name (2)"; `Run(overwrite)` carries it out and returns what was done, skipped, failed, left, and which local originals to recycle. Only originals whose copy arrived are removed. `FileCommands.Carry` is the one caller with dialogs (one question). OneDrive is behind `Transfer.ICloud` (`OnlineDrive.Cloud`; tests use a folder). Tested in `tests/TransferTests.cs`.
- `Navigation.cs` - where a panel is, goes and was: overlapping reads (the user's wish beats a refresh, refreshes never pile up, `Hold` while a name is typed), Back / Forward (change only when the place opened), start-up fallback, the folder above a deleted one. No window; `PaneView.OnArrived` only shows what came. Something new on disk: `PaneView.Arrived(fullPath, rename)`, never `Navigate(_path, ...)`. `PaneList.cs` - items, order, cursor, marks; an item is known by `PaneList.Key` (folder + name), never by row or bare name.
- `Settings.cs` - change settings only with `Change(s => ...)`: it runs on this window's values and on the file's, under a mutex, so several windows keep each other's places. Damaged file -> `settings.damaged.json`. `--shot` writes nothing (`KeepFile`). `SavedPlaces.cs` - home, hot paths, favorites for every kind of place; a favorite's number is fixed, one that cannot be reached is shown dimmed.
- `RunningWork.cs` - every file command runs inside `_work.Start(what)`; closing the window asks while anything is running (`MainForm.MayClose`); a failure (`Token.Failed`) while it waits keeps the window open and is shown. `ProgressWindow.cs` - Windows' own progress dialog (`#32770`, appears after ~1.5 s, always light) for archive work, with Cancel (`IWorkProgress` / `Meter`).
- `ZipIndex.cs` - the central directory of an archive, read and written by hand. New files go behind the old list, which stays in the archive as a small gap: a stopped or failed add is cut off again, and an add cut off by a crash or a pulled-out drive is undone by `Mend` at the next opening (`ZipOps.OpenRead`, the only way to open an archive). When the add is complete the old end mark is wiped, so `Mend` never cuts a finished archive that was damaged later. An empty archive is overwritten instead (7-Zip takes a file that begins with an end mark for empty). A delete closes the gaps in place and is not protected against a crash (accepted: large archives are not copied).
- `ZipNames.cs` - names in archives that do not say they are UTF-8: UTF-8 when valid, else the OEM code page; two different names never look the same (one file would be lost).
- `Viewport.cs` - which rows are visible: follows the cursor until the user scrolls it away, then a refresh or resize leaves the view alone; wheel (small deltas add up), scrollbar. `PaneView.EnsureVisible` = the cursor moved, `_view.Keep()` = the list changed.
- `FolderWatch.cs` - the folder watcher. It holds its folder, so every rename / move / delete of real items goes through `using (FolderWatch.LetGo(paths))`, otherwise Windows says "Access denied" when the other panel is somewhere below. A panel that is not shown (`PaneView.Away`) is not watched.
- `ShellItems.cs` - paths -> one shell object (menu, share, drag). Windows has no Explorer menu for items of different folders: refused with a message, never made from the first item's folder.
- `RecycleBin.cs` - does the bin really take these items (no bin, switched off, too large, path too long)? `FolderSize.cs` - size of a folder, links not followed. `Promptly.cs` - ask drives in the background, go on after a moment (no `Directory.Exists` / `IsReady` for an arbitrary drive on the UI thread).
- `NewName.cs` - F7: which type a typed name means (a folder unless the ending is exactly a known type), after `Resolve` filled in the variables of `RenameMask` (dates are now, `[C]` is the first free number, `[Name]` (or `[N]`) the suggested name). `NamePatterns`: names with variables are remembered in the settings (`FolderPatterns`, `FilePatterns`, a file one with the ending of its type); the top 3 of each sit above the types, picking one selects its `[Name]`; typing an own name over it still counts as that pattern. Spaces count (`Of` gets the untrimmed text). × on a pattern row (`NewPopup.Forget`) or `Shift+Del` forgets it. Renaming shows the same patterns in `RenamePopup` (`NamePatterns.ForRename` / `Strip` give the item its own extension via `[E]`); `EditSession` merges and remembers them. `Tab` in an editor is taken in `PaneView.ProcessCmdKey` (applies the highlighted variable, never switches the panel). `Shift+F4` uses `Plain`. The default name is never expanded (the session's `_auto`).
- `EditSession.cs` - one use of the inline editor (naming a new item, renaming one item, renaming several with one mask, the address typed in an archive): it owns the text, the selection, what is suggested and picked and what Enter comes to (`Commit` -> `MakeItem` / `RenameOne` / `RenameMany` / `GoTo` / `OpenLink` / `Search` for an address, `Refused` (`KeepOpen` = several items: the editor stays) / `Nothing`, plus the name to remember). No TextBox, list, popup or disk: the taken names, the folders and the clock are given at the start (`NewContext`, `RenameContext`, `AddressContext`). `PaneView` feeds it (`Typed`, `Moved`, `Key`, `PickRow`, `Forget`), draws `View` (`ShowNew`; `_writing` marks the editor being written from the session, its change events are not the user's) and carries out the outcome (`CommitSession`). A new rule starts as a test in `tests/EditSessionTests.cs`.
- `OnlineTransport.cs` - what both services share and neither owns: `Http`, `Wait`, `Config` (the settings), waiting / stopping (`Await`, `Pause`, `Watch`), `CleanName`, `SafeName`, and `OnlineItem` (one item of a transfer). `OnlineTransport.Http / Wait` and `OnlineDrive.Token / Account` (`GoogleDrive.Token / Account`) are replaceable for tests (`tests/OnlineDriveTests.cs`); all tests run with an empty `OnlineAuth.StoreDir`. A drive's ids belong to `OnlineAuth.Id(who)`, new at every sign-in.
- `OnlineAccounts.cs`: the list of online services and their accounts; the places menu (a row per account, *Online accounts* submenu) and signing out are made from it. A further service starts with an entry there; its files still need their own place kind (`PaneLocation`) and client.
- Accounts: `who` = null is the first one (`online.dat`, paths without a mark, so old favorites stay valid), every further one its name (`online-<id>.dat`). Every request carries its account (`OnlineDrive.Address`, made by `Url(path)`); never send one without. A further account cannot be replaced by signing in as somebody else; the first one can.
- `ZipOps.cs` - archives are changed in place (no second copy: large ZIPs) and all or nothing: every source file is opened before the archive is touched. Names differing only in case are the same when adding, separate when deleting / extracting. Extraction checks size and CRC (.NET does not).
- `ZipOps.OpenToChange` has no write buffer on purpose: after a refused write (full disk) a buffer would be written again over the restored list.
- `Native.FileOp` with `recycle`: the bin does not take it (`RecycleBin.Takes`) -> confirmations stay on, so Windows asks before deleting for good (`FOF_WANTNUKEWARNING` alone is ignored together with `FOF_NOCONFIRMATION`; measured).
- `Native.FileOp` never deletes or moves a whole drive, treats `page.htm` and `page_files` as two items (`FOF_NO_CONNECTED_ELEMENTS`), and does the rest when an item has vanished, then throws `Missing` (Windows alone would do nothing and say nothing). A drive has its own short menu in `ShowQuick`.
- `Native.Exact` (used by `PaneView.PathOf`) - "note." exists on disk but Windows would work with "note": such paths get the `\\?\` prefix, which .NET takes literally and the shell refuses (`FileOp` explains; only renaming and deleting for good work). `Transfer.NameThere` cuts such endings off names that arrive in a folder.
- `Native.LoadForShare` - everything bundled in `Twin.exe` that is loaded late must be loaded at the start: after a self-update another file is at its path.
- `OnlineDrive.Watch` - the transfer a thread works on: contents going up or down tell it how far they are and stop when the user cancels; changes on the server (move, delete) are never cut off. Nothing received for 90 s = connection lost.
- Typed text is compared with names by `Search.Same`, never by the user's language (in Czech "ch" is one letter).
- `Renaming.cs` - renaming several items on disk: `Problem` checks by full path, `Run` does all or none (a file in use: the others get their old names back; deepest folders first). `PaneRename.cs` opens the editor, shows the session's popup and renames what Enter comes to. While a name is edited the rows stay put (`PumpSearch` waits) and Enter renames the item the session was opened on, never "the cursor item". Tests: `tests/RenamingTests.cs`.
- `Commands.cs` - one table: command -> keys, what it works on (place / marked items / the one under the cursor), where it cannot run, needs two panels. `Commands.For(cmd, situation)` is the one answer to "can this run here?": yes, not now (menu: greyed), never here (menu: left out, key bar and Ctrl card: dimmed), with the reason a key press shows. Keys (`MainForm.Do`), the menus (`Add` in `ShowQuick`), key bar and Ctrl card all ask it; do not check the place again inside a command. Every cell is a test in `tests/CommandsTests.cs`; a new rule starts there. Search results are no place: nothing is made, pasted or copied into them. Keys for moving, marking and sorting in a list stay in `PaneView.HandleKey`; hot paths and punctuation keys in `MainForm.Run`.
- `Search.cs` - one search: `SearchQuery` (where, text, options; also what Back / Forward keep) and `Search` (Start / Take / Compare / DropGone / Stop): matching, disk crawl, file contents, OneDrive's answers, archives (`ZipOps.Walk`: names of files and folders below the folder shown, with `Content` every file is unpacked in memory up to 64 MB; a hit's `Folder` is relative to the root and `PaneView.ZipEntryOf` gives its name in the archive), order, what is gone. No window needed; `PaneSearch.cs` is only the box, its options and the result list. New search behaviour starts with a test in `tests/SearchTests.cs`. `Ctrl+R` in results searches again (`PaneView.Reload`), `Refresh2` only drops hits that are gone.
- `tests/` - MSTest project (`dotnet test tests/Twin.Tests.csproj -c Release`), run by the release workflow before the build. Twin itself stays without packages.
- `TempCopies.cs` - every temporary copy (`%TEMP%\Twin\open|clip|drag|transfer`): `ToOpen` (read-only, reused while open), `NewFolder`, `CleanUp` (at start and after closing: older than a day, not open, not changed, not on the clipboard; anything that is not read-only in `open` is the user's work and stays). Do not call `Path.GetTempPath` elsewhere. Rules are tested in `tests/TempCopiesTests.cs`; give test programs their own TEMP / TMP.
- `Git.cs` - git as a program (`git.exe` found on PATH / Program Files; nothing happens without it): `Git.Read(dir)` -> `GitState` (a mark for every item of that folder, the branch, ahead / behind), `Pull`, `CommitAndPush`. `GitState.Parse` is pure and tested (`tests/GitTests.cs`, which also runs real repositories in temp folders). `PaneView` asks after every listing in the background (`StartGit`, dropped when the panel moved on) and shows the Git column. Git runs with `GIT_TERMINAL_PROMPT=0` (no console to ask on) and reading with `GIT_OPTIONAL_LOCKS=0` (never blocks the user's own git).
- `GitOffer.cs` - what Git offers in the context menu (`For`: entries, enabled or not, what each works on) and what is asked before a push (`Before`, with the state `Git.Look` reads at that moment; the menu itself is drawn from the last known state and never waits). Pure; every rule is a test in `tests/GitOfferTests.cs`, so a changed rule starts there. `MainForm` only draws the entries and runs them. No Git entries in search results. Repositories inside a repository (`GitState.Inner`) are never committed into it and do not count as its changes; a new folder that holds nothing else still looks new until `Git.Look` (seeing that on every listing would be slow).
- `FolderView.cs` - pictures are opened from a hidden Windows folder view (`IExplorerBrowser`, select, `InvokeVerbOnSelection`): only then does Photos browse the folder with the arrow keys. Opening by path, by shell item or with `Launcher` + `NeighboringFilesQuery` does not do it (measured).
- `GLOSSARY.md` - the words to use: place, search, hit, transfer, online-only file, repository folder.
- `TransferDialog.cs` + `TransferName.cs` - F5 / F6: the other panel's folder is fixed, the field below it is `dirs\name mask`. `Resolve` works folders AND name out for every item with that item as the reference (`[D:yyyyMMdd]` in a folder part = that file's own date, `[C]` its number in the order), so one copy can go to several folders: `FileCommands.CopyMove` does one transfer per distinct folder. Nothing leads out of the folder, two items may not get the same path; the same patterns and `[` list as renaming through `RenamePopup`, Tab takes the variable. `Transfer.Plan(..., names)` and `FileCommands.ShellCopyAs` carry the names; folders below are made first (`OnlineDrive.EnsureFolders`; not inside an archive).
- `FileCommands.cs` - copy / move / delete / compress / extract / clipboard / drop on OneDrive, for all kinds of places. `Clip.cs` - what was cut or copied (Windows clipboard format + the private OneDrive list, valid while its mark is on the Windows clipboard).
- `Diagnostics.cs` - the windowless command-line checks (`--locationtest <out>`, `--onlinetest`, ...); the `--shot` family is in `MainForm`.

## Keys

`Commands.cs` is the list of command keys; F1 and the README show them. The rest:

- In the list (`PaneView.HandleKey`): moving, Insert / Space (on a folder also its size) and the Num keys mark, Ctrl+F3 / F4 / F5 / F6 sort by name / ext / date / size (again = reverse). Esc clears the marks first, then closes the search.
- In `MainForm.Run`: Ctrl+1..9 hot paths (Ctrl+Alt+Shift+n sets one), Ctrl+Shift+1..9 favorites, Ctrl+. = the other panel's folder, Ctrl+; = home, Ctrl+/ or Num / = terminal. Punctuation is matched by the character the key types on the current layout (`Is`), and digits typed with Shift or AltGr stay text (`Types`).
- With one panel, commands that need the other one only say so (`TwoPanels` in `Commands.cs`).

## Behaviour that is easy to break

### Window and start-up

- **First show.** Windows 11 plays the open animation only on a window's first show, so it cannot be prepared invisibly. The show is held until both panels have a list (`ShowWhenReady`, 2.5 s limit); `FillFirstFrame` and `PaintNow` make the first surface dark in time, otherwise it flashes white. Cloaking and hide / re-show were tried and measured: they do not help. `tools/FlashRec` records launches (`BACK=1 out/flashrec.exe <Twin.exe> 300`; white flash = frames above 130; needs an unlocked screen, run it several times).
- **One / two panels.** Ctrl+P is the user's choice (`TogglePanes`, saved); a window narrower than 800 px collapses on its own and comes back from 860 px (`AutoPanes`, not saved). Narrow panels drop columns from the right (`WantedCols`).
- **System dialogs** are centred by `DialogCenter.cs`: cloaked when created, shown after their last move, otherwise they jump.
- **DPI.** Layout is by hand from `DeviceDpi` (`Px`). Fonts are pixel-sized and rebuilt in `OnDpiChangedAfterParent`; never use `Control.Font` for them (WinForms rescales it) and never dispose a font a control still has (crash).
- **Drawing.** Rounded shapes only through `Gfx.FillRound` / `StrokeRound` (`PixelOffsetMode.Half`, otherwise the lower and right edges are cut).

### Panel

- **Listing** comes from `FileSystemEnumerable` on a pool thread, without further disk calls per file.
- **Address and search are one box** (`_sbox`): text that looks like a path (`IsPathText`) goes there, anything else searches. Only archives use the plain `_edit` editor.
- **Inline editor.** Hiding the TextBox raises LostFocus while it is still visible; `_closing` keeps that from cancelling what is being committed.
- **Search options** belong to the panel and start at their defaults for every new search. Exact = the whole name (with contents: the whole line); it is a regular expression when it contains regex characters, else wildcards. Content search skips online-only files and says how many.
- **OneDrive badges** come from file attributes; "syncing" is not visible there. Folders show no such flag, so `DirCloud` looks at their first level in the background. The Status column is shown inside a synced OneDrive folder and in OneDrive, where everything has the cloud.
- **Entering a folder** puts the cursor on "..", going up on the folder just left, Back / Forward on the remembered item.
- **Copies next to the original** are named "name - Copy.ext"; a single one goes straight into renaming.
- **Busy bar** (`PaneView.Busy`): painted once per screen refresh (`DwmFlush` on its own thread); a WinForms timer stuttered.
- **Ctrl card**: appears after 450 ms of Ctrl alone; arrows pick, letting go of Ctrl runs it. Ctrl+Esc cannot cancel it (Windows takes it).

### Shell

- Right-click = Twin's short menu (`ShowQuick`), Shift+right-click / Shift+F10 = the Explorer menu (`ShellMenu.cs`; the owner forwards the menu messages from `WndProc`).
- **Share**: items in a synced OneDrive folder use OneDrive's own menu command, others the WinRT share sheet. `IDataTransferManagerInterop` derives from IUnknown and is called through raw vtable slots.
- **Edit** runs the shell verb "edit", else a normal open, or "Open with" for programs and scripts (`Native.Runs`).
- **Dragging out**: the shell makes the data object (`ShellDrag.cs`); never build a FileDrop list by hand. **Dropping in** is handed to the shell's drop target of the folder under the mouse, so its rules apply; Twin itself refuses moving into the same folder or a folder into itself, and adds files to an open archive.
- `Properties` uses `SHObjectProperties`; ShellExecuteEx fails for the profile folder.

### OneDrive

- `onedrive:\` is the root of the own drive; `onedrive:\*name@example.com\` the drive of a further account; `onedrive:\?Name\` is a folder opened from a sharing link. Links are separate from the own drive and forgotten on exit unless a favorite points into them. Nobody can go up from any of these roots. A link keeps the account it was opened with; all accounts are tried.
- The token goes only to `https://graph.microsoft.com/`; pre-authorised upload / download addresses are fetched without it, HTTPS only.
- Sign-in (`OnlineAuth.cs`): code + PKCE in the default browser, personal accounts, built-in public client id (`OnlineClientId` in the settings overrides it). Start-up never opens a sign-in page. `Gate` is never held while waiting for the browser: the UI thread asks `SignedIn`.
- Search is OneDrive's own (`search(q=...)`): a few requests, whole words or word starts, no wildcards or regex. Searching folder by folder would need too many requests.
- A new file or folder is in the list from the moment it is named (`PaneView._made`), while the request runs and until the server lists it (90 s at most). `OnlineDrive.CreateFile` refuses a taken name; `Upload` replaces.
- Drags carry a private item list for other Twin panels and virtual files for other programs (`OnlineDrag.cs`; a file is downloaded when the target asks, the UI thread waits meanwhile). There is no Share: OneDrive's dialog cannot be opened from outside.

## Checks from the command line

- GUI checks run on a hidden desktop (a program that starts the app there, then `--shot`), never on the user's screen; give them their own TEMP / TMP, and never touch the real clipboard or Recycle Bin. Modal dialogs are captured with their popups by `MainForm.Snap` (extra pictures `<png>.f0.png`, ...) only in a patched copy of the sources; keep such test hooks out of the repo.

- `Twin.exe --shot <png> [--light|--dark] [--size W,H] <left> <right>` opens the window, draws it into a picture (works with a locked screen, too), closes it and writes no settings. More: `--search "q"` (`--nosub`, `--scontent`, `--sexact`), `--addr "text"` (a newline at the end = Enter), `--type "text"`, `--newdir "name"`, `--click x,y`, `--hint`, `--dlg`, `--keybar` (after the paths), `--busytest`, `--drop x,y,keys,commit "file|file"`.
- Without a window (`Diagnostics.cs`), result in a file: `--locationtest`, `--masktest`, `--ziptest`, `--newtypes`, `--onlinetest`, `--authtest` (no network or sign-in needed); `--onlinesearch names|content <q>` needs an existing sign-in (result in `%TEMP%`); `--updatetest <out>` = one real update check that replaces the exe it runs from.
- Several monitors and a live OneDrive account cannot be tested this way.

## Releases and updates

- Public repo `poulicek/twin` (MIT), branch `main`. Commit after each round; push and release only when asked.
- Everything in the repo is about the project only: no personal names, employer, local paths or anecdotes (those go in the git-ignored `CLAUDE.local.md`). Commits use the repo-local identity and the GitHub noreply address.
- Release: raise `<Version>` in `Twin.csproj`, push, push a tag `vX.Y.Z`. The workflow tests, builds `Twin-win-x64.zip` and `Twin-Setup.exe` (`installer/Twin.iss`, per user, installs the .NET runtime when missing) and publishes a **pre-release**. Installed copies get it only after `gh release edit vX.Y.Z --prerelease=false --latest`.
- `Updater.cs` asks for the latest release one minute after start and every 12 h (`AutoUpdate`; Ctrl+Shift+U asks now), checks the SHA-256, renames the running exe to `.old` and puts the new one in its place; it is used from the next start. `InstallerAppId` must match `installer/Twin.iss`.

## Not planned unless asked

Built-in viewer (tried and dropped), directory tree, column resizing, other view modes.

## Agent skills

### Issue tracker

Issues are GitHub Issues of `poulicek/twin`, used through the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Domain docs

Single-context: `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
