# rc

`rc.exe` copies, moves, backs up and links files with a fast progress window - robocopy, 7-Zip and mklink underneath. `rc-shell.dll` adds **RC Copy** / **RC Move** to Explorer's right-drag menu.

Native Windows only: C# on .NET Framework 4.8 (built into Windows 10/11), compiled with Windows' own compiler; the shell handler is a small C++ DLL. The window uses the standard Windows controls (rounded Windows 11 buttons and progress bars, command links, Segoe UI Variable) and follows light/dark mode. No console window, nothing to install except 7-Zip for backups.

## Install

1. Download `rc.zip` from **Releases** and unzip it.
2. Double-click **`install.cmd`**. It copies rc to `%LOCALAPPDATA%\Programs\rc`, adds **RC Copy** / **RC Move** to the right-drag menu and offers to restart Explorer. To install somewhere else, run it from a command prompt with the folder: `install.cmd "C:\Tools\rc"`.

No admin rights needed - everything is per user.

**Update:** run `rc.exe -update`, or open rc's help window (start `rc.exe` without arguments) and click **Check for updates**. It downloads the newest release, replaces the files in place - even while Explorer is using the right-drag menu - and offers to restart Explorer so the new menu is loaded.

**Uninstall:** double-click **`uninstall.cmd`** in the install folder. It removes the right-drag menu, offers to restart Explorer (needed before `rc-shell.dll` can be deleted), deletes the folder and asks whether to keep your settings and logs.

## Command line

```
rc.exe -copy   <folder> <files/folders...>    copy into <folder> (folders as subfolders)
rc.exe -move   <folder> <files/folders...>    move (source deleted only after a successful copy)
rc.exe -backup <folder> <files/folders...>    7-Zip each item to <folder>\Name_yyyy-MM-dd.7z, then test it
rc.exe -link   <folder> <files/folders...>    create links in <folder>
```

- `<folder>` can be `"D:\Target"`, `"\\server\share\"` or `"//server/share/"` - a trailing backslash is fine. Environment variables work (`%COMPUTERNAME%`).
- Use `?` or `-pick` instead of a folder to choose it with the Windows folder picker (it remembers the last one).
- `@list.txt` reads the items from a file, one per line.
- Backup: `-mx 0..9` compression (default 5), `-notest`, `-zip`.
- Links: `-type auto|symlink|hard|junction` (asks when not given).
- `rc.exe` alone shows the help.

### Send To

Create shortcuts in `shell:sendto` - Explorer adds the selected files at the end:

| Shortcut name | Target |
|---|---|
| Copy to Movies | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -copy "\\server\movies\"` |
| Move to Series | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -move "\\server\series\"` |
| Copy to... | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -copy ?` |
| Backup | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -backup "\\server\backups\%COMPUTERNAME%"` |
| Create links in... | `"%LOCALAPPDATA%\Programs\rc\rc.exe" -link ?` |

### Right-drag menu

`install.cmd` sets it up. By hand:

```
rc.exe -register      adds "RC Copy" / "RC Move" (current user, no admin; -quiet: no message)
rc.exe -unregister    removes them
```

`rc-shell.dll` must stay next to `rc.exe`; run `-register` again if you move them. Explorer keeps the DLL loaded until it restarts.

## The window

- Overall and per-file progress, speed graph, ETA, taskbar progress, log of every file
- **Pause / Resume** (freezes robocopy or 7-Zip), **Cancel**
- **Files already exist?** Replace all, skip all, replace only if yours is newer, or choose per file
- **Queue:** anything started while a window is busy is queued and runs next (links run straight away)
- **Close when done**, **Keep on top**
- Move deletes a source file only after it was copied; a cancelled or broken backup archive is removed

- **Dark mode** follows Windows' app setting (Settings > Personalisation > Colours). To force one, put `Theme=dark` or `Theme=light` in `%LOCALAPPDATA%\rc\settings.ini`.

Settings, logs (`logs\yyyy-MM-dd.log`) and the queue live in `%LOCALAPPDATA%\rc`.

## Build

`build.bat` builds `rc.exe` and the tests with `csc.exe` from .NET Framework; `rc-shell.dll` needs the Microsoft C++ compiler (run it from a *x64 Native Tools Command Prompt for VS*). `build.bat test` also runs the tests.

GitHub Actions builds both on every push to `main`, runs the tests - including real robocopy, 7-Zip and mklink jobs on Windows - and publishes `rc.zip` as a new release.

## Credits

rc was written by Claude, Anthropic's AI model, directed by MikeLBN: he set the requirements, tried each version and steered every change; Claude wrote the code, tests and build.
