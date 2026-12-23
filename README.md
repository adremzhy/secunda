# Secunda

<img src="Linux/Packaging/icons/128.png" width="96" align="right" alt="Secunda icon: a ring of dots with a second hand">

A local time tracker for macOS and Linux, for work, study, music, sport or anything else you want to keep going. Start a session from your desktop, label it, and see how much time each project took. The timer adds up sessions throughout the day and rolls over at local midnight.

**macOS 15+ · Apple Silicon & Intel · Linux x86_64 · English · Español · Русский**

<p align="center">
  <img src="docs/screenshots/medium.png" width="370" alt="Medium widget with today's timer and 31 days of activity">
  <img src="docs/screenshots/large.png" width="315" alt="Large widget with a daily goal, weekly chart and project totals">
</p>

<p align="center">
  <img src="docs/screenshots/extra-large.png" width="700" alt="Extra-large Secunda widget with 30 days of activity and today’s latest sessions">
</p>

## Get Secunda

| Platform | Availability | Build guide |
| --- | --- | --- |
| macOS | Universal app and DMG build script. Look for published DMGs in the repository’s Releases section. | [Build with Xcode](docs/BUILD_MACOS.md) |
| Linux x86_64 | AppImage and .deb build script. [Install and use](Linux/README.md) | [Build with Docker](Linux/BUILD.md) |
| Windows x64 | Planned | [Windows status](docs/BUILD_WINDOWS.md) |

### Install on a Mac

1. Open a trusted Secunda DMG and drag Secunda to Applications. Eject the disk image.
2. Open Secunda. Right-click the desktop, choose **Edit Widgets**, search for Secunda and add a small, medium, large or extra-large widget.
3. Press **Start** to begin tracking. In **Settings → Timer** choose whether to pick a project each time, reuse the last project or start without a project.

Local builds use an ad hoc signature and are not notarized. macOS may block a downloaded copy. See [Apple’s guidance](https://support.apple.com/en-us/102445) or build it locally from reviewed source.

## Working with sessions

- **Timing.** Start and stop in the main window, menu bar, desktop panel or widget. Closing the window keeps the timer running. Quitting with ⌘Q ends the session and asks first. ⌃⌥⌘T starts and stops the timer from any app.
- **Automation.** Opt into starting the timer at login, after wake or on unlock and choose its default project. Automatic starts skip the interactive picker. Idle detection can subtract inactive time and pause the timer. When you return, a reminder lets you continue or count the time away. The timer can also pause when the screen locks.
- **Projects.** Add a title, notes and color tags to a completed session. The starred tag owns its time in the project chart. A tag filter also finds sessions with that secondary tag. **Manage tags** in Settings renames, recolors or deletes tags. Deleting a tag keeps its sessions.
- **Batch editing.** Right-click a session and choose **Select**, or use ⌘-click, Shift-click and ⌘A. Edit tags, project, title or notes across selected sessions. The summary supports selection across dates. Edits and deletions affect entire sessions even when a report shows a partial day. ⌘Z reverts edits and deletions until you quit or restore a backup. Choose **Continue** to start a new session with the same project and tags.
- **Reports.** Check totals and averages per active day, switch between dates and projects, and click a bar to open that period or project. Long periods are grouped by week or month.
- **Calendar.** Choose Month, 3 mo or Year. The three-month view shows the displayed month and its two predecessors. Use the arrows to move one month at a time. In either overview, click a day to see its sessions or a month heading to open its daily chart. The chart follows month navigation until you change the chart period, close the month focus, or return to an overview.
- **Layout.** Drag the vertical divider to resize the sidebar and the horizontal divider above the calendar to resize the chart. Double-click either to reset it. As the year view narrows, it shows three numbered months before switching to a compact year of dots. Selecting 3 mo directly keeps that view while resizing.
- **Goals.** Enable a daily target in Settings, then click the progress bar on the dashboard to edit it. The large widget shows progress and the weekly chart. Enable project names in Settings to see the three leading projects. The extra-large widget adds 7- and 30-day totals, a 30-day average per active day, a daily chart and the start and end times of up to three recent sessions today. macOS schedules widget updates.

## The name

Secunda is Latin for “second” and for “favorable”, said of a wind that blows your way. Every day you spend time on something becomes a dot.

## Data and privacy

No account is required. Secunda stores history in a local SQLite database. Titles and notes stay out of the system widget snapshot. Sharing project names with the widget is optional. The manual update check contacts GitHub for public release metadata.

To move history, stop the timer, choose **Settings → Save history for transfer** and restore that file on the destination Mac. Restoring replaces the destination history after making a safety copy. **Settings → Reset** deletes all sessions or restores the default settings. See [data format and recovery](docs/DATA.md). CSV and JSON exports are for analysis.

## Feedback

Send a [Telegram message](https://t.me/buildtestdeploy) or open an issue when this repository is published. Please keep session history and backups private.

Developed by [Aider Dremzhy](https://github.com/adremzhy) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE)
