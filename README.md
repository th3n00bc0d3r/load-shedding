# Load Shedding

Warns you before a scheduled power cut, then saves your work and powers the PC off. 

## Install
Download [LoadSheddingSetup.exe](https://github.com/th3n00bc0d3r/load-shedding/releases/latest/download/LoadSheddingSetup.exe) and open it. It needs no administrator password, and includes everything the app needs.

The installer is not signed yet, so Windows may show "Windows protected your PC". If you downloaded it from this page, choose *More info*, then *Run anyway*. The SHA-256 of each file is on the [release page](https://github.com/th3n00bc0d3r/load-shedding/releases).

Made for Windows 11. It also installs on Windows 10 (version 2004 or later, 64-bit), but has not been tested there. To remove it, use *Installed apps* in Windows Settings; your outage times stay in `%APPDATA%\LoadShedding`.

## Use
The app sits by the clock. Left-click the icon to open it, right-click for options (skip next outage, automatic power-off, practice mode, start with Windows, check for updates, about, quit). Closing the window keeps it running; only Quit stops it.

Times can be shown as 14:00 or 2:00 PM (*Settings*, *Show times as*). You can type either; with the 12-hour clock, add AM or PM.

## What happens (times are adjustable)
1. **15 minutes before:** a warning with a countdown, *Skip this time* and *Power off now*.
2. **10 minutes before:** it presses Save in known apps, asks every app to close normally, then shuts down.
3. If an app is still open after 90 seconds (usually an unsaved-changes prompt), it **hibernates** instead. Nothing is force-closed.

If the PC is switched on inside that window, you still get at least 60 seconds to press Skip.

## Sync (optional)
Choose *Sign in* to get the cut times of the places you saved on [loadshedding.tech](https://loadshedding.tech). Your normal browser opens for this, so the app never sees your password. Times are shown in your PC's own time zone and stay available offline.

Synced times could be wrong, so the app limits what they can do, whatever the server sends:
- They only warn, unless you tick *Let synced times power off this PC*.
- Even then, unconfirmed or old timetables never power off a PC.
- New or changed times only warn for 12 hours, unless you accept them.
- At most 4 automatic power-offs a day come from synced times.
- Where they overlap with times you entered yourself, yours win.

The app sends the server its sign-in token and, once, the name of the PC. It never sends which apps you have open or when the PC was shut down.

## Updates
Once a day the app asks GitHub whether there is a newer version and tells you once. It never downloads or installs anything by itself. Turn this off under *Settings*, or check yourself with *Check for updates* in the right-click menu.

## Limits
- It must be running. Tick *Start with Windows*.
- It cannot act while the PC is asleep.
- Closing an app stops jobs running in it (renders, terminal commands). *Always hibernate* keeps them.

## Files
- Settings, synced times and log: `%APPDATA%\LoadShedding`. The sign-in token is encrypted for your Windows account. `SaveShortcuts` in `settings.json` lists the apps it saves and their shortcut (`^s` = Ctrl+S, `^+s` = Ctrl+Shift+S).
- Rebuild: `build.cmd` (.NET 10 SDK). Installer: `build-installer.cmd` (also needs Inno Setup 6). Tests: `dotnet run --project tests`.

## Status
Early version (.NET 10). The timing, saving and closing logic has tests; try *Practice mode* before relying on it.

## License
[MIT](LICENSE)
