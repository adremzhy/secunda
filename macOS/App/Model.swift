import AppKit
import SwiftUI
import WidgetKit
import ServiceManagement

@MainActor
final class Model: ObservableObject {
    @Published var language: AppLanguage = .ru {
        didSet {
            guard language != oldValue else { return }
            defaults.set(language.rawValue,forKey:"language")
            publish()
            changed?()
        }
    }
    @Published private(set) var tags: [SessionTag] = []
    @Published private(set) var sessions: [Session] = []
    @Published var preferences = Preferences() {
        didSet {
            if let data = try? JSONEncoder().encode(preferences) { defaults.set(data,forKey:"settings") }
            if oldValue.streak != preferences.streak || oldValue.theme != preferences.theme || oldValue.options != preferences.options { publish() }
            if (oldValue.folder != preferences.folder || !oldValue.backup) && preferences.backup { backup() }
            changed?()
        }
    }
    @Published var choosing = false
    @Published var about = false
    var showingReport = false
    @Published var reportRequest: SessionTag?
    private enum Change {
        case deleted([Session])
        case edited([Session])
        case tagEdited(SessionTag)
        case tagDeleted(SessionTag,[Session],automatic:Bool)
    }
    private var changes: [Change] = []
    var canUndo: Bool { !changes.isEmpty && recovery == nil }
    // The tag window hides everything else, so it only offers to undo its own changes.
    var canUndoTag: Bool {
        switch changes.last {
        case .tagEdited, .tagDeleted: canUndo
        default: false
        }
    }
    var managingTags = false
    private func remember(_ change: Change) {
        changes.append(change)
        if changes.count > 30 { changes.removeFirst() }
    }
    var reveal: (() -> Void)?
    @Published var warning: String?
    @Published private var backups: BackupState
    var backupStatus: String { backups.text(language) }
    @Published private(set) var offer: Archive.Copy?
    @Published var login = SMAppService.mainApp.status == .enabled
    @Published var today = Calendar.current.startOfDay(for:Date())
    @Published var recovery: Session?
    @Published var edit: Session?
    @Published var selected: Date?
    @Published var month = Date()
    private let defaults: UserDefaults
    private let queue = BackupQueue()
    private let directory: URL
    private var store: Store?
    private var timer: Timer?
    private var returnTimer: Timer?
    // Set while the screen is locked. Typing a password does not count as coming back.
    var locked = false
    // Called once when someone is back at the Mac after an automatic pause.
    var returned: ((Session) -> Void)?
    private var lastSave = Date.distantPast
    private let testing: Bool
    private let factory: Preferences
    var changed: (() -> Void)?
    var refreshStatus: (() -> Void)?
    private var closedCache: History?
    private struct ReportKey: Equatable {
        let filter: TagFilter
        let period: ReportPeriod
        let from, to, day: Date
        let calendar: Calendar
        let minute: Int?
    }
    private var lastReport: (ReportKey, Report)?

    func clearReport() { lastReport = nil }

    func report(filter:TagFilter, period:ReportPeriod, now:Date, from:Date, to:Date) -> Report {
        let cal = Calendar.current
        let key = ReportKey(filter:filter,period:period,from:from,to:to,day:cal.startOfDay(for:now),
                            calendar:cal,minute:live == nil ? nil : Int(now.timeIntervalSince1970/60))
        if let (prior,report) = lastReport, prior == key { return report }
        let result = Report(sessions,filter:filter,period:period,now:now,from:from,to:to,calendar:cal)
        lastReport = (key,result)
        return result
    }

    // Only completed sessions are reusable. Never cache a partial day after a clock rollback.
    private func closedHistory(at now:Date) -> History {
        let cal = Calendar.current
        let closed = sessions.dropFirst(live == nil ? 0 : 1)
        let complete = (closed.first?.end ?? .distantPast) <= now
        if complete, let h = closedCache, h.calendar == cal, h.today == cal.startOfDay(for:now) { return h }
        let h = History(Array(closed),now:now,calendar:cal)
        if complete { closedCache = h }
        return h
    }

    func history(at now:Date) -> History {
        var h = closedHistory(at:now)
        if let live { h.add(start:live.start,end:now) }
        return h
    }

    func todaySeconds(at now:Date) -> Double {
        let h = closedHistory(at:now)
        return h[h.today] + (live.map { max(0,now.timeIntervalSince(max($0.start,h.today))) } ?? 0)
    }
    var live: Session? { sessions.first.flatMap { $0.end == nil ? $0 : nil } }
    var paused: Bool { ["idle","sleep"].contains(sessions.first?.reason ?? "") && live == nil }
    var snapshot: Snapshot { Snapshot(sessions:sessions,showStreak:preferences.streak,paused:paused,language:language,theme:preferences.theme,goalMinutes:preferences.options.goal ? preferences.options.minutes : nil,asksForProject:preferences.options.mode == .ask) }
    var database: URL { directory.appendingPathComponent("CodeTime.sqlite") }

    init(testDirectory: URL? = nil) {
        testing = testDirectory != nil
        var initial = Preferences()
        if let testDirectory { initial.folder = testDirectory.appendingPathComponent("Backups").path }
        factory = initial
        directory = testDirectory ?? URL.applicationSupportDirectory.appendingPathComponent("CodeTime")
        defaults = testDirectory.flatMap { UserDefaults(suiteName:$0.appendingPathComponent("Settings").path) } ?? .standard
        let upgraded = !testing && LegacySettings.adopt(defaults.persistentDomain(forName:LegacySettings.domain) ?? [:],into:defaults)
        backups = BackupState(defaults)
        language = AppLanguage(rawValue:defaults.string(forKey:"language") ?? "") ?? (testing || defaults.data(forKey:"settings") != nil ? .ru : .preferred(Locale.preferredLanguages))
        if let data = defaults.data(forKey:"settings"), let p = try? JSONDecoder().decode(Preferences.self,from:data) { preferences = p }
        if testing { preferences.folder = factory.folder }
        let fresh = !FileManager.default.fileExists(atPath:database.path)
        do {
            let opened = try Store(database)
            try opened.check()
            store = opened
            try reload()
            try recover()
        } catch { warning = error.localizedDescription }
        if fresh { defaults.set(true,forKey:"offerRestore") }
        // macOS ties login items to the old identifier too.
        if upgraded, !login {
            if preferences.options.onLogin { loginChange(true) }
            else if warning == nil { warning = "CodeTime обновлён. Если нужен запуск при входе в macOS, включи его снова в настройках." }
        }
    }

    private func recover() throws {
        if let s = live, s.checkpoint.timeIntervalSince(s.start) < 1 {
            try store?.discardRunning(s.id)
            try reload()
        } else if var s = live {
            s.finish(at:s.checkpoint,reason:"recovered")
            try store?.save(s)
            recovery = s
            try reload()
        } else if let s = sessions.first, s.reason == "recovered" { recovery = s }
    }

    func loginChange(_ enable: Bool) {
        do {
            if enable { try SMAppService.mainApp.register() }
            else { try SMAppService.mainApp.unregister() }
            if SMAppService.mainApp.status == .requiresApproval {
                warning = "Разреши запуск CodeTime в настройках macOS → Основные → Объекты входа."
            }
        } catch { warning = error.localizedDescription }
        login = SMAppService.mainApp.status == .enabled
        if !enable { preferences.options.onLogin = false }
    }

    func launch() {
        if !testing && !defaults.bool(forKey:"didOfferLogin") {
            defaults.set(true,forKey:"didOfferLogin")
            if !login { loginChange(true) }
        }
        publish()
        schedule()
        findBackup()
    }

    // A new database next to existing copies usually means a reinstall or a new Mac.
    func findBackup() {
        guard sessions.isEmpty, store != nil, defaults.bool(forKey:"offerRestore") else { return }
        queue.find(in:URL(fileURLWithPath:preferences.folder,isDirectory:true),machine:.current) { [weak self] copy in
            Task { @MainActor in
                guard let self, self.sessions.isEmpty else { return }
                self.offer = copy
            }
        }
    }

    func answerOffer(restore accepted: Bool) {
        guard let copy = offer else { return }
        if accepted {
            do { try restore(copy.url) } catch { warning = error.localizedDescription; return }
        }
        defaults.set(false,forKey:"offerRestore")
        offer = nil
    }

    private func schedule() {
        timer?.invalidate()
        guard !testing, live != nil else { return }
        timer = Timer.scheduledTimer(withTimeInterval:15,repeats:true) { [weak self] _ in
            MainActor.assumeIsolated { self?.check() }
        }
        timer?.tolerance = 1
    }

    private func reload() throws {
        guard let store else { throw Problem("База недоступна. Восстанови её из копии в настройках.") }
        tags = try store.catalog()
        sessions = try store.read()
        closedCache = nil
        clearReport()
        if !sessions.isEmpty {
            if offer != nil { offer = nil }
            if defaults.bool(forKey:"offerRestore") { defaults.set(false,forKey:"offerRestore") }
        }
    }

    func widgetSnapshot(now: Date) -> Snapshot {
        var summary = snapshot
        let closed = closedHistory(at:now)
        summary.recentIntervals = sessions.lazy.prefix { ($0.end ?? now) > closed.today }
            .filter { $0.start <= now }.prefix(3).map {
                WidgetInterval(start:max($0.start,closed.today),end:$0.end)
            }
        summary.sessions = closed.recent(32).compactMap { day in
            let seconds = closed[day]
            return seconds > 0 ? Session(day,day.addingTimeInterval(seconds)) : nil
        }
        let visible = preferences.options.showProjects
        if let live {
            var active = Session(live.start)
            if visible, let tag = live.project { active.tags = [tag] }
            summary.sessions.insert(active,at:0)
        }
        if visible {
            let days = closed.recent(7)
            var amounts: [WidgetTotal] = []
            for day in days {
                let next = Clock.shift(day,by:1)
                var groups: [String?:WidgetTotal] = [:]
                for row in sessions {
                    guard let end = row.end else { continue }
                    if end <= day { break }
                    guard row.start < next else { continue }
                    let seconds = min(end,next).timeIntervalSince(max(row.start,day))
                    guard seconds > 0 else { continue }
                    groups[row.project?.id,default:WidgetTotal(day:day,project:row.project,seconds:0)].seconds += seconds
                }
                amounts += groups.values
            }
            summary.week = amounts
        }
        summary.previousStreak = history(at:now).streak
        return summary
    }

    func publish() {
        guard !testing else { return }
        do {
            let folder = directory.appendingPathComponent("Widget")
            try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:true)
            let summary = widgetSnapshot(now:Date())
            try JSONEncoder().encode(summary).write(to:folder.appendingPathComponent("display.json"),options:.atomic)
            WidgetCenter.shared.reloadTimelines(ofKind:"CodeTimeWidget")
        } catch { warning = error.localizedDescription }
    }

    func refreshDay(_ now: Date = Date()) {
        let day = Calendar.current.startOfDay(for:now)
        if day != today {
            if selected == nil { month = day }
            today = day
            publish()
            if !sessions.isEmpty { backup() }
        }
        changed?()
    }

    private func commit(_ operation: (Store) throws -> Void, copy: Bool = true) {
        do {
            guard let store else { throw Problem("База недоступна. Открой настройки для восстановления.") }
            try operation(store)
            try reload()
            schedule()
            publish()
            changed?()
            if copy { backup() }
        } catch { warning = error.localizedDescription }
    }

    var lastProject: SessionTag? { sessions.lazy.compactMap(\.project).first }
    func start(_ now: Date = Date()) {
        guard live == nil else { return }
        // The interrupted session needs an answer first. Never ignore the button silently.
        guard recovery == nil else { reveal?(); return }
        let mode = preferences.options.mode
        if mode == .ask { choosing = true; reveal?(); return }
        begin(now,project:mode == .last ? lastProject : nil)
    }

    enum Trigger { case login, wake, unlock }
    func automatic(_ trigger: Trigger, now: Date = Date()) {
        let o = preferences.options
        let enabled = switch trigger {
        case .login: o.onLogin
        case .wake: o.onWake
        case .unlock: o.onUnlock
        }
        guard enabled, !choosing, recovery == nil, live == nil else { return }
        let project = o.automaticProject == "last" ? lastProject : tags.first { $0.id == o.automaticProject }
        begin(now,project:project)
    }

    func pick(_ project: SessionTag?, creating: Bool) {
        guard var current = live else { begin(project:project,creating:creating); return }
        current.tags = project.map { [$0] }
        commit({ try $0.save(current,catalog:creating ? tags + (current.tags ?? []) : nil) },copy:false)
        choosing = false
    }

    func begin(_ now: Date = Date(), project: SessionTag?, creating: Bool = false) {
        begin(now,tags:project.map { [$0] },creating:creating)
    }

    var canContinue: Bool { live == nil && recovery == nil }
    // A new session with the same project and tags. Title and notes stay with the original.
    func resume(_ session: Session? = nil, now: Date = Date()) {
        guard live == nil else { return }
        guard recovery == nil else { reveal?(); return }
        begin(now,tags:(session ?? sessions.first)?.tags)
    }

    private func begin(_ now: Date, tags assigned: [SessionTag]?, creating: Bool = false) {
        guard live == nil, recovery == nil else { return }
        var session = Session(now)
        session.tags = assigned
        lastSave = now
        commit({ try $0.save(session,catalog:creating ? tags + (session.tags ?? []) : nil) },copy:false)
        if live != nil { choosing = false }
    }

    func stop(_ now: Date = Date(), reason: String = "manual") {
        guard var s = live else { return }
        s.finish(at:now,reason:reason)
        // Under a second is a stray click or an automatic start nobody worked in.
        if s.end!.timeIntervalSince(s.start) < 1 { commit({ try $0.discardRunning(s.id) },copy:false) }
        else { commit { try $0.save(s) } }
    }

    // The most recent automatic pause, while its idle time can still be counted.
    func pausedSession(now: Date = Date()) -> Session? {
        guard paused, recovery == nil, let s = sessions.first, let end = s.end,
              now >= end, now.timeIntervalSince(end) < 12*3600 else { return nil }
        return s
    }

    // Reopen the paused session, so the time away belongs to it and the timer goes on.
    func countPause(now: Date = Date()) {
        guard var s = pausedSession(now:now) else { return }
        s.end = nil
        s.checkpoint = now
        s.reason = "manual"
        lastSave = now
        commit({ try $0.save(s) },copy:false)
    }

    private static func idleSeconds() -> Double {
        CGEventSource.secondsSinceLastEventType(.combinedSessionState,eventType:CGEventType(rawValue:UInt32.max)!)
    }

    // Runs only between an automatic pause and the first activity after it.
    private func watchForReturn() {
        returnTimer?.invalidate()
        guard !testing, preferences.notify else { return }
        returnTimer = Timer.scheduledTimer(withTimeInterval:5,repeats:true) { [weak self] _ in
            MainActor.assumeIsolated { self?.checkReturn(idle:Self.idleSeconds()) }
        }
        returnTimer?.tolerance = 2
    }

    func checkReturn(idle: Double, now: Date = Date()) {
        guard let s = pausedSession(now:now) else { returnTimer?.invalidate(); returnTimer = nil; return }
        guard !locked, idle < 6 else { return }
        returnTimer?.invalidate()
        returnTimer = nil
        returned?(s)
    }

    func check(now: Date = Date(), sleeping: Bool = false, locking: Bool = false, idleOverride: Double? = nil) {
        guard let s = live else { return }
        let idle = idleOverride ?? Self.idleSeconds()
        let limit: Double? = preferences.idle ? Double(preferences.minutes*60) : nil
        if let pause = s.pauseDate(now:now,idle:idle,limit:limit,sleeping:sleeping && preferences.sleep || locking && preferences.lock) {
            // Stored as "sleep" so that older versions can still open the history.
            stop(pause,reason:sleeping || locking ? "sleep" : "idle")
            watchForReturn()
            return
        }
        if sleeping || locking || now.timeIntervalSince(lastSave) >= 29 {
            do {
                try store?.checkpoint(now)
                lastSave = now
            } catch { warning = error.localizedDescription }
        }
        if !Calendar.current.isDate(now,inSameDayAs:today) { refreshDay(now) }
        else { refreshStatus?() }
    }

    func saveEdit(_ row: Session, catalog: [SessionTag]? = nil) throws {
        guard let end = row.end, row.start < end, end <= Date(), row.start.timeIntervalSince1970 >= 0 else {
            throw Problem("Конец должен быть позже начала и не в будущем.")
        }
        guard let store else { throw Problem("База недоступна") }
        var s = row
        s.title = s.title?.trimmingCharacters(in:.whitespacesAndNewlines)
        if s.title?.isEmpty == true { s.title = nil }
        if s.notes?.isEmpty == true { s.notes = nil }
        let unchangedTime = sessions.contains { $0.id == row.id && $0.start == row.start && $0.end == end }
        if !unchangedTime || s.reason == "recovered" { s.finish(at:end,reason:"manual") }
        let prior = sessions.first { $0.id == s.id }
        try store.save(s,catalog:catalog)
        try reload()
        if let prior, prior.reason != "recovered", prior.start != s.start || prior.end != s.end || prior.title != s.title
            || prior.notes != s.notes || prior.tags?.map(\.id) != s.tags?.map(\.id) { remember(.edited([prior])) }
        if recovery?.id == s.id { recovery = nil }
        publish()
        changed?()
        backup()
    }
    func remove(_ id: String) { delete([id]) }

    func delete(_ ids:Set<String>) {
        let rows = sessions.filter { ids.contains($0.id) && $0.end != nil }
        guard !rows.isEmpty, rows.count == ids.count else { return }
        commit { store in
            try store.batch(rows,deleting:true)
            remember(.deleted(rows))
            if let recovery, ids.contains(recovery.id) { self.recovery = nil }
        }
    }

    func undo() {
        guard canUndo, let change = changes.last else { return }
        commit { store in
            switch change {
            case .deleted(let rows):
                try store.batch(rows,inserting:true)
                if let pending = rows.first(where:{ $0.reason == "recovered" }) { recovery = pending }
            case .edited(let rows): try store.batch(rows)
            case .tagEdited(let tag): try store.saveTags(tags.map { $0.id == tag.id ? tag : $0 })
            case .tagDeleted(let tag,let rows,let automatic):
                // Skip sessions that were given other tags in the meantime.
                let current = Dictionary(uniqueKeysWithValues:sessions.map { ($0.id,$0.tags?.map(\.id) ?? []) })
                try store.restoreTag(tag,in:rows.filter { row in
                    current[row.id] == (row.tags ?? []).map(\.id).filter { $0 != tag.id }
                })
                if automatic { preferences.options.automaticProject = tag.id }
            }
            changes.removeLast()
        }
    }

    // Creates the tag or changes it in every session.
    func saveTag(_ tag: SessionTag) throws {
        guard let store else { throw Problem("База недоступна") }
        var tag = tag
        tag.name = tag.name.trimmingCharacters(in:.whitespacesAndNewlines)
        let prior = tags.first { $0.id == tag.id }
        guard prior != tag else { return }
        try store.saveTags(tags.filter { $0.id != tag.id }+[tag])
        try reload()
        if let prior { remember(.tagEdited(prior)) }
        publish()
        changed?()
        backup()
    }

    func deleteTag(_ tag: SessionTag) {
        guard let tag = tags.first(where:{ $0.id == tag.id }) else { return }
        let rows = sessions.filter { $0.tags?.contains { $0.id == tag.id } == true }
        let automatic = preferences.options.automaticProject == tag.id
        commit { store in
            try store.deleteTag(tag.id)
            remember(.tagDeleted(tag,rows,automatic:automatic))
            if automatic { preferences.options.automaticProject = "none" }
        }
    }

    // One click in the session menu. Other tags stay. nil removes the current project.
    func assign(_ project: SessionTag?, ids: Set<String>) {
        var patch = SessionPatch()
        patch.project = project
        patch.clearProject = project == nil
        if let live, ids == [live.id] {
            commit({ try $0.save(patch.apply(live)) },copy:false)
            return
        }
        do { try apply(patch,ids:ids,catalog:tags) } catch { warning = error.localizedDescription }
    }

    // Deletes the whole history. A running session ends first, so the copy contains it.
    func resetSessions(tags removingTags: Bool) {
        do {
            guard let store else { throw Problem("База недоступна. Восстанови её из копии в настройках.") }
            stop()
            flush()
            if !sessions.isEmpty || !tags.isEmpty { try saveBeforeReset(store) }
            try store.clear(tags:removingTags)
            changes.removeAll()
            recovery = nil
            selected = nil
            if removingTags, !["last","none"].contains(preferences.options.automaticProject) {
                preferences.options.automaticProject = "none"
            }
            try reload()
            schedule()
            publish()
            changed?()
            backup()
        } catch { warning = error.localizedDescription }
    }

    // Next to the other copies, where "Restore" opens. An unplugged drive must not block the reset.
    private func saveBeforeReset(_ store: Store) throws {
        let name = "BeforeReset-\(Clock.date(Date(),"yyyyMMdd-HHmmss")).sqlite"
        do {
            try FileManager.default.createDirectory(at:backupFolder,withIntermediateDirectories:true)
            try store.copy(to:backupFolder.appendingPathComponent(name))
        } catch { try store.copy(to:directory.appendingPathComponent(name)) }
    }

    // Back to the first launch. History, tags and existing copies stay.
    func resetSettings() {
        for key in ["sidebarWidth","chartHeight","summaryPeriod","reportPeriod"] { defaults.removeObject(forKey:key) }
        preferences = factory
        language = testing ? .ru : .preferred(Locale.preferredLanguages)
        if !testing, !login { loginChange(true) }
    }

    func apply(_ patch: SessionPatch, ids:Set<String>, catalog:[SessionTag]) throws {
        let rows = sessions.filter { ids.contains($0.id) && $0.end != nil }
        guard !rows.isEmpty, rows.count == ids.count, let store else { throw Problem("Проверь время сессии") }
        try store.batch(rows.map { patch.apply($0) },catalog:catalog)
        try reload()
        remember(.edited(rows))
        publish()
        changed?()
        backup()
    }

    func backup(manual: Bool = false) {
        guard (preferences.backup || manual), store != nil, recovery == nil else { return }
        backups.saving = true
        queue.save(database,root:URL(fileURLWithPath:preferences.folder,isDirectory:true),machine:.current,manual:manual) { [weak self] failure in
            let completed = Date()
            Task { @MainActor in
                guard let self else { return }
                self.backups.finish(failure,at:completed,defaults:self.defaults)
            }
        }
    }
    var backupFolder: URL {
        Archive.folder(in:URL(fileURLWithPath:preferences.folder,isDirectory:true),name:Machine.current.name,id:Machine.current.id)
    }
    func flush() { queue.flush() }

    func restore(_ source: URL) throws {
        guard live == nil else { throw Problem("Сначала останови таймер.") }
        guard source.standardizedFileURL != database.standardizedFileURL else { throw Problem("Выбери резервную копию.") }
        flush()
        try Store(source,readOnly:true).check()
        let safety = directory.appendingPathComponent("BeforeRestore-\(UUID().uuidString).sqlite")
        if let store {
            try store.copy(to:safety)
            try store.restore(from:source)
        } else {
            let fm = FileManager.default
            let candidate = directory.appendingPathComponent("Validated-\(UUID().uuidString).sqlite")
            try fm.createDirectory(at:directory,withIntermediateDirectories:true)
            try Store(candidate).restore(from:source)
            for suffix in ["","-journal","-wal","-shm"] {
                let file = URL(fileURLWithPath:database.path+suffix)
                if fm.fileExists(atPath:file.path) { try fm.moveItem(at:file,to:URL(fileURLWithPath:safety.path+suffix)) }
            }
            try fm.moveItem(at:candidate,to:database)
            store = try Store(database)
        }
        changes.removeAll()
        recovery = nil
        try reload()
        if !["last","none"].contains(preferences.options.automaticProject),
           !tags.contains(where:{ $0.id == preferences.options.automaticProject }) {
            preferences.options.automaticProject = "none"
        }
        try recover()
        publish()
        changed?()
    }

    func transfer(to url: URL) throws {
        guard live == nil, recovery == nil else { throw Problem("Сначала останови таймер.") }
        guard let store else { throw Problem("База недоступна") }
        flush()
        try store.copy(to:url)
    }
}
