# History and transfer

The working database is `~/Library/Application Support/CodeTime/CodeTime.sqlite`. Settings live separately in UserDefaults. The default backup directory is `~/CodeTime Backups`. Local snapshots on the same drive cannot protect against drive failure.

## Move or restore

Stop the timer and save a transfer file in Settings. Copy this SQLite file privately to the destination and choose Restore. Select a trusted backup. Check the session count before confirming. The target database is replaced, not merged. CodeTime saves a BeforeRestore file in the application support directory before replacing the current history. You can restore that file to roll back. Restore clears deletion undo history.

## SQLite version 3

The schema and validation logic are in [Store.swift](../macOS/Core/Store.swift). Files contain plain text, including titles and notes.

| Table | Columns and units |
| --- | --- |
| sessions | id (UUID text), start, end, checkpoint (Unix seconds, REAL), reason, title, notes. A null end represents a running session. |
| tags | id (UUID text), name, rgb (integer 0xRRGGBB) |
| session_tags | session_id, tag_id, position (zero-based and contiguous). Position 0 is the primary project. |

Session intervals cannot overlap. Timestamps represent instants, and reports split time according to local calendar days. Backup and transfer files include unused tags. CSV and JSON exports do not replace a database backup. Only the macOS implementation is currently available.
