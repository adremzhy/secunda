# CodeTime for Linux

A coding timer for 64-bit Intel and AMD computers (x86_64). It has the same timer, sessions, tags, calendar, summary, auto-pause and backups as the Mac app, in English, Spanish and Russian, and opens the same history files.

## Install

Take one of the files from this folder, or [build them](BUILD.md).

**Ubuntu, Debian, Mint**

```bash
sudo apt install ./codetime_1.7.1_amd64.deb
```

**Any other distribution**

```bash
chmod +x CodeTime-1.7.1-x86_64.AppImage
```
```bash
./CodeTime-1.7.1-x86_64.AppImage
```

If the AppImage reports that FUSE is missing, install `fuse3`, or start it with `--appimage-extract-and-run`. The packages contain .NET and the font, nothing else has to be installed. A graphical session with X11 or Xwayland is required.

## Use

Press **Start**. The timer goes on when you close the window. Find it in the tray, or open CodeTime again. Quitting saves the session.

| Key | Action |
| --- | --- |
| Ctrl+Alt+Shift+T | Start or stop from any app. Change it in Settings. |
| Ctrl+Z | Undo an edit or a deletion |
| Ctrl+A | Select all sessions of the day |
| Ctrl+, | Settings |
| Ctrl+W, Ctrl+Q | Close the window, quit |

Right-click a session for its menu. Hold Ctrl or Shift to select several.

**Settings → Extra desktop panel** shows a small panel with the clock, the last week and 31 days. Drag it anywhere. It replaces the macOS widgets.

Commands for scripts and desktop shortcuts: `codetime --toggle`, `--start`, `--stop`, `--settings`, `--quit`. They go to the running copy.

## Move the history from a Mac

1. On the Mac stop the timer and choose **Settings → Save history for transfer**.
2. Copy the file to the Linux computer.
3. Here choose **Settings → Restore** and select it. The current history is replaced and a copy of it is kept.

It works the same way in the other direction. The computers do not synchronize.

## Files

| What | Where |
| --- | --- |
| History | `~/.local/share/CodeTime/CodeTime.sqlite` |
| Settings | `~/.config/CodeTime/settings.json` |
| Backups | `~/CodeTime Backups`, a subfolder for every computer |

`XDG_DATA_HOME` and `XDG_CONFIG_HOME` are respected. Removing the package keeps these files. CodeTime goes online only when you click **Check for updates** or a link.

## What depends on the desktop

| Feature | X11 | Wayland |
| --- | --- | --- |
| Auto-pause when idle | Yes | GNOME, KDE Plasma 6, Sway, Hyprland and others with `ext-idle-notify-v1`. Otherwise Settings says it is unavailable. |
| Shortcut in any app | Yes | Off at first. When you turn it on, the desktop asks for permission. If it has no such service, assign `codetime --toggle` in its keyboard settings. |
| Desktop panel | Stays below other windows | The desktop chooses the position and may show it above other windows |
| Tray icon | KDE, Xfce, Cinnamon, MATE | The same. GNOME needs the AppIndicator extension, which Ubuntu includes. |
| Pause on sleep and lock | With systemd-logind | With systemd-logind |

Without a tray, open CodeTime again to return to the window.

## Tested

The build was run in Docker in emulated x86_64 containers: Ubuntu 22.04 with X11, Ubuntu 24.04 with Sway on Wayland, Debian 12 and Fedora 43. Sleep, lock, tray, notifications and the shortcut service were checked against test services, not on a physical computer with GNOME or KDE.
