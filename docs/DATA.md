# History and transfer

The working database is `~/Library/Application Support/CodeTime/CodeTime.sqlite`. Settings live separately in UserDefaults. On Linux the files are `~/.local/share/CodeTime/CodeTime.sqlite` and `~/.config/CodeTime/settings.json`. The default backup directory is `~/CodeTime Backups`. Every Mac uses its own subfolder there, named after the computer with a short hardware hash. Copies made before version 1.6 stay in the parent folder. Local snapshots on the same drive cannot protect against drive failure.

## Move or restore

Stop the timer and save a transfer file in Settings. Copy this SQLite file privately to the destination and choose Restore. Select a trusted backup. Check the session count before confirming. The target database is replaced, not merged. CodeTime saves a BeforeRestore file in the application support directory before replacing the current history. You can restore that file to roll back. Restore clears undo history.

Automatic copies are Latest.sqlite, up to 30 daily and 12 monthly files. If the history drops to less than half of the previous copy, that copy is first saved as `Kept-<date>.sqlite`. Kept and Manual files are never removed automatically.

Deleting all sessions in Settings first saves `BeforeReset-<date>.sqlite` next to the automatic copies, or in the application support directory when the backup folder is unavailable. Existing copies stay. Delete them by hand to remove the history completely.

## SQLite version 3

The schema and validation logic are in [Store.swift](../macOS/Core/Store.swift). Files contain plain text, including titles and notes.

| Table | Columns and units |
| --- | --- |
| sessions | id (UUID text), start, end, checkpoint (Unix seconds, REAL), reason, title, notes. A null end represents a running session. |
| tags | id (UUID text), name, rgb (integer 0xRRGGBB) |
| session_tags | session_id, tag_id, position (zero-based and contiguous). Position 0 is the primary project. |

CodeTime refuses to open files with a newer schema version. Session intervals cannot overlap. Timestamps represent instants, and reports split time according to local calendar days. Backup and transfer files include unused tags. CSV and JSON exports do not replace a database backup. The Linux app uses the same format through [Store.cs](../Shared/Core/Store.cs), so files move freely between them.
