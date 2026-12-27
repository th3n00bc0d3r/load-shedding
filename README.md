# Load Shedding

Warns you before a scheduled power cut, then saves your work and powers the PC off. Run `Load Shedding.exe`; it sits by the clock. Left-click the icon to open it, right-click for options (skip next outage, automatic power-off, practice mode, start with Windows, about, quit). Closing the window keeps it running; only Quit stops it.

## What happens (times are adjustable)
1. **15 minutes before:** a warning with a countdown, *Skip this time* and *Power off now*.
2. **10 minutes before:** it presses Save in known apps, asks every app to close normally, then shuts down.
3. If an app is still open after 90 seconds (usually an unsaved-changes prompt), it **hibernates** instead. Nothing is force-closed.

If the PC is switched on inside that window, you still get at least 60 seconds to press Skip.

## Limits
- You enter the outage times; they are not downloaded.
- It must be running. Tick *Start with Windows*.
- It cannot act while the PC is asleep.
- Closing an app stops jobs running in it (renders, terminal commands). *Always hibernate* keeps them.

## Files
- Settings and log: `%APPDATA%\LoadShedding`. `SaveShortcuts` in `settings.json` lists the apps it saves and their shortcut (`^s` = Ctrl+S, `^+s` = Ctrl+Shift+S).
- Rebuild: `build.cmd` (.NET 10 SDK). Tests: `dotnet run --project tests`.

## Status
Early version for Windows 11 (.NET 10). The timing, saving and closing logic has tests; try *Practice mode* before relying on it. Community schedules from [loadshedding.tech](https://loadshedding.tech) are planned and not available yet.

## License
[MIT](LICENSE)
