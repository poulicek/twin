# Project context

What is true now and why, beyond the code layout ([ARCHITECTURE.md](ARCHITECTURE.md)). Rules for working here: [AGENTS.md](AGENTS.md).

## Keys

`Commands.cs` is the list of command keys; F1 and the README show them. The rest:

- F3 on a file with a thumbnail (picture, video, a kind Windows has a thumbnail handler for, online the service's kinds; not a shortcut, not in an archive) shows its thumbnail (a text file: its text) over the other panel (with one panel over its own) instead of *Open with* (`MainForm.Do` asks the panel first). Esc / F3 / the × goes back; arrows go to the next such file, skipping the others, up to the start or end of the list (the wheel over the picture too). The list stays usable: the view follows the cursor and closes when it is on a file with nothing to show, when the covered panel is taken over (Tab, a navigation there, a drop) or hidden. For a thumbnail the file itself is never opened or downloaded.
- F3 on a `.txt`, `.md` or `.markdown` file (also an online-only one of a synced folder and in OneDrive / Google Drive, which downloads it; not in an archive) shows its text in the same place, in the editor itself (`TextEditor`), from its top. A file that cannot be edited (binary, over the size limit, unreadable) is shown read-only with the reason in the status line, of a too long one the beginning. The wheel and PageUp / PageDown scroll (with one panel Home / End too); the arrows still go from file to file. The × is at the right end of the view's status line (pictures too).
- The shown text is edited in place: a click puts the cursor where it was clicked, Tab from the list (instead of going to the other panel) and the Edit key (`Cmd.Edit`; over a shown text it does not start the other program) put it at the end. A picture cannot be activated: Tab and clicks do nothing. Markdown is edited formatted (`MarkdownStyle`): the text stays the source and only its look changes, the marks (`#`, `**`, backticks, a link's address, list dashes) are hidden except on the cursor's line; tables, rules and `[x]` stay as written. Plain text is pasted into it. All keys then belong to the editor; Esc goes back to the view and the list. It saves itself 0.7 s (online 2 s) after typing stops, on leaving the box, on Ctrl+S, when the cursor moves to another file or the view closes, and Twin waits for it when closing. "Discard changes" (Ctrl+Shift+Z) puts back the very bytes the file had when the file was shown (Ctrl+Z undoes that); moving to another file ends that "since opened".
- Saving never loses or overwrites text: line ends and byte order mark are kept; the file is read before writing (changed by somebody else: not written) and after it (did it take the text); what cannot be saved is copied to `%LOCALAPPDATA%\Twin\recovered`, and the message says where. Not edited: read-only, over 2 MB, not text, or a text that could not be written back as it is.
- In the list (`PaneView.HandleKey`): moving, Insert / Space (on a folder also its size) and the Num keys mark, Ctrl+F3 / F4 / F5 / F6 sort by name / ext / date / size (again = reverse). Esc clears the marks first, then closes the search.
- `Commands.JumpOf` (pure, `tests/JumpKeysTests.cs`), carried out in `MainForm.Run`; Help and the Ctrl card show `Commands.JumpKey`: Ctrl+1..9 hot paths (Ctrl+Alt+Shift+n sets one), Ctrl+Shift+1..9 favorites, Ctrl+. = the other panel's folder, Ctrl+; = home, Ctrl+/ or Num / = terminal. Punctuation is matched by the character the key types on the current layout (`Is`), and digits typed with Shift or AltGr stay text (`Types`).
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
- **Address and search are one box** (`_sbox`): text that looks like a path goes there, anything else searches. Only archives use the plain `_edit` editor; both ask `AddressText.IsPath` (one rule: ".pdf", "~x" or `img_\d+` is a search everywhere; tested in `tests/AddressTextTests.cs`).
- **Inline editor.** Hiding the TextBox raises LostFocus while it is still visible; `_closing` keeps that from cancelling what is being committed.
- **Search options** (subfolders, contents) belong to the panel and start at their defaults for every new search. There is no exact mode: wildcards and regular expressions work as typed (`SearchPattern`), and an expression only adds hits to the literal search, so names with `()` or `[]` are still found. A name search with either in OneDrive / Google Drive reads the folders one by one (their own search knows no patterns), not into Drive shortcuts; contents online are searched by the service, as words. Content search skips online-only files and says how many.
- **OneDrive badges** come from file attributes (`CloudBadge.cs`: `CloudRule.Of` the pure flag rule, `DirCloudCache` over `IDirScan` the folder scans cached per path and listing; `tests/CloudBadgeTests.cs`); "syncing" (blue arrows) is not in the attributes: `SyncState.cs` (`SyncScan`) reads the shell property `System.SyncTransferStatusFlags` in the background, cached like the folder scans, and it beats Local / Pinned. Folders show no such flag, so `DirCloud` looks at their first level in the background. The Status column is shown inside a synced OneDrive folder and in OneDrive, where everything has the cloud.
- **Entering a folder** puts the cursor on "..", going up on the folder just left, Back / Forward on the remembered item.
- **Copies next to the original** are named "name - Copy.ext"; a single one goes straight into renaming.
- **Address bar wipe** (`PaneView.SlideFrom`, `DrawCrumbRow`; the layout and the wipe as numbers: `CrumbLayout`, tested in `tests/CrumbLayoutTests.cs`): when the place changes only the crumbs after the common ones animate, in place: added ones are uncovered from the left, removed ones covered from the right, both (sideways) one after the other; a soft edge, 230 ms, only the bar is repainted. `TextRenderer` obeys a clip only with `TextFormatFlags.PreserveGraphicsClipping`.
- **Busy bar** (`PaneView.Busy`): painted once per screen refresh (`DwmFlush` on its own thread); a WinForms timer stuttered.
- **Ctrl card**: appears after 450 ms of Ctrl alone; arrows pick, letting go of Ctrl runs it. Ctrl+Esc cannot cancel it (Windows takes it).

### Shell

- Right-click = Twin's short menu (`ShowQuick`), Shift+right-click / Shift+F10 = the Explorer menu (`ShellMenu.cs`; the owner forwards the menu messages from `WndProc`).
- **Share**: items in a synced OneDrive folder use OneDrive's own menu command, others the WinRT share sheet. `IDataTransferManagerInterop` derives from IUnknown and is called through raw vtable slots.
- **Edit** runs the shell verb "edit", else a normal open, or "Open with" for programs and scripts (`Native.Runs`).
- **Dragging out**: the shell makes the data object (`ShellDrag.cs`); never build a FileDrop list by hand. **Dropping in** is handed to the shell's drop target of the folder under the mouse, so its rules apply; Twin itself refuses moving into the same folder or a folder into itself, and adds files to an archive (an open one: the folder shown, or the folder row under the mouse; in a folder: a `.zip` row, never the archive onto itself: `PaneView.DropFolder`, `DropTarget.IntoZip`; `..` above the archive's top and file rows count as the folder shown).
- `Properties` uses `SHObjectProperties`; ShellExecuteEx fails for the profile folder.

### OneDrive

- `onedrive:\` is the root of the own drive; `onedrive:\*name@example.com\` the drive of a further account; `onedrive:\?Name\` is a folder opened from a sharing link. Links are separate from the own drive and forgotten on exit unless a favorite points into them. Nobody can go up from any of these roots. A link keeps the account it was opened with; all accounts are tried.
- The token goes only to `https://graph.microsoft.com/`; pre-authorised upload / download addresses are fetched without it, HTTPS only.
- Sign-in (`OnlineAuth.cs`): personal accounts, built-in public client id (`OnlineClientId` in the settings overrides it). Start-up never opens a sign-in page. `Gate` is never held while waiting for the browser: the UI thread asks `SignedIn`.
- `OAuthAccounts.cs` - the accounts and sign-in of both services (`OnlineAuth` and `GoogleAuth` are thin over it, each with an `OAuthProvider`: addresses, scopes, extra fields such as Google's client secret, file prefix, ID-token claims, grant check): code + PKCE in the default browser, loopback listener, refresh tokens DPAPI-protected in `<prefix>.dat` / `<prefix>-<id>.dat`. One rule for both: a renewal is tried 3 times (another window may have signed in to another account meanwhile: then that one is renewed, never a sign-in page); a renewal's answer counts only while the account has the `Id` it was asked with; the file is written at a sign-in and when a new refresh token comes; a sign-in that gives no refresh token fails.
- Search is OneDrive's own (`search(q=...)`): a few requests, whole words or word starts, no wildcards or regex. Searching folder by folder would need too many requests.
- A new file or folder is in the list from the moment it is named (`PendingItems`, pure with an injected clock, tested in `tests/PendingItemsTests.cs`; `PaneView._made` only feeds it and runs the re-ask timer), while the request runs and until the server lists it (90 s at most). `OnlineDrive.CreateFile` refuses a taken name; `Upload` replaces.
- Drags carry a private item list for other Twin panels and virtual files for other programs (`OnlineDrag.cs`; the target reads an online file straight from the network through `ContentStream`, never by way of a temporary copy - only a Google export is taken into memory first; the UI thread waits meanwhile). Files dragged out of an archive are the same virtual files (no private list), each extracted when the target asks (`PaneView.ZipDrag`). There is no Share: OneDrive's dialog cannot be opened from outside.
- Enter on a Word / Excel / PowerPoint file of OneDrive online opens it in Office straight from OneDrive (`OfficeUri`, `OnlineDrive.FileUrl`: a personal OneDrive opens at `https://d.docs.live.net/<drive id>/<path>`; for work the plain web address of the file, else the folder's address plus the name - the website gives viewer pages, which Office rejects), so changes are saved and synchronized there. Without Office (no `ms-word:` handler) or when that fails, and for every other file or service, a read-only temporary copy opens as before.
- A click on the empty part of the list (or its left edge) only activates the panel: the marks stay. The rubber band clears them (unless Ctrl is held) only once the mouse has moved by the drag distance (`PaneView.Mouse.cs`, `tests/BandClickTests.cs`).
- The status bar describes the item under the cursor (type, size, date, then date taken / dimensions / length / camera for media; `PaneView.Props.cs`); on ".." it describes the open folder: its file and folder counts at once, then (with Windows' part) type and date; a folder's size goes last. Marked items show the selection summary instead, drives and an empty list the folder summary. Windows' part (type, media) is appended after the instant text, read for local files only, after a short wait, and never downloads an online-only file. A click on the properties opens Windows' Properties of that item (on ".." of the open folder) wherever `Cmd.Properties` runs, so not in an archive or an online drive (no hover there); a line the window cuts off shows whole in a tooltip, one fact per line, also there.

## Checks from the command line

- GUI checks run on a hidden desktop (a program that starts the app there, then `--shot`), never on the user's screen; give them their own TEMP / TMP, and never touch the real clipboard or Recycle Bin. Modal dialogs are captured with their popups by `MainForm.Snap` (extra pictures `<png>.f0.png`, ...) only in a patched copy of the sources; keep such test hooks out of the repo.

- `Twin.exe --shot <png> [--light|--dark] [--size W,H] <left> <right>` opens the window, draws it into a picture (works with a locked screen, too), closes it and writes no settings. More: `--search "q"` (`--nosub`, `--scontent`), `--addr "text"` (a newline at the end = Enter), `--type "text"`, `--newdir "name"`, `--click x,y`, `--hint`, `--dlg`, `--keybar` (after the paths), `--busytest`, `--drop x,y,keys,commit "file|file"`.
- Without a window (`Diagnostics.cs`), result in a file: `--locationtest`, `--masktest`, `--ziptest`, `--newtypes`, `--onlinetest`, `--authtest` (no network or sign-in needed); `--onlinesearch names|content <q>` needs an existing sign-in (result in `%TEMP%`); `--updatetest <out>` = one real update check that replaces the exe it runs from.
- Several monitors and a live OneDrive account cannot be tested this way.

## Releases and updates

- Public repo `poulicek/twin` (MIT), branch `main`. Commit after each round; push and release only when asked.
- Everything in the repo is about the project only: no personal names, employer, local paths or anecdotes (those go in the git-ignored `CLAUDE.local.md`). Commits use the repo-local identity and the GitHub noreply address.
- Release: raise `<Version>` in `Twin.csproj`, push, push a tag `vX.Y.Z`. The workflow tests, builds `Twin-win-x64.zip` and `Twin-Setup.exe` (`installer/Twin.iss`, per user, installs the .NET runtime when missing) and publishes a **pre-release**. Installed copies get it only after `gh release edit vX.Y.Z --prerelease=false --latest`.
- `Updater.cs` asks for the latest release one minute after start and every 12 h (`AutoUpdate`; Ctrl+Shift+U asks now), checks the SHA-256, renames the running exe to `.old` and puts the new one in its place; it is used from the next start. `InstallerAppId` must match `installer/Twin.iss`.

## Not planned unless asked

Viewing or editing other file kinds than the F3 text files, an editor window of its own, syntax colours, find and replace, directory tree, column resizing, other view modes.
