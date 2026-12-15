# Twin

A minimal dual-pane file manager for Windows 11, modelled on Altap Salamander 4: same default keys, dark / light
mode that follows Windows, full Unicode. Everything is a key press away, and files can be dragged to and from other programs.

## Install

Download **`Twin-Setup.exe`** from the [latest release](https://github.com/poulicek/twin/releases/latest) and run it
(per-user, no administrator rights; it installs the .NET 10 Desktop Runtime first if it is missing).
Twin then keeps itself up to date: it checks the latest release a minute after start and every 12 hours, installs the
new version in the background and tells you to restart it (`Ctrl+Shift+U` checks right now; set `AutoUpdate` to
`false` in `%LOCALAPPDATA%\Twin\settings.json` to turn it off).

## Highlights

- Two panels (or one – `Ctrl+P`; the window follows its width), Tab switches, `F5` / `F6` copy and move to the other
  panel with a plain confirmation (with one panel `F5` duplicates the item and opens its name for editing).
- Rounded cards, Mica window, OneDrive state badges and an optional Status column inside OneDrive folders.
- Address bar with breadcrumbs that also works like an omnibox: a path goes there, other text searches in the folder.
  Favourites (`Ctrl+D`, star) and one Home folder (house).
- In-panel search (`Ctrl+F`) by name or content, with Back returning to the results.
- Browse ZIP archives like folders; compress / extract (`Alt+F5`, `Alt+F9`).
- Rename with variables (`[N]`, `[E]`, `[C:3]`, `[D]`…) for one or many items (`F2`), inline new folder / file
  (`F7`) with type suggestions.
- Hold `Ctrl` for a card of folder jumps (`Ctrl+1`…`9`), favourites and common commands; `F1` lists every key.
- The real Explorer context menu (`Shift+F10`), Share, properties, show in File Explorer (`Ctrl+E`).
- Columns drop out from the right when a panel gets narrow; the key bar (`Ctrl+B`) only shows when it fits.

## Build

.NET 10 SDK, Windows:

```powershell
dotnet build -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File Publish.ps1   # installs to %LOCALAPPDATA%\Twin
```

Releases are built by GitHub Actions when a `vX.Y.Z` tag is pushed (published as a pre-release; promoting it to
"Latest" is what ships it to installed copies).

## License

MIT
