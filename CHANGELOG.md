# Changelog

## 2.0

- CodeTime is now Secunda, a time tracker for any kind of work or study. New icon: a ring of days with a second hand.
- First version for Linux x86_64, as an AppImage and a .deb. It has the features of the Mac app and opens its history. A desktop panel and a tray icon take the place of the widgets.
- Secunda installs next to CodeTime and starts with an empty history and default settings. To keep the history, choose Save history for transfer in CodeTime and Restore in Secunda. Add the widgets again, then remove CodeTime.
- Mac: starting or stopping the timer while a backup was being written could rarely show “disk I/O error”. Fixed.

Earlier versions were called CodeTime.

## 1.7.1

- Buy me a tea: a link to Ko-fi in Settings and About. Payment happens in the browser.
- The LinkedIn link in About opens the profile directly.

## 1.7

New

- Manage tags in one window: rename, recolor, create or delete a tag and see how much it is used. Open it from Settings, the summary, a session menu or the tag list. ⌘Z reverts edits and deletions.
- Assign a project straight from the session menu, for the running session too.
- Reset in Settings: delete all sessions, with or without tags, or return the app to its default settings. A copy of the history is saved first.
- LinkedIn link in About.

Changed

- The session menu has one Select command instead of three. Delete is red.
- The summary chart always fits the window. It shows days for up to a month, weeks for up to half a year and months beyond that. Click a bar to open that period and Back to return.
- The project breakdown respects the selected tag.
- The summary shows the number of sessions and their average length, displays the time next to the project and remembers the period.

## 1.6

New

- Start and stop from any app with ⌃⌥⌘T. Change or turn off the shortcut in Settings.
- Small widget with today's time and one button.
- A reminder when you return after an automatic pause. Continue, or count the time away.
- Continue a past session with the same project and tags from its context menu.
- Optional pause when the screen locks.
- ⌘Z also reverts session edits and group edits.
- Quitting asks first while the timer is running.
- A new installation offers to restore the newest backup it finds.

Fixed

- Every Mac writes backups to its own folder. When a history suddenly shrinks, the previous copy is set aside instead of being replaced.
- Starting from the widget after a crash opens the window that needs an answer.
- Statistics stay complete in time zones where the clocks change at midnight, such as Chile, Cuba, Egypt and Lebanon.
- Settings from other versions load one by one, so a new setting never resets the others.
- Automatic starts nobody used no longer leave empty sessions. An empty session that shares its start time with another no longer blocks the history.
- A history created by a newer version is left untouched.
- Restoring 10,000 sessions takes about 0.1 s instead of 2.3 s.

Changed

- The bundle identifier is now `io.github.adremzhy.CodeTime`. History and settings carry over. Add the widgets again, and turn on opening at login again if you use it.
- Released under the MIT License.

## 1.5

- Added a rolling three-month calendar with clickable dates and month headings. Year view adapts to the available space.
- Added an extra-large desktop widget with timer controls, daily goal, 7- and 30-day totals, streak, average per active day, a chart and today's three most recent time intervals.
- Reused closed-session totals in the dashboard, menu bar and widget. Cached the current report across hover events. The optional desktop panel only loads when enabled.
- Improved large selections and batch edits. Edits to titles, notes or tags keep the original timestamps.

## 1.4.1

- Improved window and divider resizing in the year and month views. Calendar pages reuse labels and share their drawing and hit-test geometry.
- The chart resizes its bars without rebuilding the series for each height change.

## 1.4

- The year view shows dates when space allows. Select a day to see sessions or a month heading for a linked daily chart.
- Drag the two dashboard dividers to resize panels. Double-click either to reset its position.
- Edit the daily goal directly from its progress bar.

## 1.3

- Added Spanish and automatic language selection on first launch.
- Added daily goals and a large desktop widget with optional per-project totals.
- Added a searchable project picker, last-project mode and automatic starts at login, wake and unlock.
- Added multi-selection, group edits and deletion undo in the session list and summary.
- Added portable SQLite history export, developer contacts and manual release checks.

## 1.2

- Added colored tags, primary projects and reports by day and project.
- Improved calendar navigation and handling of date changes.
