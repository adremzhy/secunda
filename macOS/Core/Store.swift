import Foundation
import SQLite3

struct Problem: LocalizedError {
    let message: String
    init(_ text: String) { message = text }
    var errorDescription: String? { message }
}

final class Store {
    private var db: OpaquePointer?
    private var hasTags = false
    private var hasDetails = false
    // Restores and group edits run the same few statements thousands of times.
    private var prepared: [String:OpaquePointer] = [:]
    static let schema: Int32 = 3
    let url: URL

    // The SQLite in macOS fails with "disk I/O error" when a process writes through one connection
    // and has the same file open read-only in another. `live` reads the working database without that.
    init(_ url: URL, readOnly: Bool = false, live: Bool = false) throws {
        self.url = url
        if !readOnly {
            try FileManager.default.createDirectory(at:url.deletingLastPathComponent(),withIntermediateDirectories:true)
        }
        let mode = !readOnly ? SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE : live ? SQLITE_OPEN_READWRITE : SQLITE_OPEN_READONLY
        guard sqlite3_open_v2(url.path,&db,mode,nil) == SQLITE_OK else {
            sqlite3_close(db)
            db = nil
            throw Problem("Не удалось открыть базу")
        }
        sqlite3_busy_timeout(db,2000)
        try sql("PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON")
        if readOnly { try sql("PRAGMA query_only=ON") }
        let version = try statement("PRAGMA user_version")
        guard sqlite3_step(version) == SQLITE_ROW else { sqlite3_finalize(version); throw failure() }
        let current = sqlite3_column_int(version,0)
        sqlite3_finalize(version)
        guard current <= Self.schema else {
            throw Problem("База создана более новой версией Secunda. Обнови приложение.")
        }
        hasTags = current >= 3
        if !readOnly {
            try sql("""
                PRAGMA synchronous=FULL;
                CREATE TABLE IF NOT EXISTS sessions(
                id TEXT PRIMARY KEY NOT NULL, start REAL NOT NULL, end REAL,
                checkpoint REAL NOT NULL, reason TEXT NOT NULL,
                CHECK(end IS NULL OR end>=start));
                CREATE UNIQUE INDEX IF NOT EXISTS single_running ON sessions((1)) WHERE end IS NULL;
                CREATE INDEX IF NOT EXISTS by_start ON sessions(start);
                """)
        }
        let info = try statement("SELECT name FROM pragma_table_info('sessions')")
        var names = Set<String>()
        while sqlite3_step(info) == SQLITE_ROW {
            names.insert(String(cString:sqlite3_column_text(info,0)))
        }
        sqlite3_finalize(info)
        hasDetails = names.contains("title") && names.contains("notes")
        if !readOnly && !hasTags {
            try sql("BEGIN IMMEDIATE")
            do {
                if !names.contains("title") { try sql("ALTER TABLE sessions ADD COLUMN title TEXT") }
                if !names.contains("notes") { try sql("ALTER TABLE sessions ADD COLUMN notes TEXT") }
                try sql("""
                    CREATE TABLE tags(id TEXT PRIMARY KEY NOT NULL, name TEXT NOT NULL,
                        rgb INTEGER NOT NULL CHECK(rgb BETWEEN 0 AND 16777215));
                    CREATE TABLE session_tags(
                        session_id TEXT NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                        tag_id TEXT NOT NULL REFERENCES tags(id), position INTEGER NOT NULL CHECK(position>=0),
                        PRIMARY KEY(session_id,tag_id), UNIQUE(session_id,position));
                    PRAGMA user_version=3;
                    """)
                try sql("COMMIT")
                hasDetails = true
                hasTags = true
            } catch {
                try? sql("ROLLBACK")
                throw error
            }
        }
    }

    deinit {
        prepared.values.forEach { sqlite3_finalize($0) }
        sqlite3_close(db)
    }

    private func failure() -> Problem { Problem("SQLite — " + String(cString:sqlite3_errmsg(db))) }

    private func sql(_ query: String) throws {
        guard sqlite3_exec(db,query,nil,nil,nil) == SQLITE_OK else { throw failure() }
    }

    private func statement(_ query: String) throws -> OpaquePointer {
        var p: OpaquePointer?
        guard sqlite3_prepare_v2(db,query,-1,&p,nil) == SQLITE_OK, let p else { throw failure() }
        return p
    }

    private func cached(_ query: String) throws -> OpaquePointer {
        if let p = prepared[query] {
            sqlite3_reset(p)
            sqlite3_clear_bindings(p)
            return p
        }
        let p = try statement(query)
        prepared[query] = p
        return p
    }

    func count() throws -> Int {
        let p = try statement("SELECT count(*) FROM sessions")
        defer { sqlite3_finalize(p) }
        guard sqlite3_step(p) == SQLITE_ROW else { throw failure() }
        return Int(sqlite3_column_int64(p,0))
    }

    func catalog() throws -> [SessionTag] {
        guard hasTags else { return [] }
        let query = try statement("SELECT id,name,rgb FROM tags ORDER BY name COLLATE NOCASE")
        defer { sqlite3_finalize(query) }
        var tags: [SessionTag] = []
        var keys = Set<String>()
        while true {
            switch sqlite3_step(query) {
            case SQLITE_DONE: return tags
            case SQLITE_ROW:
                guard let id = sqlite3_column_text(query,0), let name = sqlite3_column_text(query,1)
                else { throw Problem("Повреждённый тег") }
                let tag = SessionTag(id:String(cString:id),name:String(cString:name),rgb:Int(sqlite3_column_int(query,2)))
                guard UUID(uuidString:tag.id) != nil, !tag.key.isEmpty, (0...0xffffff).contains(tag.rgb),
                      keys.insert(tag.key).inserted else { throw Problem("Повреждённый тег") }
                tags.append(tag)
            default: throw failure()
            }
        }
    }

    private func assignments() throws -> [String:[SessionTag]] {
        guard hasTags else { return [:] }
        let lookup = Dictionary(try catalog().map { ($0.id,$0) },uniquingKeysWith:{ first,_ in first })
        let query = try statement("SELECT session_id,tag_id,position FROM session_tags ORDER BY session_id,position")
        defer { sqlite3_finalize(query) }
        var links: [String:[SessionTag]] = [:]
        while true {
            switch sqlite3_step(query) {
            case SQLITE_DONE: return links
            case SQLITE_ROW:
                guard let row = sqlite3_column_text(query,0), let id = sqlite3_column_text(query,1),
                      let tag = lookup[String(cString:id)] else { throw Problem("Повреждённый тег") }
                let key = String(cString:row)
                guard links[key,default:[]].count == Int(sqlite3_column_int(query,2)) else { throw Problem("Повреждённый тег") }
                links[key,default:[]].append(tag)
            default: throw failure()
            }
        }
    }

    func read() throws -> [Session] {
        var links = try assignments()
        // Old backups remain readable without altering the original file.
        let details = hasDetails ? "title,notes" : "NULL,NULL"
        let p = try statement("SELECT id,start,end,checkpoint,reason,\(details) FROM sessions ORDER BY start DESC,end IS NULL DESC,end DESC")
        defer { sqlite3_finalize(p) }
        var result: [Session] = []
        var previous = Date.distantFuture
        while true {
            switch sqlite3_step(p) {
            case SQLITE_DONE:
                guard links.isEmpty else { throw Problem("Повреждённый тег") }
                return result
            case SQLITE_ROW:
                guard let id = sqlite3_column_text(p,0), let reason = sqlite3_column_text(p,4) else { throw Problem("Неверная запись") }
                let start = Date(timeIntervalSince1970:sqlite3_column_double(p,1))
                let end = sqlite3_column_type(p,2) == SQLITE_NULL ? nil : Date(timeIntervalSince1970:sqlite3_column_double(p,2))
                var s = Session(start,end)
                s.id = String(cString:id)
                s.tags = links.removeValue(forKey:s.id)
                s.checkpoint = Date(timeIntervalSince1970:sqlite3_column_double(p,3))
                s.reason = String(cString:reason)
                s.title = sqlite3_column_text(p,5).map { String(cString:$0) }
                s.notes = sqlite3_column_text(p,6).map { String(cString:$0) }
                guard UUID(uuidString:s.id) != nil, start.timeIntervalSince1970 >= 0,
                      s.checkpoint >= start, s.checkpoint < Date.distantFuture,
                      (end ?? .distantFuture) <= previous, (end ?? start) >= start,
                      ["sleep","idle","manual","recovered","quit"].contains(s.reason)
                else { throw Problem("Повреждённая или пересекающаяся сессия") }
                result.append(s)
                previous = start
            default: throw failure()
            }
        }
    }

    private func saveCatalog(_ tags: [SessionTag]) throws {
        guard Set(tags.map(\.key)).count == tags.count else { throw Problem("Такой тег уже есть") }
        let query = try statement("""
            INSERT INTO tags(id,name,rgb) VALUES(?,?,?)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name,rgb=excluded.rgb
            """)
        defer { sqlite3_finalize(query) }
        let copy = unsafeBitCast(-1,to:sqlite3_destructor_type.self)
        for tag in tags {
            guard UUID(uuidString:tag.id) != nil, !tag.key.isEmpty else { throw Problem("Повреждённый тег") }
            sqlite3_reset(query)
            sqlite3_bind_text(query,1,tag.id,-1,copy)
            sqlite3_bind_text(query,2,tag.name,-1,copy)
            sqlite3_bind_int64(query,3,Int64(tag.rgb))
            guard sqlite3_step(query) == SQLITE_DONE else { throw failure() }
        }
    }

    private func transaction(_ work: () throws -> Void) throws {
        try sql("BEGIN IMMEDIATE")
        do {
            try work()
            try sql("COMMIT")
        } catch { try? sql("ROLLBACK"); throw error }
    }

    func saveTags(_ tags: [SessionTag]) throws {
        try transaction { try saveCatalog(tags) }
    }

    // Sessions keep their time. The tags after the deleted one move up, so the next one becomes the project.
    func deleteTag(_ id: String) throws {
        let shift = 1_000_000
        try transaction {
            for query in ["""
                UPDATE session_tags SET position=position+\(shift) WHERE position>(
                    SELECT position FROM session_tags AS gone WHERE gone.session_id=session_tags.session_id AND gone.tag_id=?1)
                """,
                "DELETE FROM session_tags WHERE tag_id=?1",
                "DELETE FROM tags WHERE id=?1"] {
                let p = try statement(query)
                defer { sqlite3_finalize(p) }
                sqlite3_bind_text(p,1,id,-1,unsafeBitCast(-1,to:sqlite3_destructor_type.self))
                guard sqlite3_step(p) == SQLITE_DONE else { throw failure() }
            }
            // Positions are unique within a session, so rows move away first and come back one lower.
            try sql("UPDATE session_tags SET position=position-\(shift+1) WHERE position>=\(shift)")
        }
    }

    func restoreTag(_ tag: SessionTag, in rows: [Session]) throws {
        try transaction {
            try saveCatalog(catalog()+[tag])
            for row in rows { try replaceTags(row) }
        }
    }

    func clear(tags: Bool) throws {
        try transaction { try sql(tags ? "DELETE FROM sessions; DELETE FROM tags" : "DELETE FROM sessions") }
    }

    func save(_ s: Session, catalog tags: [SessionTag]? = nil) throws {
        try sql("BEGIN IMMEDIATE")
        do {
            if let tags { try saveCatalog(tags) }
            try write(s)
            try sql("COMMIT")
        } catch { try? sql("ROLLBACK"); throw error }
    }

    private func write(_ s: Session) throws {
        guard UUID(uuidString:s.id) != nil, s.checkpoint >= s.start, (s.end ?? s.start) >= s.start else { throw Problem("Проверь время сессии") }
        // Stored sessions never overlap, so the last one that starts before the new end also ends last.
        // Checking that single row keeps every write an index lookup.
        let p = try cached("""
            INSERT INTO sessions(id,start,end,checkpoint,reason,title,notes)
            SELECT ?1,?2,?3,?4,?5,?6,?7 WHERE NOT EXISTS(
                SELECT 1 FROM (SELECT end FROM sessions WHERE id<>?1 AND start<coalesce(?3,9e999)
                    ORDER BY start DESC,end IS NULL DESC,end DESC LIMIT 1)
                WHERE end IS NULL OR end>?2)
            ON CONFLICT(id) DO UPDATE SET start=excluded.start,end=excluded.end,
            checkpoint=excluded.checkpoint,reason=excluded.reason,title=excluded.title,notes=excluded.notes
            """)
        defer { sqlite3_reset(p) }
        let copy = unsafeBitCast(-1,to:sqlite3_destructor_type.self)
        sqlite3_bind_text(p,1,s.id,-1,copy)
        sqlite3_bind_double(p,2,s.start.timeIntervalSince1970)
        if let end = s.end { sqlite3_bind_double(p,3,end.timeIntervalSince1970) } else { sqlite3_bind_null(p,3) }
        sqlite3_bind_double(p,4,s.checkpoint.timeIntervalSince1970)
        sqlite3_bind_text(p,5,s.reason,-1,copy)
        if let title = s.title { sqlite3_bind_text(p,6,title,-1,copy) }
        if let notes = s.notes { sqlite3_bind_text(p,7,notes,-1,copy) }
        guard sqlite3_step(p) == SQLITE_DONE else { throw failure() }
        guard sqlite3_changes(db) == 1 else { throw Problem("Это время уже занято другой сессией.") }
        try replaceTags(s)
    }

    private func replaceTags(_ s:Session) throws {
        let copy = unsafeBitCast(-1,to:sqlite3_destructor_type.self)
        let clear = try cached("DELETE FROM session_tags WHERE session_id=?")
        defer { sqlite3_reset(clear) }
        sqlite3_bind_text(clear,1,s.id,-1,copy)
        guard sqlite3_step(clear) == SQLITE_DONE else { throw failure() }
        guard let tags = s.tags else { return }
        let link = try cached("INSERT INTO session_tags(session_id,tag_id,position) VALUES(?,?,?)")
        defer { sqlite3_reset(link) }
        for (index,tag) in tags.enumerated() {
            sqlite3_reset(link)
            sqlite3_bind_text(link,1,s.id,-1,copy)
            sqlite3_bind_text(link,2,tag.id,-1,copy)
            sqlite3_bind_int64(link,3,Int64(index))
            guard sqlite3_step(link) == SQLITE_DONE else { throw failure() }
        }
    }

    func checkpoint(_ date: Date) throws {
        let p = try statement("UPDATE sessions SET checkpoint=? WHERE end IS NULL AND start<=?")
        defer { sqlite3_finalize(p) }
        sqlite3_bind_double(p,1,date.timeIntervalSince1970)
        sqlite3_bind_double(p,2,date.timeIntervalSince1970)
        guard sqlite3_step(p) == SQLITE_DONE else { throw failure() }
    }

    // Each group either commits in full or leaves the previous history untouched.
    func batch(_ rows: [Session], deleting: Bool = false, inserting: Bool = false, catalog: [SessionTag]? = nil) throws {
        try sql("BEGIN IMMEDIATE")
        do {
            let existing = Dictionary(uniqueKeysWithValues:try read().map { ($0.id,$0) })
            if let catalog { try saveCatalog(catalog) }
            let metadata = try statement("UPDATE sessions SET title=?,notes=? WHERE id=? AND end IS NOT NULL")
            defer { sqlite3_finalize(metadata) }
            let copy = unsafeBitCast(-1,to:sqlite3_destructor_type.self)
            var seen = Set<String>()
            for row in rows {
                let prior = existing[row.id]
                guard seen.insert(row.id).inserted, row.end != nil, inserting ? prior == nil : prior?.end != nil
                else { throw Problem("Проверь время сессии") }
                if deleting { try remove(row.id); continue }
                // Compare under the write lock. Time changes and undo still run the overlap check.
                guard let prior, prior.start == row.start, prior.end == row.end,
                      prior.checkpoint == row.checkpoint, prior.reason == row.reason else {
                    try write(row)
                    continue
                }
                if prior.title != row.title || prior.notes != row.notes {
                    sqlite3_reset(metadata)
                    sqlite3_clear_bindings(metadata)
                    if let title = row.title { sqlite3_bind_text(metadata,1,title,-1,copy) }
                    if let notes = row.notes { sqlite3_bind_text(metadata,2,notes,-1,copy) }
                    sqlite3_bind_text(metadata,3,row.id,-1,copy)
                    guard sqlite3_step(metadata) == SQLITE_DONE, sqlite3_changes(db) == 1 else { throw failure() }
                }
                if prior.tags != row.tags { try replaceTags(row) }
            }
            try sql("COMMIT")
        } catch { try? sql("ROLLBACK"); throw error }
    }

    func remove(_ id: String) throws {
        let p = try statement("DELETE FROM sessions WHERE id=? AND end IS NOT NULL")
        defer { sqlite3_finalize(p) }
        sqlite3_bind_text(p,1,id,-1,unsafeBitCast(-1,to:sqlite3_destructor_type.self))
        guard sqlite3_step(p) == SQLITE_DONE else { throw failure() }
    }

    // A start that was stopped straight away leaves no session behind.
    func discardRunning(_ id: String) throws {
        let p = try statement("DELETE FROM sessions WHERE id=? AND end IS NULL")
        defer { sqlite3_finalize(p) }
        sqlite3_bind_text(p,1,id,-1,unsafeBitCast(-1,to:sqlite3_destructor_type.self))
        guard sqlite3_step(p) == SQLITE_DONE else { throw failure() }
    }

    @discardableResult func check() throws -> [Session] {
        let p = try statement("PRAGMA quick_check")
        defer { sqlite3_finalize(p) }
        guard sqlite3_step(p) == SQLITE_ROW,let text = sqlite3_column_text(p,0),String(cString:text)=="ok" else { throw Problem("Копия повреждена") }
        return try read()
    }

    func copy(to destination: URL) throws {
        let fm = FileManager.default
        guard destination.standardizedFileURL != url.standardizedFileURL else { throw Problem("Выбери другое место для копии.") }
        let temp = destination.deletingLastPathComponent().appendingPathComponent(".\(UUID().uuidString).sqlite")
        defer { try? fm.removeItem(at:temp) }
        do {
            let other = try Store(temp)
            guard let backup = sqlite3_backup_init(other.db,"main",db,"main") else { throw other.failure() }
            let step = sqlite3_backup_step(backup,-1)
            let finish = sqlite3_backup_finish(backup)
            guard step == SQLITE_DONE,finish == SQLITE_OK else { throw other.failure() }
            try other.check()
        }
        if fm.fileExists(atPath:destination.path) {
            _ = try fm.replaceItemAt(destination,withItemAt:temp)
        } else { try fm.moveItem(at:temp,to:destination) }
    }

    func restore(from backup: URL) throws {
        let input = try Store(backup,readOnly:true)
        let rows = try input.check()
        guard rows.allSatisfy({ ($0.end ?? $0.checkpoint) <= Date() }) else { throw Problem("В копии есть будущие даты.") }
        try sql("BEGIN IMMEDIATE")
        do {
            try sql("DELETE FROM sessions; DELETE FROM tags")
            try saveCatalog(input.catalog())
            for row in rows { try write(row) }
            try sql("COMMIT")
        } catch { try? sql("ROLLBACK"); throw error }
    }
}

enum Archive {
    // Every Mac writes to its own folder, so computers sharing iCloud Drive keep separate copies.
    static func folder(in root: URL, name: String, id: String) -> URL {
        let suffix = "-" + id
        let known = (try? FileManager.default.contentsOfDirectory(at:root,includingPropertiesForKeys:nil)) ?? []
        if let match = known.first(where:{ $0.lastPathComponent.hasSuffix(suffix) && $0.hasDirectoryPath }) { return match }
        let safe = name.components(separatedBy:CharacterSet(charactersIn:"/:\\").union(.controlCharacters)).joined(separator:" ")
            .trimmingCharacters(in:CharacterSet(charactersIn:". "))
        return root.appendingPathComponent((safe.isEmpty ? "Mac" : safe)+suffix,isDirectory:true)
    }

    // Offered when the app starts with a new database. This Mac's copies come first.
    static func newest(in root: URL, own: URL) -> Copy? {
        let fm = FileManager.default
        func best(_ folder: URL) -> Copy? {
            let files = (try? fm.contentsOfDirectory(at:folder,includingPropertiesForKeys:[.contentModificationDateKey])) ?? []
            return files.filter { $0.pathExtension == "sqlite" && !$0.lastPathComponent.hasPrefix(".") }.compactMap { url in
                guard let count = try? Store(url,readOnly:true).count(), count > 0 else { return nil }
                let date = (try? url.resourceValues(forKeys:[.contentModificationDateKey]))?.contentModificationDate
                return Copy(url:url,count:count,date:date ?? .distantPast)
            }.max { $0.date < $1.date }
        }
        if let copy = best(own) ?? best(root) { return copy }
        let others = (try? fm.contentsOfDirectory(at:root,includingPropertiesForKeys:[.isDirectoryKey])) ?? []
        return others.filter { $0.hasDirectoryPath && $0.lastPathComponent != own.lastPathComponent }
            .compactMap(best).max { $0.date < $1.date }
    }

    struct Copy: Equatable, Sendable {
        let url: URL
        let count: Int
        let date: Date
    }

    // Rotation would replace a full history with a nearly empty one within minutes.
    // Set the previous copy aside first. Rotation never touches Kept files.
    static func shrank(from old: Int, to new: Int) -> Bool { old >= 5 && new * 2 < old }

    static func update(source: URL, folder: URL, now: Date = Date()) throws {
        let fm = FileManager.default
        try fm.createDirectory(at:folder,withIntermediateDirectories:true)
        let store = try Store(source,readOnly:true,live:true)
        let latest = folder.appendingPathComponent("Latest.sqlite")
        if let prior = try? Store(latest,readOnly:true).count(), shrank(from:prior,to:try store.count()) {
            let kept = folder.appendingPathComponent("Kept-\(Clock.date(now,"yyyyMMdd-HHmmss")).sqlite")
            if !fm.fileExists(atPath:kept.path) { try fm.copyItem(at:latest,to:kept) }
        }
        try store.copy(to:latest)
        let files = try fm.contentsOfDirectory(at:folder,includingPropertiesForKeys:nil)
        for (format,count) in [("yyyy-MM-dd",30),("yyyy-MM",12)] {
            let name = "Secunda-\(Clock.date(now,format)).sqlite"
            let target = folder.appendingPathComponent(name)
            // Keep the most recent validated state for each day and month.
            let temp = folder.appendingPathComponent(".\(UUID().uuidString).sqlite")
            defer { try? fm.removeItem(at:temp) }
            try fm.copyItem(at:latest,to:temp)
            if fm.fileExists(atPath:target.path) {
                _ = try fm.replaceItemAt(target,withItemAt:temp)
            } else { try fm.moveItem(at:temp,to:target) }
            let pattern = format == "yyyy-MM" ? #"^Secunda-[0-9]{4}-[0-9]{2}\.sqlite$"# : #"^Secunda-[0-9]{4}-[0-9]{2}-[0-9]{2}\.sqlite$"#
            let old = files.filter { $0.lastPathComponent.range(of:pattern,options:.regularExpression) != nil && $0 != target }
            for item in old.sorted(by:{$0.lastPathComponent > $1.lastPathComponent}).dropFirst(count-1) {
                try fm.removeItem(at:item)
            }
        }
    }

    static func export(_ rows: [Session], json: Bool) throws -> Data {
        if json {
            let encoder = JSONEncoder()
            encoder.dateEncodingStrategy = .iso8601
            encoder.outputFormatting = [.prettyPrinted,.sortedKeys]
            return try encoder.encode(rows)
        }
        let iso = ISO8601DateFormatter()
        func quoted(_ value: String?) -> String {
            let escaped = (value ?? "").replacingOccurrences(of:"\"",with:"\"\"")
            return "\"\(escaped)\""
        }
        var csv = "id,start_utc,end_utc,seconds,reason,title,notes,project,tags\r\n"
        for row in rows {
            let end = row.end.map { iso.string(from:$0) } ?? ""
            let seconds = Int((row.end ?? row.checkpoint).timeIntervalSince(row.start))
            let names = row.tags?.map(\.name).joined(separator:"; ")
            csv += "\(row.id),\(iso.string(from:row.start)),\(end),\(seconds),\(row.reason),\(quoted(row.title)),\(quoted(row.notes)),\(quoted(row.project?.name)),\(quoted(names))\r\n"
        }
        return Data(csv.utf8)
    }
}
