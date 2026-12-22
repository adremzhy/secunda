using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CodeTime;

public sealed class Problem(string message) : Exception(message);

/// The history file. The schema is shared with the macOS app, see docs/DATA.md.
public sealed class Store : IDisposable
{
    public const int Schema = 3;
    private static readonly string[] reasons = ["sleep", "idle", "manual", "recovered", "quit"];
    private readonly SqliteConnection db;
    private readonly bool hasTags, hasDetails;
    // Restores and group edits run the same few statements thousands of times.
    private readonly Dictionary<string, SqliteCommand> prepared = [];
    public string Path { get; }

    public Store(string path, bool readOnly = false)
    {
        Path = System.IO.Path.GetFullPath(path);
        if (!readOnly) Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        db = new(new SqliteConnectionStringBuilder
        {
            DataSource = Path, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Pooling = false, ForeignKeys = true, DefaultTimeout = 2
        }.ToString());
        try
        {
            try { db.Open(); } catch (SqliteException e) when (e.SqliteErrorCode == 14) { throw new Problem("Не удалось открыть базу"); }
            Sql("PRAGMA trusted_schema=OFF");
            var version = (long)Scalar("PRAGMA user_version")!;
            if (version > Schema) throw new Problem("База создана более новой версией CodeTime. Обнови приложение.");
            hasTags = version >= 3;
            if (!readOnly) Sql("""
                PRAGMA synchronous=FULL;
                CREATE TABLE IF NOT EXISTS sessions(
                id TEXT PRIMARY KEY NOT NULL, start REAL NOT NULL, end REAL,
                checkpoint REAL NOT NULL, reason TEXT NOT NULL,
                CHECK(end IS NULL OR end>=start));
                CREATE UNIQUE INDEX IF NOT EXISTS single_running ON sessions((1)) WHERE end IS NULL;
                CREATE INDEX IF NOT EXISTS by_start ON sessions(start);
                """);
            var names = new HashSet<string>();
            using (var info = Command("SELECT name FROM pragma_table_info('sessions')"))
            using (var row = info.ExecuteReader()) while (row.Read()) names.Add(row.GetString(0));
            hasDetails = names.Contains("title") && names.Contains("notes");
            if (readOnly || hasTags) return;
            Transaction(() =>
            {
                if (!names.Contains("title")) Sql("ALTER TABLE sessions ADD COLUMN title TEXT");
                if (!names.Contains("notes")) Sql("ALTER TABLE sessions ADD COLUMN notes TEXT");
                Sql("""
                    CREATE TABLE tags(id TEXT PRIMARY KEY NOT NULL, name TEXT NOT NULL,
                        rgb INTEGER NOT NULL CHECK(rgb BETWEEN 0 AND 16777215));
                    CREATE TABLE session_tags(
                        session_id TEXT NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                        tag_id TEXT NOT NULL REFERENCES tags(id), position INTEGER NOT NULL CHECK(position>=0),
                        PRIMARY KEY(session_id,tag_id), UNIQUE(session_id,position));
                    PRAGMA user_version=3;
                    """);
            });
            hasDetails = hasTags = true;
        }
        catch (SqliteException e) { db.Dispose(); throw Failure(e); }
        catch { db.Dispose(); throw; }
    }

    public void Dispose()
    {
        foreach (var command in prepared.Values) command.Dispose();
        prepared.Clear();
        db.Dispose();
    }

    private static Problem Failure(SqliteException e) => new("SQLite — " + e.Message);

    private SqliteCommand Command(string query, params object?[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = query;
        for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue("?" + (i + 1), values[i] ?? DBNull.Value);
        return command;
    }

    private int Sql(string query, params object?[] values)
    {
        using var command = Command(query, values);
        return command.ExecuteNonQuery();
    }

    private object? Scalar(string query)
    {
        using var command = Command(query);
        return command.ExecuteScalar();
    }

    private int Cached(string query, params object?[] values)
    {
        if (!prepared.TryGetValue(query, out var command))
        {
            prepared[query] = command = Command(query, values);
            command.Prepare();
        }
        else for (var i = 0; i < values.Length; i++) command.Parameters[i].Value = values[i] ?? DBNull.Value;
        return command.ExecuteNonQuery();
    }

    /// Commits in full or leaves the previous history untouched.
    private void Transaction(Action work)
    {
        try
        {
            Sql("BEGIN IMMEDIATE");
            try { work(); Sql("COMMIT"); }
            catch { try { Sql("ROLLBACK"); } catch (SqliteException) { } throw; }
        }
        catch (SqliteException e) { throw Failure(e); }
    }

    private static T Guarded<T>(Func<T> work)
    {
        try { return work(); }
        catch (SqliteException e) { throw Failure(e); }
        catch (InvalidCastException) { throw new Problem("Неверная запись"); }
    }

    public int Count() => Guarded(() => (int)(long)Scalar("SELECT count(*) FROM sessions")!);

    public List<SessionTag> Catalog() => Guarded(() =>
    {
        var tags = new List<SessionTag>();
        if (!hasTags) return tags;
        var keys = new HashSet<string>();
        using var command = Command("SELECT id,name,rgb FROM tags ORDER BY name COLLATE NOCASE");
        using var row = command.ExecuteReader();
        while (row.Read())
        {
            var tag = new SessionTag(row.GetString(0), row.GetString(1), row.GetInt32(2));
            if (!SessionTag.ValidId(tag.Id) || tag.Key.Length == 0 || tag.Rgb is < 0 or > 0xffffff || !keys.Add(tag.Key)) throw new Problem("Повреждённый тег");
            tags.Add(tag);
        }
        return tags;
    });

    private Dictionary<string, List<SessionTag>> Assignments()
    {
        var links = new Dictionary<string, List<SessionTag>>();
        if (!hasTags) return links;
        var lookup = Catalog().ToDictionary(t => t.Id);
        using var command = Command("SELECT session_id,tag_id,position FROM session_tags ORDER BY session_id,position");
        using var row = command.ExecuteReader();
        while (row.Read())
        {
            var key = row.GetString(0);
            if (!links.TryGetValue(key, out var list)) links[key] = list = [];
            if (!lookup.TryGetValue(row.GetString(1), out var tag) || list.Count != row.GetInt32(2)) throw new Problem("Повреждённый тег");
            list.Add(tag);
        }
        return links;
    }

    public List<Session> Read() => Guarded(() =>
    {
        var links = Assignments();
        var result = new List<Session>();
        var previous = new Instant(double.PositiveInfinity);
        // Old backups remain readable without altering the original file.
        using var command = Command($"SELECT id,start,end,checkpoint,reason,{(hasDetails ? "title,notes" : "NULL,NULL")} FROM sessions ORDER BY start DESC,end IS NULL DESC,end DESC");
        using var row = command.ExecuteReader();
        while (row.Read())
        {
            if (row.IsDBNull(0) || row.IsDBNull(4)) throw new Problem("Неверная запись");
            Instant start = new(row.GetDouble(1));
            Instant? end = row.IsDBNull(2) ? null : new(row.GetDouble(2));
            var id = row.GetString(0);
            var s = new Session(start, end)
            {
                Id = id, Checkpoint = new(row.GetDouble(3)), Reason = row.GetString(4),
                Title = row.IsDBNull(5) ? null : row.GetString(5), Notes = row.IsDBNull(6) ? null : row.GetString(6),
                Tags = links.Remove(id, out var tags) ? tags : []
            };
            if (!SessionTag.ValidId(id) || start.Seconds < 0 || !(s.Checkpoint >= start) || !(s.Checkpoint < Instant.Limit)
                || !((end ?? Instant.Limit) <= previous) || !((end ?? start) >= start) || !(s.Checkpoint < Instant.Limit)
                || !((end ?? start) < Instant.Limit) || !reasons.Contains(s.Reason))
                throw new Problem("Повреждённая или пересекающаяся сессия");
            result.Add(s);
            previous = start;
        }
        if (links.Count > 0) throw new Problem("Повреждённый тег");
        return result;
    });

    private void SaveCatalog(IReadOnlyCollection<SessionTag> tags)
    {
        if (tags.Select(t => t.Key).Distinct().Count() != tags.Count) throw new Problem("Такой тег уже есть");
        foreach (var tag in tags)
        {
            if (!SessionTag.ValidId(tag.Id) || tag.Key.Length == 0) throw new Problem("Повреждённый тег");
            Cached("INSERT INTO tags(id,name,rgb) VALUES(?1,?2,?3) ON CONFLICT(id) DO UPDATE SET name=excluded.name,rgb=excluded.rgb", tag.Id, tag.Name, tag.Rgb);
        }
    }

    public void SaveTags(IReadOnlyCollection<SessionTag> tags) => Transaction(() => SaveCatalog(tags));

    /// Sessions keep their time. The tags after the deleted one move up, so the next one becomes the project.
    public void DeleteTag(string id) => Transaction(() =>
    {
        // Positions are unique within a session, so rows move away first and come back one lower.
        Sql("""
            UPDATE session_tags SET position=position+1000000 WHERE position>(
                SELECT position FROM session_tags AS gone WHERE gone.session_id=session_tags.session_id AND gone.tag_id=?1)
            """, id);
        Sql("DELETE FROM session_tags WHERE tag_id=?1", id);
        Sql("DELETE FROM tags WHERE id=?1", id);
        Sql("UPDATE session_tags SET position=position-1000001 WHERE position>=1000000");
    });

    public void RestoreTag(SessionTag tag, IEnumerable<Session> rows) => Transaction(() =>
    {
        SaveCatalog([.. Catalog(), tag]);
        foreach (var row in rows) ReplaceTags(row);
    });

    public void Clear(bool tags) => Transaction(() => Sql(tags ? "DELETE FROM sessions; DELETE FROM tags" : "DELETE FROM sessions"));

    public void Save(Session s, IReadOnlyCollection<SessionTag>? catalog = null) => Transaction(() =>
    {
        if (catalog is not null) SaveCatalog(catalog);
        Write(s);
    });

    private void Write(Session s)
    {
        if (!SessionTag.ValidId(s.Id) || !(s.Checkpoint >= s.Start) || !((s.End ?? s.Start) >= s.Start)) throw new Problem("Проверь время сессии");
        // Stored sessions never overlap, so the last one that starts before the new end also ends last.
        // Checking that single row keeps every write an index lookup.
        var changed = Cached("""
            INSERT INTO sessions(id,start,end,checkpoint,reason,title,notes)
            SELECT ?1,?2,?3,?4,?5,?6,?7 WHERE NOT EXISTS(
                SELECT 1 FROM (SELECT end FROM sessions WHERE id<>?1 AND start<coalesce(?3,9e999)
                    ORDER BY start DESC,end IS NULL DESC,end DESC LIMIT 1)
                WHERE end IS NULL OR end>?2)
            ON CONFLICT(id) DO UPDATE SET start=excluded.start,end=excluded.end,
            checkpoint=excluded.checkpoint,reason=excluded.reason,title=excluded.title,notes=excluded.notes
            """, s.Id, s.Start.Seconds, s.End?.Seconds, s.Checkpoint.Seconds, s.Reason, s.Title, s.Notes);
        if (changed != 1) throw new Problem("Это время уже занято другой сессией.");
        ReplaceTags(s);
    }

    private void ReplaceTags(Session s)
    {
        Cached("DELETE FROM session_tags WHERE session_id=?1", s.Id);
        for (var i = 0; i < s.Tags.Count; i++) Cached("INSERT INTO session_tags(session_id,tag_id,position) VALUES(?1,?2,?3)", s.Id, s.Tags[i].Id, i);
    }

    public void Checkpoint(Instant at) => Guarded(() => Sql("UPDATE sessions SET checkpoint=?1 WHERE end IS NULL AND start<=?1", at.Seconds));

    public void Batch(IEnumerable<Session> rows, bool deleting = false, bool inserting = false, IReadOnlyCollection<SessionTag>? catalog = null) => Transaction(() =>
    {
        var existing = Read().ToDictionary(s => s.Id);
        if (catalog is not null) SaveCatalog(catalog);
        var seen = new HashSet<string>();
        foreach (var row in rows)
        {
            existing.TryGetValue(row.Id, out var prior);
            if (!seen.Add(row.Id) || row.End is null || (inserting ? prior is not null : prior?.End is null)) throw new Problem("Проверь время сессии");
            if (deleting) { Remove(row.Id); continue; }
            // Compare under the write lock. Time changes and undo still run the overlap check.
            if (prior is null || prior.Start != row.Start || prior.End != row.End || prior.Checkpoint != row.Checkpoint || prior.Reason != row.Reason)
            {
                Write(row);
                continue;
            }
            if (prior.Title != row.Title || prior.Notes != row.Notes)
                Cached("UPDATE sessions SET title=?1,notes=?2 WHERE id=?3 AND end IS NOT NULL", row.Title, row.Notes, row.Id);
            if (!prior.Tags.SequenceEqual(row.Tags)) ReplaceTags(row);
        }
    });

    private void Remove(string id) => Cached("DELETE FROM sessions WHERE id=?1 AND end IS NOT NULL", id);

    /// A start that was stopped straight away leaves no session behind.
    public void DiscardRunning(string id) => Guarded(() => Sql("DELETE FROM sessions WHERE id=?1 AND end IS NULL", id));

    public List<Session> Check()
    {
        if (Guarded(() => Scalar("PRAGMA quick_check") as string) != "ok") throw new Problem("Копия повреждена");
        return Read();
    }

    /// Writes a verified copy next to the destination and swaps it in.
    public void CopyTo(string destination)
    {
        destination = System.IO.Path.GetFullPath(destination);
        if (destination == Path) throw new Problem("Выбери другое место для копии.");
        var temp = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(destination)!, $".{Guid.NewGuid()}.sqlite");
        try
        {
            using (var other = new Store(temp))
            {
                Guarded(() => { db.BackupDatabase(other.db); return 0; });
                other.Check();
            }
            File.Move(temp, destination, true);
        }
        finally { File.Delete(temp); }
    }

    public void Restore(string backup)
    {
        using var input = new Store(backup, true);
        var rows = input.Check();
        if (rows.Any(r => (r.End ?? r.Checkpoint) > Instant.Now)) throw new Problem("В копии есть будущие даты.");
        Transaction(() =>
        {
            Sql("DELETE FROM sessions; DELETE FROM tags");
            SaveCatalog(input.Catalog());
            foreach (var row in rows) Write(row);
        });
    }
}
