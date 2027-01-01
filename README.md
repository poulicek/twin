# Twin

A minimal dual-pane file manager for Windows 11, modelled on Altap Salamander 4: same default keys, dark / light
mode that follows Windows while it runs (`Ctrl+Shift+T` pins one), full Unicode. Everything is a key press away, and files can be dragged to and from other programs.

## Install

Download **`Twin-Setup.exe`** from the [latest release](https://github.com/poulicek/twin/releases/latest) and run it
(per-user, no administrator rights; it installs the .NET 10 Desktop Runtime first if it is missing).
Twin then keeps itself up to date: it checks the latest release a minute after start and every 12 hours, installs the
new version in the background and tells you to restart it (`Ctrl+Shift+U` checks right now; set `AutoUpdate` to
`false` in `%LOCALAPPDATA%\Twin\settings.json` to turn it off).

## Highlights

- Two panels (or one – `Ctrl+P`; the window follows its width), Tab switches, `F5` / `F6` copy and move to the other
  panel; the dialog shows the other panel's folder (fixed) and a field below it: type folders to add (`Photos\[D]`) and
  the name of the copy (`[Name] [C:2].[E]`, the name is selected first), with the same remembered names and variables as
  renaming (with one panel `F5` duplicates the item and opens its name for editing). The *As ZIP archive* choice in
  the dialog (made before *Copy* / *Move*) packs the items into one new archive of the typed name, from any place (also OneDrive, Google Drive, other archives)
  to any place; a move takes the originals away once the archive has arrived.
- *Skip existing* in the same dialog copies or moves without questions: a file that is there already (same name and content) is skipped, one that only has the same name gets a free number, so nothing is overwritten.
- `F5` / `F6` on `..` with nothing marked copies or moves the files a filter finds in the folder and its subfolders, for instance all *Media files*, sorted into folders by year and month (`[DT:yyyy]\[DT:yyyy-MM]\[Name].[E]`, `[DT]` is the date a picture or video was taken, or else the older of its created and modified dates, `[DC]` always the date created). What arrived is then shown together, pictures and videos as tiles; the same after an import.
- Insert a memory card with photos or videos and Twin offers to import them: into the folder used last (or another one), sorted by year and month, only what is not there yet. `Enter` or one click runs it; the card stays as it is. By hand: `Ctrl+Shift+I`, or right-click the drive. A check box turns the offer off. Windows' own AutoPlay lists "Import photos and videos" with Twin too, also when Twin is closed.
- Cameras and phones connected by USB without a drive letter (MTP / PTP) are listed on This PC and in the places menu: browse them, look at the pictures, search by name, copy files out, and import photos and videos the same way as from a card. They are read-only. A phone has to be unlocked and allow access to its files.
- Rounded cards, Mica window, OneDrive state badges and an optional Status column inside OneDrive folders.
- One box for address and search, like a browser: click the bar (or press Ctrl+F) to type or paste a path, or to search the folder you are in.
  Favourites (`Ctrl+D`, star) and one Home folder (house).
- In-panel search (`Ctrl+F`; in a narrow panel "Search here" in the menu of the address bar, which finds files by name and contents at once) by name or content, with Back returning to the results: words, wildcards, several masks (`*.cs;*.txt`) or a
- Duplicate files: an entry under the empty search box (or type `duplicates:`, `duplicates: *.jpg`) finds files with the same contents below the folder and shows the copies side by side as tiles, or as a list; all but the oldest of each group are marked at once, so `F8` recycles them, and one copy always stays (`Ctrl+Shift+D` marks them again). Files that are only online are never downloaded for it.
  regular expression; on This PC it covers all fixed drives. Online-only OneDrive files are never downloaded for it.
- Browse ZIP archives like folders; compress / extract (`Alt+F5`, `Alt+F9`; no compressing in search results).
- 7z and RAR archives open the same way, read-only: browse, view, search, copy out, extract. Password-protected ones are not supported.
- Nothing is overwritten without asking: one question for the whole copy or move (*Overwrite*, *Skip these*, *Cancel*), also for ZIP archives and OneDrive.
- Longer changes to a ZIP archive show the Windows progress window; *Cancel* leaves the archive as it was. Closing Twin while it copies or packs offers to close when finished.
- Favorites, home and number keys can point to OneDrive and ZIP archives too, and are shared by all open windows.
- A right click on Twin's taskbar button lists the favorites too, and *New text file*, which opens an empty Twinpad.
- `Ctrl+Shift+O` shows the favorites as a folder: `Enter` opens one, `F2` renames it, `Delete` removes it, and files and folders copied (`F5`), pasted or dropped beside its rows are added (dropped on a row, they go into that folder). Editing the list never touches what it points to. `Ctrl+D` adds or removes the selected items, on `..` the folder shown.
- Rename with variables (`[Name]`, `[E]`, `[C:3]`, `[D]`…) for one or many items (`F2`), inline new folder / file
  (`F7` or `Ctrl+Shift+N`) with type suggestions and the same variables: `[D]` is today, `[C:3]` the first free number (`Report [D] [C:3].txt`).
  The three names with variables used most often (for folders and for files) are offered first; picking one selects its `[Name]` to type over; its × (or `Shift+Del`) forgets it. Renaming (`F2`) offers the same names (the item keeps its extension, `[Name] [D].[E]`; `Up` / `Down` walk them) and remembers the ones typed there. `Tab` takes the highlighted variable while naming, it does not switch the panel.
- Hold `Ctrl` for a card of folder jumps (`Ctrl+1`…`9`), favourites and common commands; `F1` lists every key.
- The real Explorer context menu (`Shift+F10`), Share, properties, show in File Explorer (`Ctrl+E`).
- Rest on a file for a moment to see its thumbnail, when Windows has one for it (in synced OneDrive folders also for online-only files, without downloading them; in OneDrive and Google Drive from the service itself, for images, video, PDF and Office files). `Ctrl+Q` (or the last cell of the key bar) switches previews on and off.
- `F3`, the eye at the end of the row under the mouse (or in the corner of a tile) or *Preview* in the right-click menu shows the item large over the other panel, `F3` closes it again; where there is nothing to preview, a button there opens the item. A picture, video or document with a thumbnail is shown without opening or downloading the file itself. An `.epub` book is shown as read-only text. On a `.txt` or `.md` file, online ones too, it shows the text there (formatted as Markdown, with headings, lists and code), scrolled by the wheel and `PageUp` / `PageDown`; `F2` or the pencil edits it, `Ctrl+F2` with the preview enlarged (it saves itself, `Ctrl+Shift+Z` discards the changes, the same key or `Esc` ends the editing). A click on a link in the text opens it (while editing `Ctrl` + click); files and screenshots pasted into a Markdown text are stored in the same folder and linked, pictures and videos with a thumbnail; a link to a file that is not there has an exclamation mark behind it. `Tab` goes between the preview and the list; the button in the preview enlarges it and brings the old size back. `Ctrl+F3` opens the preview enlarged and closes it again; the list beside an enlarged preview is a narrow one of names, in which you go from file to file. Above it you choose *All*, *Text* or *Media*; it begins with the kind of the selected file, texts and media are grouped by the month they were created, and the button *New text file* below the texts starts a new one (its file is made as soon as you write something, give it a title or pick its date): a file shows its preview, `..` under *Media* the pictures and videos of the folder as tiles. Nothing is copied or moved with `F5` / `F6` meanwhile. A double click on the divider makes unequal panels equal; on equal ones it enlarges the preview (opening it if needed), and again takes it back to the size before. Markdown is edited formatted, with `Ctrl+B` / `I` / `K` and the rest in the bar over selected text; `Ctrl+F` finds and `Ctrl+H` replaces in the text; copying gives formatted text for Word or the Markdown itself; *Save as PDF…* (in the `⋮` menu above the text, and in the right-click menu) makes a PDF of it (with Microsoft Edge). List items with more than one line can be folded, item by item or nested lists all to one level (buttons "1 2 … All" below the text, or `Alt+Shift+1…9`, `Alt+Shift+0` for all); a struck-through item folds its sub-items by itself. An item with 🔳 or ✅ in place of its bullet is a task, shown with a check box: while reading, a click on the box completes it (after a question); done tasks are faint and folded. Tables work with OneNote's keys (`Tab` after a word starts one). Misspelt words are underlined while editing, with Windows' own dictionaries of all your languages at once, so a text can mix them; a right click on one offers corrections, ignores it or adds it to the dictionary, and switches the check off. Adding Markdown formatting to a `.txt` (not lists) asks whether to turn it into a `.md` file or make a copy. Any of these previews can be zoomed while it is the active one: `Ctrl` + wheel or the buttons below it, a click on the percentage goes back to 100%; a zoomed picture is moved by dragging or the arrows. The list works as usual meanwhile, folders included (the view is empty when there is nothing to show), `Esc` or the × goes back.
- **Twinpad** is the same text editor in a window of its own, in place of Notepad: `Ctrl+N` opens a new text, *Open in Twinpad* in the `⋮` menu above a shown text moves it there, and *Show in Twin* in Twinpad's menu (or `Ctrl+Shift+F3`) brings it back into Twin. `Ctrl+T` (or *Show as sticky note* in its menu) turns it into a small read-only sticky note, where tasks can still be completed, and back; a tool that keeps windows on top, such as PowerToys, does the same when it pins and unpins it. A new text gets its file when you save it (`Ctrl+S`). *Make Twinpad the default for .txt and .md…* in its menu offers it to Windows as the default editor; the files then have an icon of their own.
- The view button right of the address bar slides in where the folder or the search results hold pictures or videos and shows them as tiles; a favorite remembers that. Tiles are a gallery of just their thumbnails, in rows that follow the shape of each picture, to select (click the circle on a tile, Ctrl / Shift + click, a rubber band, Space), sort (Name / Type / Taken / Size above the tiles; *Taken* = the day a picture or video was taken, or else the older of its created and modified dates, grouped by month), delete, copy and move as usual. Ctrl + wheel changes the size of the tiles, the button again or Backspace goes back, any other place shows the list again. The enlarge button above the tiles, `Ctrl+F3` or a double click on the divider makes them as wide as they can be and turns the other panel into a narrow list of folders to browse through; `F3` there shows one picture large with the files listed beside it, `Esc` goes back step by step.
- Columns drop out from the right when a panel gets narrow; the key bar (`Ctrl+B`) only shows when it fits.

## Git

When [Git for Windows](https://git-scm.com/download/win) is installed, a folder inside a repository gets a **Git** column (hide it in the column menu):
a green tick = unchanged, an amber `!` = changed (a folder: something inside changed), a blue `+` = new, not tracked yet, a red `×` = merge conflict, all in a ring like the OneDrive marks.
A folder that is a repository of its own shows the state of what is in it (amber also when commits wait to be pushed) (also in a folder that is no repository itself).
Ignored items have no mark. The status line shows the branch, how far it is ahead (↑) or behind (↓) its upstream and how many items changed.

Right-click a **repository folder** in the list above it (or the `..` row inside its top folder) for what concerns the whole repository: **Git pull** and **Git push** (it reads **Git commit & push…** when something is
waiting to be committed; a branch without an upstream is published on `origin`).

Inside a repository the context menu has **Git commit & push…** for the marked items, or for everything in the folder and below when nothing is marked (new files and deletions included,
ignored files never): only those are committed, with the message you type, and then pushed (git can only push whole commits, so earlier unpushed ones go too), and **Git restore…** (takes
changed items back to the last commit). A repository inside another one is never committed into it; the question says what is left out. Search results have no Git commands. Git's own message is shown when something goes wrong. Nothing here asks for a password on a console: sign-in goes through Git Credential Manager as usual.

## OneDrive (experimental)

Browse and edit a personal OneDrive through the Microsoft Graph API – nothing is mirrored on disk. Your own drive is the root, so paths look like
`onedrive:\Documents\Reports` and work like any other path: type them in the address bar, add them to the favorites
(Ctrl+D asks for a friendly name), open them in both panels and copy or move (F5 / F6) between a local folder and
OneDrive, or between two online folders (server-side). Browse, open (an Office document opens in Office straight from
OneDrive, any other file as a read-only temporary copy whose changes are not uploaded; a text is edited with F3 and saved
back), rename, create folders, delete (to the OneDrive recycle bin) and copy / move are supported.

- **Several accounts:** *Online accounts › Add OneDrive account…* in the address-bar places menu signs in to one more personal account. Its drive is a root of its own,
  `onedrive:\*name@example.com`, so both can be open side by side and files copied between them. Dragging between two accounts copies (Shift = move).
- **Sharing links:** paste a `https://1drv.ms/...` or `https://onedrive.live.com/...` folder link into the address bar.
  The folder opens at once, named by OneDrive (`onedrive:\?<name>`; a name cannot contain `?` on OneDrive, so it never clashes with a
  folder of your own drive), and is not remembered after Twin closes unless you add it to your favorites.
  Files downloaded from such a link get the Windows "from the internet" mark.
- **Drag and drop:** drag OneDrive items to the other panel (move; Ctrl = copy) or out to Explorer, Outlook and other programs (they are downloaded when dropped); drop local files from Explorer onto a OneDrive panel to upload them.
- **No setup:** Twin ships with its own app registration (a public client, no secret). To use a registration of your own instead, set
  `OnlineClientId` in `settings.json` (*Personal Microsoft accounts only*, *Mobile and desktop applications* redirect URI `http://localhost`).
- **Sign-in:** the browser opens the Microsoft sign-in page (authorization code + PKCE on a short-lived
  loopback listener, no client secret). The refresh token is kept encrypted for your Windows user in
  `%LOCALAPPDATA%\Twin\online.dat` (further accounts: `online-*.dat`); the sign-in token is only ever sent to `graph.microsoft.com`.
  *Online accounts* in the address-bar places menu has a *Sign out of …* for each account, by its name.
- **Search and clipboard:** `Ctrl+F` uses OneDrive's own search (whole words and word starts); `Ctrl+C` / `X` / `V` work between OneDrive and local folders.
- Not available online (yet): share, properties, shell menu, folder sizes and ZIP browsing.

## Google Drive (experimental)

My Drive works like OneDrive does, as paths of the form `gdrive:\Folder\file` (also `gd:/Folder`): address bar, favorites, hot paths, both panels, copy / move (F5 / F6) between
local folders, Drive and OneDrive, rename, new folders and files, delete, drag and drop, `Ctrl+F`, Open in browser. Pick *Google Drive* in the address-bar places menu to sign in.

- **Setup (once):** Google has no ready-made application ID that Twin could ship. In the [Google Cloud console](https://console.cloud.google.com/) make a project, enable the *Google Drive API*, set up
  the OAuth consent screen (add yourself as a test user) and create an *OAuth client ID* of type *Desktop app*. The first sign-in asks for its client ID and secret and keeps them in
  `settings.json` (`GoogleClientId`, `GoogleClientSecret`; for a desktop app the secret is not confidential). Twin asks for the `drive` scope: Google treats it as restricted, so an app in
  testing mode needs its sign-in renewed every 7 days unless the consent screen is published.
- **Sign-in:** like OneDrive's (authorization code + PKCE on a short-lived loopback listener); several accounts: *Online accounts* › *Add Google Drive account…*, each further one is the folder `gdrive:\*name@example.com\` (own root, own *Shared with me* and *Opened by link*; copying between two accounts goes through a temporary copy). The refresh tokens are kept encrypted for your Windows user in
  `%LOCALAPPDATA%\Twin\google.dat` and `google-<id>.dat`; the sign-in token is only ever sent to `www.googleapis.com`. *Online accounts* has *Sign out of …*.
- **What differs from OneDrive:** Google Docs, Sheets and Slides are shown as `.docx`, `.xlsx` and `.pptx` (drawings as `.pdf`) and downloaded in that format; other Google-only items (forms, sites) are listed but
  cannot be downloaded. Delete moves to the Drive trash. Drive allows several items of one name in a folder: Twin uses the first one when you open or change it by path. `/`, `\` and `*` in a name are shown as look-alike characters. Files from *Shared with me* and *Opened by link* get the "from the internet" mark when downloaded, as files from sharing links do on OneDrive.
  Shortcuts show what they point to, but are renamed and deleted as the shortcut. *Shared with me* is a folder of the root (what others shared with you; folders in it open and copy normally, but nothing can be added to the list itself or moved out of it). No shared drives.
- **Folder links:** paste a `https://drive.google.com/drive/folders/...` link into the address bar. The folder opens as an entry of *Opened by link* in the root (`gdrive:\Opened by link\<name>`) and is remembered in `settings.json` (so favorites into it keep working); deleting that entry only forgets the link. It opens with your own Google account (the one of the current panel first, then the others), so a folder must be shared with you or with "anyone with the link" (very old links that need a *resource key* are not supported). Links to single files are refused.

## Build

.NET 10 SDK, Windows:

```powershell
dotnet build Twin.csproj -c Release
dotnet test tests/Twin.Tests.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File Publish.ps1   # installs to %LOCALAPPDATA%\Twin
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-Build.ps1 -Launch   # tries this branch without installing
```

Releases are built by GitHub Actions when a `vX.Y.Z` tag is pushed (published as a pre-release; promoting it to
"Latest" is what ships it to installed copies).

## License

MIT
