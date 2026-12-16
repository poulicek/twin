# Twin – project notes for Claude

Minimal dual-pane file manager for Windows, modelled on Altap Salamander 4 (same default keys), dark/light mode,
full Unicode, quick jumps to system folders. Personal-use tool, built 2026-12-14.
Installed copies are published by `Publish.ps1` (local) or the GitHub release workflow (see "Releases and updates"). When running from a Claude desktop tool shell beware of the MSIX AppData redirection (writes to %LOCALAPPDATA% land in a per-package copy; Publish.ps1 uses the admin share to avoid it).

## Stack and layout

- .NET 10 WinForms, no packages. TFM `net10.0-windows10.0.17763.0`, single-file framework-dependent win-x64. WFO1000 suppressed (no designer).
- `PaneView.cs` – the panel: one custom double-buffered control that owns path bar (breadcrumbs, places button, free space),
  column header, virtual owner-drawn rows (TextRenderer/GDI), overlay scrollbar, status line, inline rename / path edit
  (one TextBox overlay), quick search (just type), history, sorting, FileSystemWatcher auto-refresh (400 ms debounce).
  Directory listing = `FileSystemEnumerable` on a pool thread (no extra stat calls), generation counter drops stale loads.
- `MainForm.cs` – two panes + splitter + `KeyBar`; global shortcuts in `Run()`, file ops, places menu, shell context menu.
  `--shot <png> [--light|--dark] [left] [right]` renders the window with DrawToBitmap (screen capture fails when the session is locked).
- `Native.cs` – known folders (Downloads etc.), `SHFileOperation` (copy/move/delete: one native progress dialog, conflict
  prompts, Recycle Bin), properties, `ShellIcons` (extension icons without disk access; exe/lnk/ico/url/scr per file in background).
- `ShellMenu.cs` – real Explorer context menu via IContextMenu/2/3 (owner forwards WM_INITMENUPOPUP etc. from `MainForm.WndProc`).
- `Places.cs` – quick places, hot paths (Ctrl+1..9, Ctrl+Alt+Shift+n sets), `Resolve()` for typed paths (`~`, `%ENV%`, `shell:downloads`, `downloads`, relative, file → its folder).
- `Theme.cs` – palettes, follows the Windows apps theme (`Mode` auto/dark/light, Ctrl+Shift+T cycles), accent from DWM, dark title bar,
  dark native menus via uxtheme ordinals 135/136. `NativeMenu.cs`, `DarkDialog.cs`, `KeyBar.cs`, `Settings.cs` (`%LOCALAPPDATA%\Twin\settings.json`).

## Where things belong (read this before adding a feature)

Older notes below name methods that moved here; this section wins.

- `PaneLocation.cs` - what kind of place a path is (This PC / folder / ZIP / OneDrive Online) and what follows: parent, root, breadcrumbs, title, listing, can it be watched, why a command is refused. `PaneView.Where` is the panel's location. A new kind of place starts here; do not test path prefixes elsewhere.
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
- `NewName.cs` - F7: which type a typed name means (a folder unless the ending is exactly a known type).
- `OnlineDrive.Http / Token / Account / Wait` are replaceable for tests (`tests/OnlineDriveTests.cs`). The own drive's ids belong to `OnlineAuth.Account`, new at every sign-in.
- `ZipOps.cs` - archives are changed in place (no second copy: large ZIPs) and all or nothing: every source file is opened before the archive is touched. Names differing only in case are the same when adding, separate when deleting / extracting. Extraction checks size and CRC (.NET does not).
- `ZipOps.OpenToChange` has no write buffer on purpose: after a refused write (full disk) a buffer would be written again over the restored list.
- `Native.FileOp` with `recycle`: the bin does not take it (`RecycleBin.Takes`) -> confirmations stay on, so Windows asks before deleting for good (`FOF_WANTNUKEWARNING` alone is ignored together with `FOF_NOCONFIRMATION`; measured).
- `Native.FileOp` never deletes or moves a whole drive, treats `page.htm` and `page_files` as two items (`FOF_NO_CONNECTED_ELEMENTS`), and does the rest when an item has vanished, then throws `Missing` (Windows alone would do nothing and say nothing). A drive has its own short menu in `ShowQuick`.
- `Native.Exact` (used by `PaneView.PathOf`) - "note." exists on disk but Windows would work with "note": such paths get the `\\?\` prefix, which .NET takes literally and the shell refuses (`FileOp` explains; only renaming and deleting for good work). `Transfer.NameThere` cuts such endings off names that arrive in a folder.
- `Native.LoadForShare` - everything bundled in `Twin.exe` that is loaded late must be loaded at the start: after a self-update another file is at its path.
- `OnlineDrive.Watch` - the transfer a thread works on: contents going up or down tell it how far they are and stop when the user cancels; changes on the server (move, delete) are never cut off. Nothing received for 90 s = connection lost.
- Typed text is compared with names by `Search.Same`, never by the user's language (in Czech "ch" is one letter).
- `Renaming.cs` - renaming several items on disk: `Problem` checks by full path, `Run` does all or none (a file in use: the others get their old names back; deepest folders first). `PaneRename.cs` is only the editor. While a name is edited the rows stay put (`PumpSearch` waits) and Enter renames the item the editor was opened on (`_rnItem`), never "the cursor item". Tests: `tests/RenamingTests.cs`.
- `Commands.cs` - one table: command -> keys, needs real files / not online, needs two panels. The key handler, key bar, F1 list, Ctrl card and menus read the keys from it, so changing a key is one line. `MainForm.Do(Cmd)` runs a command and applies those rules. Keys for moving, marking and sorting in a list stay in `PaneView.HandleKey`; hot paths and punctuation keys in `MainForm.Run`.
- `Search.cs` - one search: `SearchQuery` (where, text, options; also what Back / Forward keep) and `Search` (Start / Take / Compare / DropGone / Stop): matching, disk crawl, file contents, OneDrive's answers, order, what is gone. No window needed; `PaneSearch.cs` is only the box, its options and the result list. New search behaviour starts with a test in `tests/SearchTests.cs`. `Ctrl+R` in results searches again (`PaneView.Reload`), `Refresh2` only drops hits that are gone.
- `tests/` - MSTest project (`dotnet test tests/Twin.Tests.csproj -c Release`), run by the release workflow before the build. Twin itself stays without packages.
- `TempCopies.cs` - every temporary copy (`%TEMP%\Twin\open|clip|drag|transfer`): `ToOpen` (read-only, reused while open), `NewFolder`, `CleanUp` (at start and after closing: older than a day, not open, not changed, not on the clipboard; anything that is not read-only in `open` is the user's work and stays). Do not call `Path.GetTempPath` elsewhere. Rules are tested in `tests/TempCopiesTests.cs`; give test programs their own TEMP / TMP.
- `GLOSSARY.md` - the words to use: place, search, hit, transfer, online-only file.
- `FileCommands.cs` - copy / move / delete / compress / extract / clipboard / drop on OneDrive, for all kinds of places. `Clip.cs` - what was cut or copied (Windows clipboard format + the private OneDrive list, valid while its mark is on the Windows clipboard).
- `Diagnostics.cs` - the windowless command-line checks (`--locationtest <out>`, `--onlinetest`, ...); the `--shot` family is in `MainForm`.

## Keys (Salamander defaults)

Tab switch panel · Enter open · Backspace / Ctrl+PgUp up · Ctrl+PgDn enter · Ctrl+\ root · Alt+←/→ history · Insert / Space select
(Space on a folder = folder size) · Num + / − / * select, deselect, invert · Ctrl+A all · F2 / Shift+F6 rename · F3 view · F4 edit
(`Settings.Editor`, default notepad) · F5 copy · F6 move · F7 new folder · F8 / Del recycle · Shift+Del permanent · Shift+F7 change directory ·
Alt+F1 / Alt+F2 places menu (left / right) · Ctrl+1..9 hot paths · Ctrl+F3/F4/F5/F6 sort name/ext/date/size (again = reverse) ·
Ctrl+C/X/V + Ctrl/Shift+Ins clipboard · Alt+Enter properties · Ctrl+Shift+C copy paths · Ctrl+U swap panels · Alt+O other panel here ·
Ctrl+R refresh · Ctrl+H hidden on/off · Shift+F10 / Apps / right-click shell menu · Shift+↑/↓ select while moving.

## Round 2 (Win 11 redesign)

- Panes are rounded cards (Mica window, `Theme.Surround` gap colour); `Controls.cs` has ThemedForm/FieldBox/RoundButton; dialogs use them.
- Right-click = fast `NativeMenu` quick menu (`MainForm.ShowQuick`); Shift+right-click / Shift+F10 / "Show more options" = full Explorer menu; Alt+Shift+F10 = folder menu.
- OneDrive: badges from file attributes (online-only cloud, local ring+tick, pinned filled tick; roots in `Places.CloudRoots`), menu items set the attribute (`Native.CloudPin`). "Syncing" state is not exposed by attributes.
- Extra keys: Ctrl+; Documents, Ctrl+. other panel's folder, Ctrl+G, Ctrl+W, Ctrl+F10 compare, Ctrl+P one/two panels, Ctrl+F12 filter,
  Alt+F12 history, Shift+F4 new file, Ctrl+T link target, Num / terminal, F1 help, Shift+A..Z drive. Punctuation keys are matched by typed char (Czech layout).
- Never dispose a Font assigned to a control (that caused the address-bar crash); `Program.cs` logs unhandled UI errors to `%LOCALAPPDATA%\Twin\error.log`.
- `--shot` also takes `--size W,H`, `--click x,y`. Run Publish.ps1 with `powershell -NoProfile -ExecutionPolicy Bypass -File`.

## Round 3

- Splitter: double-click resets to 50 %, drag snaps to centre. Ctrl+; = other panel's folder, Ctrl+. = OneDrive (Documents is in the places menu only).
- Folder icons: known folders + folders flagged ReadOnly/System (desktop.ini) get per-path shell icons (`ShellIcons`, async).
- Right-click on Back/Forward = history list (`PaneView.GoHistory`). Quick menu has Share (WinRT `DataTransferManager` via interop, `Native.Share`) and folders' Open = File Explorer.
- Buttons: 84x28 px design size; focus ring only after keyboard navigation (`ShowFocusCues`), so default buttons don't look focused. Cursor row has a 1 px stroke.

## Round 4

- Key bar is hidden by default (`Settings.ShowKeyBar`, Ctrl+B toggles). Holding Ctrl ~0.5 s shows `HintOverlay` (Ctrl+1..9 folders + common commands); polled by `MainForm.HintTick`, hidden once a real shortcut runs.
- Punctuation shortcuts use `Is(k, ';')` (layout char via MapVirtualKeyEx/ToUnicodeEx + Oem1/Oem3 fallback).
- DPI: panes/KeyBar rebuild fonts in `OnDpiChangedAfterParent`; MainForm re-applies MinimumSize + layout; DarkDialog re-fits after every resize (WinForms resizes after OnDpiChanged). Cannot be tested headless (one monitor).
- `--shot` captures the whole window (use Width/Height, not ClientSize); extra diagnostics `--hint`, `--dlg`. Icon is orange now (`tools\Make-Icon.ps1`).

## Round 5

- Ctrl card is interactive: Ctrl+arrows move the highlight, Ctrl+Enter runs it, hover/click with the mouse (rows carry an `Action`; `MainForm.ShowHint`).
- `Gfx.FillRound` now uses the stroke geometry plus a 1 px outline in the fill colour (edge pixels fully covered; fixed the ragged bottom edge of buttons).

## Round 6

- Real cause of the "cropped" buttons: GDI+ default PixelOffsetMode loses half a pixel at the bottom/right of AA shapes; `Gfx.FillRound/StrokeRound` now use `PixelOffsetMode.Half`.
- F7 = inline new-folder row (`PaneView.BeginNewFolder`, placeholder `Entry.IsNew`); Shift+F7 / Ctrl+G edit the address bar in place. Header right-click = columns menu (`Settings.Columns`, Attr off by default).

## Round 7

- Inline editor bug: hiding the TextBox fires LostFocus while still Visible -> it cancelled the new-folder row mid-commit (then "renamed" the wrong item). `_closing` guard in `PaneView`; test with `--shot x.png --newdir "Name" <leftdir> <right>`.
- Address bar: no Up button; folder icon (own shell icon) instead of cloud; hover shows search + copy-path buttons (favourites: `Settings.Favorites`, Ctrl+D / places menu checkbox; presets own Ctrl+1..9).
- Ctrl card arrow keys go through `PaneView.Intercept` (the pane used to eat Ctrl+arrows).

## Round 8

- Favourites no longer take digit slots: presets keep Ctrl+1..9, favourites are Ctrl+Shift+1..9 (card shows them as ⇧1..9; Ctrl+Alt+Shift+n now sets a preset, places menu lists them); preset folders (`IsPreset`) cannot be favourites.
- Ctrl card: arrows highlight, **releasing Ctrl confirms** (`HintOverlay.Kbd`), first row "Do nothing" is preselected (no Esc); favourite keys are handled in `MainForm.HintKey` (Ctrl+Shift+1..9).
- The address bar's folder icon is the places button (no separate toolbar button); `ShellIcons` keeps the generic icon when a per-item load fails; Properties uses `SHObjectProperties` (ShellExecuteEx gave "Unspecified error" for the profile folder).

## Round 9

- Share (F4, quick menu) = `Native.ShareItems`: finds the shell menu's own Share command (`ShellMenu.InvokeByName`, also inside submenus; OneDrive share for synced files, `Windows.ModernShare` otherwise), falls back to the WinRT share sheet. `Twin.exe --menudump <path> <out.txt>` lists a path's shell menu.
- F4 is Share now; Edit moved to Ctrl+Shift+E, Ctrl+E = show the cursor item in File Explorer (`/select,`) (Shift+F4 new file unchanged). Preset "Home" renamed "User".
- Address bar right side, left to right: copy, home, favourite star (rightmost); all hover-only unless on, one style (`Btn` in `DrawBar`, accent colour when on). Ctrl+D = favourite on/off; deselect all moved to Ctrl+Shift+A. Home = one folder (`Settings.HomePath`, default = user folder), set with the house button, Ctrl+. goes there; clicking it on the home folder resets to the user folder.

- Share root causes: class name length was 56 not 57, and `IDataTransferManagerInterop` derives from IUnknown (not IInspectable) - now called through raw vtable slots 3/4. Non-OneDrive items use the WinRT share sheet (the `Windows.ModernShare` menu verb does not run from IContextMenu); OneDrive items use OneDrive's Share menu command. `--sharetest <path> <out>` diagnostic.
- Ctrl card shows after 450 ms of Ctrl alone (60 ms poll) - the brief "immediate" variant was reverted.

- Ctrl card = N columns (`HintOverlay.Column`): folders, favourites, commands; centred in the window. Quick search marks the typed prefix + caret on the cursor row (`--type "text\b"` diagnostic). Paste into the same folder makes "name - Copy.ext" (`MainForm.CopyName`). Name sort: a name that is a prefix of another comes first (`NameCmp`).

- `HintOverlay` is now an owned borderless NOACTIVATE window (real Opacity): faded 0.28 until mouse hover or keyboard picking. F1 = `HelpDialog` (painted columns, key | meaning). Key bar cells: F1 Help, F2 Rename, F3 View, F4 Share, F5-F8. Esc cannot cancel the card: Ctrl+Esc is the Windows Start-menu shortcut, taken by the OS before the app sees it.

- Ctrl+9 = "This PC" (Place with empty path; Temp moved to the Extra list of the places menu).

- Round 10: address bar has only the copy-path button (hover, rightmost, `_icons` size, text colour). Favorite / Home are checkboxes at the top of the places menu (+ Ctrl+D, Ctrl+. ). Preset "This PC" removed (Temp is Ctrl+9 again). Ctrl card no longer fades (`HintOverlay.Faded = 1`), and refreshes when a favourite is toggled.

## Git

Public repo `poulicek/twin`, branch `main`. Commit after each round.

## In-panel search (merged from the experiment branch)

`PaneSearch.cs` (partial PaneView). Ctrl+F (or text typed in the address bar that is not a path) = search box in the address bar (X closes, filter button = options), the panel becomes the result list (`Entry.Folder` = relative folder, dim after the name). `--search "q"` diagnostic.

- Content search skips online-only files and says how many. Diagnostics `--nosub`, `--scontent`.

- Round 11: Size column is friendly (KB/MB, default); exact bytes = optional "Size in bytes" column (`ColBytes`, setting id `bytes`). A vertical scrollbar gets its own gutter (`PaneView.Gutter`) instead of covering the row frame. Startup: see "Startup flash" below. Esc clears the marked items first, then closes the search.

- Round 12: ZIP browsing (`ZipOps.cs`: a path like `C:\a\b.zip\inner` is a folder; `PaneView.ZipInfo/InZip`, Enter on .zip enters it, files open via temp extract; F5/F6 extract/add, Del removes from the archive; rename/new folder/shell menu/clipboard blocked inside). Alt+F5 compress to ZIP, Alt+F9 extract to folder (quick menu: Compress, Extract here/to folder). Column headers highlight on hover and are left-aligned. Ctrl+9 preset = SharePoint (`Places.SharePoint()`: `~\<organisation>` next to "OneDrive - <organisation>", else registry mount point) when present, otherwise Temp.

- Zip clipboard: Ctrl+C in an archive extracts to a `TempCopies` folder and puts those files on the clipboard (cut = copy); Ctrl+V into an archive adds the files (cut removes the originals to the Recycle Bin). Ctrl+V only navigates for clipboard text when it is non-blank.

- Ctrl card commands are grouped (Navigate / Panel, Files / Archives / Window); a `HintOverlay.Row` with an empty key is a non-selectable group heading. New-folder placeholder row no longer asks the shell for an icon (it used the parent folder's custom icon).

- Search results: Enter opens the item (file runs, folder is entered, the search stays open for files); Ctrl+Enter reveals it in its folder.
- Back / Forward and search results: leaving search results by a navigation (Enter on a folder result, Ctrl+Enter reveal) pushes the search itself (`PaneView.Visit`: folder, `SearchQuery`, cursor item) instead of the root folder; going Back re-runs it and puts the cursor on the item (`Return`), Forward works the same way. History list shows it as `Search "q" in root`; recent-folders history skips it.
- OneDrive badges on folders: folders carry no recall flag we can see (.NET and even Win32 hide the reparse flag of placeholders in this process), so `PaneView.DirCloud` scans the first level in the background: any file needing download = cloud icon, else the tick; Pinned folders come from the attribute. Results are cached per listing (`_dirGen`).
- OneDrive Status column (`ColStatus`, header menu "OneDrive status", on by default; setting `nostatus` in `Settings.Columns` turns it off): between Ext and Size, only when the folder is inside OneDrive (`_inCloud`), not during search results. The cloud badge leaves the file icon while the column is visible (`_statusShown`). Address bar: favourite = filled star, home folder = filled house (`IsFavorite` / `IsHomePath`), menu items "Add to / Remove from favorites", "Set as Home folder".
- System dialogs centred (`DialogCenter.cs`): the shell's `OperationStatusWindow` (progress + replace/skip) is created hidden ~300 ms before it is shown, gets its own position right before showing and its final size just after, so moving it once visible made it jump. A WinEvent hook (process-wide, out of context) cloaks `#32770` / `OperationStatusWindow` windows on create (DWMWA_CLOAK), and 40 ms after the last show/move event centres and uncloaks them. A dialog already visible when the hook sees it is left alone (no jump either way). Timeline measured with a temporary trace of events 0x8000-0x800B.

- F7 = inline name row with a suggestion popup (`NewPopup.cs`, `PaneView.BeginNewItem`, `NewChoice`): folder by default, Up/Down pick ZIP-from-marked / Folder / ShellNew file types (`ShellNew.cs`: registry NullFile / FileName template / Data, plus built-in Text Document, Rich Text, MD because Win 11 no longer registers them); typing an extension narrows the list and picks the first match; a file type typed without extension gets its extension on Enter. `--newtypes <out>` diagnostic lists the types. `NativeMenu.Add` can take an icon.

- F7 with marked items: the default suggestion is a ZIP of them (`ZipOps.CreateAt`, named after the item / folder, typed name is used), the empty-ZIP file type is hidden.

- Address bar: forward button only exists while the forward stack is non-empty and slides in/out (`_fwdT`, `_fwdTimer`, the address box moves with it); history menus list each folder once (`HistoryList` returns raw indices); themed tooltips with shortcuts on the bar buttons (`UpdateTip`).


- One box for address and search (`BeginPathEdit` opens the search box `_sbox` with the path selected when the pane is a real folder; Ctrl+F opens the same box empty; This PC / ZIP / online folders still use the plain `_edit` path editor). Path-looking text (`IsPathText`: `\ / :`, `~`, `%ENV%`, a OneDrive link; not a bare leading dot, so `.pdf` searches; not when the content / exact option is on) never starts a search; Enter goes there (`GoFromBox`), a place name or sub-folder also navigates (`_fromAddr`). A box that only holds an address closes when it loses focus (`_sbox.LostFocus`, unless the mouse is on the bar for its buttons). `--addr "text"` (trailing newline = Enter) tests it.

- Type-ahead with no match + Enter starts an in-panel search with the typed phrase (`HandleKey`, before the Esc/Back quick-search handling).

- Rename with variables (`RenameMask.cs`: [N] [E] [C] [C:3] [C:2:10] [D] [T] [F] [N:U/L/T] [NOW], unknown [x] stays literal; `[E]` empty removes the preceding dot). `PaneRename.cs` + `RenamePopup.cs`: suggestions while a `[` is open (Up/Down highlight, Enter applies), live preview, hint line. F2 with 2+ marked items = multi-rename with one mask (default `[N].[E]`, counter follows the listed order, validation keeps the editor open on problems, two-step rename via temp names when names overlap). `--masktest <out>` diagnostic.

## Version 1.0 (2026-12-15)

Tag `v1.0` (`<Version>` 1.0.0 in Twin.csproj; F1 dialog title shows "Twin 1.0"). Release clean-up: no compiler warnings, no unused
members/parameters/assignments (check: temporary `.editorconfig` with IDE0051/52/59/60 as warnings + `-p:EnforceCodeStyleInBuild=true`),
dead code removed (`NewChoice.Special`, `RowScreenPoint`, `Palette.Header/Line`, unused parameters), `(char)92` literals replaced.
Behaviour fixes in that pass: column-header clicks use the same hit test as the hover (`HeaderAt` -> `SortKeyOf`; the Bytes header
sorts by size and highlights), quick-menu Rename on an unmarked item renames only that item (`BeginRename(marked: false)`) and with
several marked items starts the multi-rename, the address bar's breadcrumbs use the space of the removed search button.
`NativeMenu.AddSubmenu` is unused here but kept (shared component copied between the tray apps).

## Startup flash (solved with the native open animation)

- Win 11 plays the open animation only on a window's **first** show: hide/show, uncloak, or showing off-screen first never animates (measured). So the window cannot be prepared invisibly; the first show's surface must be dark in time.
- `MainForm`: first show held until both panels have a listing (`SetVisibleCore`/`ShowWhenReady`, 2.5 s safety timer); on the first message with the window visible, `FillFirstFrame` fills the whole client area (panel rects included, `GetDCEx` without clip-children) with theme colours; `WM_WINDOWPOSCHANGED`+`SWP_SHOWWINDOW` then paints everything synchronously (`PaintNow`); `WM_ERASEBKGND` paints the surround colour.
- Cause of the old flash: WinForms' WM_ACTIVATE handling (~10 ms) runs after the window is visible but before any erase, and DWM starts the animation from the still-white surface (always on a slow start). Class brush, cloak+uncloak, hide/re-show variants were all tried and measured.
- `tools/FlashRec` = launch recorder: `dotnet build -c Release -o out`, then `BACK=1 [DUMP=dir/f] out/flashrec.exe <Twin.exe> 300` (grey backdrop; prints per-frame mean brightness; fade-in = gradual 128 -> 33, white flash = frames above 130). Needs an unlocked screen; run several launches, the flash is a race.

## Not done yet

Built-in viewer, directory tree (Alt+F10), column resizing, packing, brief/other view modes, per-file icons beyond exe/lnk,
ReadyToRun for faster start. Drag & drop: files can be dragged out of a panel to other windows (`PaneView.DragOut` -> `ShellDrag.cs`: shell data object via `IShellItemArray` + `SHDoDragDrop`, same as Explorer; never hand-build a FileDrop list, `GetFileDropList()` returns a copy); files can be dropped into a panel, see below.

## Gotchas

- `SHFileOperation` runs on a pool thread with the form handle as owner; panes refresh afterwards (and by the watcher).
- Sizes are in bytes with thousands grouping (like Salamander); dates `d MMM yyyy`.
- Fonts are pixel-sized from `DeviceDpi` and rebuilt in `OnDpiChangedAfterParent`; never use `Control.Font` (WinForms rescales it).

- One / two panels (Ctrl+P, also Ctrl+Shift+P, Ctrl card "Window", `Settings.SinglePane`, `MainForm.TogglePanes`; max 2 for now): removing keeps the active panel, the window shrinks/grows by one panel + gap (right panel: window also moves) so the visible panel keeps size and position; Tab and F5/F6 are disabled with one panel. Replaced the old Ctrl+F11 "maximize panel" (`_maxPane` = single mode).
- Narrow panels hide columns from the right (Attr, Time, Date, Bytes, Size, Status, Ext) until the name keeps `Px(260)` (`PaneView.WantedCols`, cached in `_cols` by `Relayout`).
- Auto panels: client width < Px(800) collapses to one panel (not saved), growing the window to >= Px(860) by hand brings it back (also after a Ctrl+P removal; `_lastCw` = growing only) (`MainForm.AutoPanes`, from OnLoad/OnResize; skipped while `TogglePanes` resizes the window). Only Ctrl+P adding a panel opens the active panel's folder (`ShowOther`); auto re-adding keeps each panel's own path/selection. With one panel cross-panel commands (F5/F6, Alt+O, Ctrl+U, Ctrl+;, Ctrl+Alt+n, Ctrl+Shift+arrows, Ctrl+F10, zip "extract to other panel") do nothing. MinimumSize is 360 wide.
- Copies made next to the original (Ctrl+C/Ctrl+V in the same folder, or F5 with one panel = `DuplicateSelected`) produce "name - Copy.ext"; a single copy is selected and goes straight into inline rename (`PaneView.RefreshThenRename` -> `RenameWhenLoaded`, which renames only the cursor item). F6 does nothing with one panel.
- Ctrl card is not shown when it does not fit the window with a margin (`HintOverlay.PlaceIn` returns false: full width + 32 px, height + 32 px). (The F-key bar experiments were reverted: the user meant the Ctrl card by "key bar".)
- F-key bar is all or nothing again (re-applied after the Ctrl-card mix-up): hidden when the full key + label cells plus padding (24 px per cell + 32 px, scaled) do not fit (`KeyBar.FitsFully`, checked in `MainForm.OnLayout`; `_barWanted` = Ctrl+B setting; `--keybar` diagnostic).
- Entering a folder (Enter, Ctrl+PgDn, double-click) always puts the cursor on ".." (`Open` navigates with focus ".."), going up puts it on the folder just left; Back/Forward still restore the remembered cursor (`_lastFocus`).

## Releases and updates

- Public repo `poulicek/twin` (MIT). `Twin.csproj` `<Version>` is the app version; release = push a tag `vX.Y.Z` -> `.github/workflows/release.yml` builds `Twin.exe` (single file, framework-dependent, needs the .NET 10 Desktop Runtime), `Twin-win-x64.zip` and the Inno Setup installer `Twin-Setup.exe` (`installer/Twin.iss`, per-user, one click, installs the runtime if missing) and publishes them as a **pre-release**. Installed copies only update after it is promoted: `gh release edit vX.Y.Z --prerelease=false --latest`.
- `Updater.cs`: asks `GET /repos/poulicek/twin/releases/latest` (never drafts / pre-releases) one minute after start and every 12 h (`Settings.AutoUpdate`, default on; Ctrl+Shift+U checks now). Verifies the zip's SHA-256 (asset digest or `.sha256` asset), renames the running exe to `.old`, puts the new one in its place; the running window is not restarted (message in the active panel: restart Twin to use it). `Updater.CleanUp` deletes `.old`/`.new` at the next start. Log: `%LOCALAPPDATA%\Twin\update.log`. `InstallerAppId` must match `installer/Twin.iss`.
- Everything in the repo must be about the project only: no personal names, employer, local paths or anecdotes (those go in the git-ignored `CLAUDE.local.md`). Commits use the repo-local identity `poulicek` + the GitHub noreply address.
- `Twin.exe --updatetest <out>` = one manual update check, result written to `<out>` (tested end to end by building a 0.9.0 copy into a scratch folder: it downloaded v1.0.0, verified the hash and swapped the exe).
- Search results get a **Path** column (relative folder of each hit, header "Path", `Cols.Path`) when the panel is wide enough: priority right after Size, so Bytes/Date/Time/Attr drop first; the Ext column is not shown for results. Narrow panels keep the dim folder text after the name. Diagnostic `--sexact`.
- Exact option: the whole name (with the contents option: a whole line) must match; a regular expression when it contains regex syntax (`^ $ + ( ) { } | [ ] \`), else `* ?` wildcards. `;` separates alternatives only in a plain name search.

- Search options are three toggle buttons left of the close button (subfolders, contents, exact `.*`; `PaneView._rOpt`, `ToggleSearchOption`); the old options menu is gone. Options are per pane and reset to the defaults (subfolders on, others off) when a search starts (`_keepOptions` keeps them when restoring a search from history); no longer saved in settings.

- Drop target (`PaneDrop.cs`): each panel is a native OLE `IDropTarget` (RegisterDragDrop, not WinForms `AllowDrop`) that forwards to the shell drop target of the folder under the mouse (folder / drive / `..` row, else the open folder), so copy/move/link rules, conflicts and virtual files (Outlook attachments) are the shell's. Own rules: moving into the same folder or a folder into itself is refused, search results only accept drops on folder rows, an open ZIP gets the files added (copy only). `IDropTargetHelper` draws the drag image. Diagnostic: `--shot x.png --drop x,y,keys,commit[,zip to open] "file|file" <dir> <right>` (panel pixels; keys 8 = Ctrl, 32 = Alt), result in `x.png.drop.txt`.

## OneDrive Online (merged into main, not released yet)

- Paths: `onedrive:\folder\file` = the own drive (`onedrive:\` is its root; ids resolved lazily from `/me/drive`); `onedrive:\?Name\folder` = a folder opened from a sharing link (`OnlineDrive.SharedMark`, `?` cannot occur in OneDrive names; mounts live in `Settings.OnlineMounts` for the session, named by OneDrive, `MainForm.OpenOnlineLink`; `Settings.Save` writes only the mounts a favorite points into, so links are forgotten on exit otherwise). `OnlineDrive.Is/Parse/Split/Parent/Join`; `od:` and `/` are accepted when typed. Paths saved in the first layout (`onedrive:\OneDrive\x`) are converted once (`MigrateOld`, `Settings.OnlinePathsV2`). Start-up never signs in: an online folder is restored only while signed in.
- `OnlineDrive.cs` = synchronous Graph client for pool threads (path-addressed `drives/{d}/items/{id}:/rel:`), `Read` (paged children -> `Entry`), CreateFolder/Rename/Delete/`Transfer` (upload: simple PUT <= 4 MiB else upload session in 10 MiB chunks; download: `/content` 302 followed manually without the token; same drive = server-side copy with monitor polling / PATCH move, other drive = via a temp copy). The token is only sent to `https://graph.microsoft.com/`; `Send` refuses anything else (pre-authorised upload/download/monitor addresses are fetched without it, HTTPS only).
- `OnlineAuth.cs` = auth code + PKCE, loopback `HttpListener` (state checked, 3 min), authority `consumers`, scopes `Files.ReadWrite.All offline_access`, client id from `Settings.OnlineClientId` (asked via `AskClientId`, the user registers their own public-client app, never in source). Refresh token DPAPI-protected in `%LOCALAPPDATA%\Twin\online.dat`.
- PaneView: `InOnline`, `Read`/`Parent2`/`GoRoot`/breadcrumbs know the scheme; Enter on a file downloads a temp copy (`OpenOnline`); rename / new folder go through `RenameOnline` / `CreateOnline`; no watcher; `Native.Open` refuses online paths. MainForm: `OnlineTransfer` (F5/F6 with confirm + overwrite check), `DeleteOnline` (Delete on the mount list only forgets a saved link), `OpenOnlineLink`, key block list `OnlineBlocked`, quick menu variant, places menu entry + sign out. Saved panes with an online path start at `onedrive:\` when not signed in (no browser window at start-up). Diagnostic `--onlinetest <out>` (path syntax, no network). Search in online folders (`OnlineDrive.Search`, called from `RunSearch`): OneDrive's own search (Graph `search(q=...)`, folder-wide, a few requests; whole words / word starts, no regex or wildcards, so the exact option is ignored). Name mode narrows the hits with the normal matcher on the name, "subfolders" off keeps only the folder itself, the contents option takes all file hits. Context menu: "Open in browser" / "Open this folder in browser" (`OnlineDrive.WebUrl`, `MainForm.OpenInBrowser`). Ctrl+C / X / V work with online items: copying from OneDrive keeps the list inside Twin (`_onlineClip`, the Windows clipboard is cleared; any later file copy from outside drops it); Ctrl+V into a OneDrive folder takes either that list or local files from the Windows clipboard (`PasteOnline` -> `OnlineDrive.Transfer`, overwrite confirm, cut recycles local sources); into a local folder it downloads. Copy-pasting into the same online folder makes "name - Copy.ext" (`OnlineDrive.Duplicate`, server-side); cut-pasting there does nothing. Drag & drop (`OnlineDrag.cs`): dragging OneDrive items starts `OnlineData`, a hand-written IDataObject with the private format `Twin.OnlineItems` plus virtual files (FileGroupDescriptorW / FileContents; a file is downloaded only when the target asks for its contents, folders are listed when it asks for the descriptors, the UI thread is blocked meanwhile), so Explorer / Outlook etc. can receive them. A Twin panel on OneDrive accepts the private list (move on the server, Ctrl = copy; same folder / folder into itself refused) and local files (upload, Shift = move) via `PaneView.OnlineDropped` -> `MainForm.PasteOnline`; the effect given back to the source is always Copy (Twin deletes local originals itself after the upload). A local panel receiving OneDrive items lets the shell's own folder target read the virtual files (copy). `--onlinedrag <folder> <out>` drops fake items on the shell target of a folder (no network). No Share (OneDrive's sharing dialog cannot be opened from outside; a link-only version was tried and dropped). Not tested against a live account in the sandbox; `--onlinesearch names|content <q>` needs an existing sign-in.
- Tested live: sign-in, listing. The application ID is built in (`OnlineAuth.BuiltInClientId`, public client); `Settings.OnlineClientId` overrides it, The sign-in page opens in the default browser; Esc cancels the wait (`OnlineAuth.CancelSignIn`; `Gate` is never held while waiting, `SignedIn` is asked by the UI thread - holding it during the browser wait froze the app). `--authtest <out>` checks that.
- Busy indicator (`PaneBusy.cs`): `PaneView.Busy(text)` (IDisposable, counted) shows a bar sliding along the status line + the text there, and a centred note while an online list is still empty; used for online listings, download-to-open, rename, new folder, delete, copy / move and opening a link. Start-up with an online folder saved: `PaneView.StartOnline` shows the folder at once as an empty list (indicator on), fills it when OneDrive answers and falls back to Documents if it fails; the window never waits for the network. The bar is painted once per screen refresh (`DwmFlush` on a background thread, position from the elapsed time, only the strip under the status divider is repainted); a WinForms timer stuttered. `--busytest` renders the state and writes the frame intervals to `<shot>.busy.txt`.

- Shortcuts swapped (user request): Ctrl+. = same folder as the other panel, Ctrl+; = Home folder (older notes above say the opposite).

- Keys changed: F3 = Share, F4 = Edit (Ctrl+Shift+E too). Edit runs the shell verb "edit" (the editor Windows has registered for the type), falling back to a normal Open; `Settings.Editor` was removed. The old F3 "view / folder size" is gone (Space still calculates a folder size). Older notes above still say F3 view / F4 share.
- Later: F4 = "Open with…" (`Native.OpenWith` = `SHOpenWithDialog`, the old "openas" verb silently did nothing), Edit stays on Ctrl+Shift+E and in the full Explorer menu but is gone from the quick menu.
- Swapped again: F3 = Open with…, F4 = Share (F3 stays blocked online along with F4).
- F3 on a folder opens it in File Explorer; the quick menu no longer has "Show in File Explorer" for folders (Ctrl+E still works).

## Agent skills

### Issue tracker

Issues are GitHub Issues of `poulicek/twin`, used through the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Domain docs

Single-context: `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
