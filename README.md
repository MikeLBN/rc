# rc

[Website](https://mikelbn.github.io/rc/) | [Download](https://github.com/MikeLBN/rc/releases/latest/download/rc.zip)

<img src="docs/copy-dark.png" width="560" alt="rc copying a folder, with a speed graph, the current file and the queue">

`rc.exe` copies, moves, archives and links files with a fast progress window - robocopy, 7-Zip and mklink underneath. `rc-shell.dll` adds **RC Copy**, **RC Move**, **RC Link** and **RC Archive** to Explorer's right-drag menu.

Native Windows only: C# on .NET Framework 4.8 (built into Windows 10/11), compiled with Windows' own compiler; the shell handler is a small C++ DLL. The window uses the standard Windows controls (rounded Windows 11 buttons and progress bars, command links, Segoe UI Variable) and follows light/dark mode. No console window, nothing to install except 7-Zip for archives.

## Install

1. Download `rc.zip` from **Releases** and unzip it.
2. Double-click **`rc.exe`**. The **Setup** window opens: pick the folder (default `%LOCALAPPDATA%\Programs\rc`) and what rc adds to Windows, then click **Install**:
   - **Right-drag menu** - RC Copy, RC Move, RC Link, RC Archive (each can be left out, or grouped in an **rc** submenu)
   - **Start menu** - an **rc** entry with settings, help and updates
   - **Send To entries** - RC Copy to…, RC Move to…, RC Archive to…, RC Link in… (each can be left out); they ask for the folder each time
   - **Add rc to PATH** - type `rc` in any new Command Prompt or PowerShell window (your user's PATH only; removed again on uninstall)
   - **Installed apps** - rc shows up in Windows Settings > Apps, so it can be uninstalled from there

No admin rights needed - everything is per user. Running Setup from a newer download over an installed rc updates it and keeps your settings and Send To favorites.

**One line** - paste into a Command Prompt (`cmd`); it downloads the latest release and opens Setup:

```
cd /d "%TEMP%" && curl -fsSL -o rc.zip https://github.com/MikeLBN/rc/releases/latest/download/rc.zip && (rd /s /q rc-setup 2>nul & mkdir rc-setup) && tar -xf rc.zip -C rc-setup && start "" rc-setup\rc.exe -setup
```

**Change what's installed:** Start menu **rc** > **Settings** > **Open Setup** (or `rc.exe -setup`), switch parts on or off, **Apply**.

**Update:** run `rc.exe -update`, or click **Check for updates** at the bottom of Settings. It downloads the newest release, replaces the files in place - even while Explorer is using the right-drag menu - and offers to restart Explorer so the new menu is loaded.

**Uninstall:** Windows Settings > Apps > Installed apps > **rc** > Uninstall, or **Uninstall** in Setup, or `rc.exe -uninstall`. It asks whether to remove your Send To favorites and your settings and logs, offers to restart Explorer (needed before `rc-shell.dll` can be deleted) and deletes rc's own files - other files in the folder are left alone.

## Command line

```
rc.exe -copy   <folder> <files/folders...>    copy into <folder> (folders as subfolders)
rc.exe -move   <folder> <files/folders...>    move (source deleted only after a successful copy)
rc.exe -archive <folder> <files/folders...>   7-Zip them all into ONE archive <folder>\Name_yyyy-MM-dd.7z, then test it (-backup works too)
rc.exe -link   <folder> <files/folders...>    create links in <folder>
```

- `<folder>` can be `"D:\Target"`, `"\\server\share\"` or `"//server/share/"` - a trailing backslash is fine. Environment variables work (`%COMPUTERNAME%`).
- Use `?` or `-pick` instead of a folder to choose it with the Windows folder picker (it remembers the last one).
- `@list.txt` reads the items from a file, one per line.
- Archive: `-mx 0..9` compression, `-test` / `-notest`, `-7z` / `-zip`, `-time` (add the time to the name). With any of these on the command line rc never asks for archive options.
- Links: `-type ask|auto|symlink|hard|junction`.
- Defaults for these come from the **Settings** window; options on the command line override them.
- `rc.exe` alone opens the **shelf** (below); `rc.exe -help` opens the command-line help, where each example is copied with a click (also linked at the top of Settings).

### Send To favorites

Start menu **rc** > **Settings** > **Send To favorites**: **Add favorite**, then give it a name (what Send To shows), the action (copy, move, archive, create links) and the folder - or **Choose the folder each time**. **Edit** and **Remove** are on each favorite; **Save** writes them. Windows lists Send To entries by name.

Each favorite is a shortcut in `shell:sendto` that runs rc - Explorer adds the selected files at the end. Shortcuts you made by hand show up in the list too:

| Shortcut name | Target |
|---|---|
| Copy to Movies | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -copy "\\server\movies\"` |
| Move to Series | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -move "\\server\series\"` |
| Copy to... | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -copy ?` |
| Archive | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -archive "\\server\backups\%COMPUTERNAME%"` |
| Create links in... | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -link ?` |

### Right-drag menu

Right-drag files or folders onto a folder. Each entry has its own icon and color, in light and dark mode:

| Entry | Does |
|---|---|
| **RC Copy** | copies them there |
| **RC Move** | moves them there |
| **RC Link** | creates links to them there (link type from Settings) |
| **RC Archive** | 7-Zips them all into one archive in that folder: `Name_yyyy-MM-dd.7z`, named after the item (one item) or the folder they came from (several) - options from Settings |

Setup adds it; by hand: `rc.exe -register` (`-quiet`: no message) and `rc.exe -unregister`. `rc-shell.dll` must stay next to `rc.exe`; run `-register` again if you move them. Explorer keeps the DLL loaded until it restarts.

### Settings

**Settings** on the shelf, or `rc.exe -settings`:

- **Send To favorites** - add, edit and remove them (see above)
- **Right-drag menu** - which of RC Copy / Move / Link / Archive appear, optionally grouped in an **rc** submenu
- **Archive** - use these settings, or **Choose each time** (a small window asks for format, compression, test and time before each archive); compression (store to ultra), 7z or zip, test each archive, always add the time to the name
- **Links** - ask each time, automatic, symbolic link, hard link or junction
- **Window** - theme (same as Windows, light, dark), close when done, keep on top, floating progress widget
- **Installation** - where rc is installed, and **Open Setup** to change what's installed or uninstall

## The shelf

Start menu **rc** (or `rc.exe` on its own) opens the shelf: drag files and folders onto it - as many drops as you like, from different folders. Once something is on it, choose **Copy to…**, **Move to…**, **Archive to…** or **Create links in…** (you pick the folder), or one of your **Send To favorites**. rc then runs it for everything on the shelf in its usual progress window (or queues it) and the shelf empties. The x on a row takes that item off; **Clear** empties it. **Keep on top** keeps the shelf above Explorer while you collect. **Settings** and **Command-line help** are at the bottom; they take the shelf's place, so there's only one rc window to close, and whatever was on the shelf is still there the next time it opens.

## The window

- Overall and per-file progress, speed graph, ETA, taskbar progress, log of every file
- **Pause / Resume** (freezes robocopy or 7-Zip), **Cancel**
- **Files already exist?** Replace all, skip all, replace only if yours is newer, or choose per file
- **Queue:** anything started while a window is busy is queued and runs next (links run straight away). The window lists the whole queue, the running operation first, and the x on each row cancels it; the speed graph carries on across the operations of one queue. **Total progress covers the whole queue:** waiting operations are measured in the background as soon as they're added (their size shows on their row, "measuring..." until it's known), so the bar, the percent and the time left count everything that's queued; the running operation's own percent shows on its row. An operation added midway makes the total bigger (the bar steps back a little), one taken out of the queue makes it smaller, and a canceled or failed one keeps its unfinished part as a gap, so the queue ends below 100%
- **Moving files that are in use:** if a program has a file open, rc copies it but can't delete the original; it says exactly that (copied, original still in the source because it is in use) instead of reporting a failure
- **Close when done**, **Keep on top**
- **Floating progress widget:** while an operation runs (or waits in the queue) and rc's window isn't in focus, a small circle floats above other windows: the thick inner ring is the total progress (the whole queue), the thin outer ring the current file, the speed is in the middle (yellow when paused, red if it failed). Hover for details in a card that follows rc's light or dark theme (progress, time left, current file, speed, what's waiting); click to bring rc's window back; drag to move it - it remembers the spot. Switch it off in Settings > Window
- Move deletes a source file only after it was copied; a canceled or broken archive is removed

- **Dark mode** follows Windows' app setting (Settings > Personalization > Colors). To force one, put `Theme=dark` or `Theme=light` in `%LOCALAPPDATA%\rc\settings.ini`.

Settings, logs (`logs\yyyy-MM-dd.log`) and the queue live in `%LOCALAPPDATA%\rc`.

## Build

`build.bat` builds `rc.exe` and the tests with `csc.exe` from .NET Framework; `rc-shell.dll` needs the Microsoft C++ compiler (run it from a *x64 Native Tools Command Prompt for VS*). `build.bat test` also runs the tests.

GitHub Actions builds both on every push to `main`, runs the tests - including real robocopy, 7-Zip and mklink jobs on Windows - and publishes `rc.zip` as a new release.

## Versions

Releases are numbered `vMAJOR.MINOR.PATCH`. `MAJOR.MINOR` comes from the `VERSION` file; every push to `main` builds,
tests and publishes the next patch release (v1.0.0, v1.0.1, ...). Edit `VERSION` to start a new minor or major version.

## Disclaimer

**Made by Claude, Anthropic's AI model, directed by MikeLBN.** MikeLBN decided what it should do and steered the changes; Claude wrote the code.

It is provided "as is", without warranty of any kind, express or implied, including but not limited to the warranties of merchantability, fitness for a particular purpose and noninfringement. In no event shall MikeLBN, or anyone else involved in making it, be liable for any claim, damages, loss of data or other liability arising from the software or from using it. You use it at your own risk, so keep backups of anything that matters.

It is not an official product of Anthropic or of any company whose products it works with. Names and trademarks belong to their owners.

## Dependencies

- .NET Framework 4.8 (part of Windows)
- robocopy and mklink (part of Windows)
- [7-Zip](https://www.7-zip.org), for backups. Installed separately
- Microsoft Visual C++ runtime, built into `rc-shell.dll`
- [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) by Microsoft, for the icons in rc's windows, its right-drag menu and the website. Only the icons rc uses are embedded, as path data made by `tools/fluent-icons.py` (no font or image files). MIT license:

  > MIT License
  >
  > Copyright (c) 2020 Microsoft Corporation
  >
  > Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
  >
  > The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
  >
  > THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## License

[MIT](LICENSE)
