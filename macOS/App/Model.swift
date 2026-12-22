import AppKit
import SwiftUI
import WidgetKit
import ServiceManagement
import UniformTypeIdentifiers

extension AppTheme {
    var colorScheme: ColorScheme? {
        switch self {
        case .system: nil
        case .light, .olive: .light
        case .dark: .dark
        }
    }
}

enum StartMode: String, Codable { case none, last, ask }
struct TimerOptions: Codable, Equatable {
    var mode: StartMode = .none
    var onLogin = false
    var onWake = false
    var onUnlock = false
    var automaticProject = "last"
    var goal = false
    var minutes = 180
    var showProjects = false
}

struct Preferences: Codable {
    private var extra: TimerOptions?
    var options: TimerOptions {
        get { extra ?? TimerOptions() }
        set { extra = newValue }
    }
    init() {}
    var idle = true
    var sleep = true
    var minutes = 15
    var menu = true
    var streak = true
    var desktop = false
    var backup = true
    var folder = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("CodeTime Backups").path
    var theme: AppTheme = .system
}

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
    private var deletions: [[Session]] = []
    var canUndoDeletion: Bool { !deletions.isEmpty && recovery == nil }
    var reveal: (() -> Void)?
    @Published var warning: String?
    @Published private var lastBackup: Date?
    @Published private var backupError: String?
    @Published private var saving = false
    var backupStatus: String {
        if saving { return language("Сохраняю…") }
        if let backupError { return language("Ошибка копирования") + " — " + language(backupError) }
        guard let lastBackup else { return language("Копий пока нет") }
        let format = language == .ru ? "dd.MM.yyyy 'в' HH:mm:ss" : language == .es ? "d MMM yyyy HH:mm:ss" : "d MMM yyyy 'at' HH:mm:ss"
        return language("Сохранено") + " " + language.date(lastBackup,format)
    }
    @Published var login = SMAppService.mainApp.status == .enabled
    @Published var today = Calendar.current.startOfDay(for:Date())
    @Published var recovery: Session?
    @Published var edit: Session?
    @Published var selected: Date?
    @Published var month = Date()
    private let defaults: UserDefaults
    private let queue = DispatchQueue(label:"local.codetime.backups",qos:.utility)
    private let directory: URL
    private var store: Store?
    private var timer: Timer?
    private var lastSave = Date.distantPast
    private let testing: Bool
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
        directory = testDirectory ?? URL.applicationSupportDirectory.appendingPathComponent("CodeTime")
        defaults = testDirectory.flatMap { UserDefaults(suiteName:$0.lastPathComponent) } ?? .standard
        language = AppLanguage(rawValue:defaults.string(forKey:"language") ?? "") ?? (testing || defaults.data(forKey:"settings") != nil ? .ru : .preferred(Locale.preferredLanguages))
        if let data = defaults.data(forKey:"settings"), let p = try? JSONDecoder().decode(Preferences.self,from:data) { preferences = p }
        if let testDirectory { preferences.folder = testDirectory.appendingPathComponent("Backups").path }
        lastBackup = defaults.object(forKey:"lastBackup") as? Date
        backupError = defaults.string(forKey:"backupError")
        if lastBackup == nil, backupError == nil, let legacy = defaults.string(forKey:"backupStatus") {
            let formatter = DateFormatter()
            formatter.locale = AppLanguage.ru.locale
            formatter.dateFormat = "'Сохранено' dd.MM.yyyy 'в' HH:mm:ss"
            lastBackup = formatter.date(from:legacy)
            if legacy.hasPrefix("Ошибка копирования — ") {
                backupError = String(legacy.dropFirst("Ошибка копирования — ".count))
            }
        }
        do {
            let opened = try Store(database)
            try opened.check()
            store = opened
            try reload()
            try recover()
        } catch { warning = error.localizedDescription }
    }

    private func recover() throws {
        if var s = live {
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
        guard live == nil, recovery == nil else { return }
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
        guard live == nil, recovery == nil else { return }
        var session = Session(now)
        if let project { session.tags = [project] }
        lastSave = now
        commit({ try $0.save(session,catalog:creating ? tags + (session.tags ?? []) : nil) },copy:false)
        if live != nil { choosing = false }
    }

    func stop(_ now: Date = Date(), reason: String = "manual") {
        guard var s = live else { return }
        s.finish(at:now,reason:reason)
        commit { try $0.save(s) }
    }

    func check(now: Date = Date(), sleeping: Bool = false, idleOverride: Double? = nil) {
        guard let s = live else { return }
        let idle = idleOverride ?? CGEventSource.secondsSinceLastEventType(.combinedSessionState,eventType:CGEventType(rawValue:UInt32.max)!)
        let limit: Double? = preferences.idle ? Double(preferences.minutes*60) : nil
        if let pause = s.pauseDate(now:now,idle:idle,limit:limit,sleeping:sleeping && preferences.sleep) {
            stop(pause,reason:sleeping ? "sleep" : "idle")
            return
        }
        if sleeping || now.timeIntervalSince(lastSave) >= 29 {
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
        try store.save(s,catalog:catalog)
        try reload()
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
            deletions.append(rows)
            if deletions.count > 30 { deletions.removeFirst() }
            if let recovery, ids.contains(recovery.id) { self.recovery = nil }
        }
    }

    func undoDeletion() {
        guard canUndoDeletion, let rows = deletions.last else { return }
        commit { store in
            try store.batch(rows,inserting:true)
            deletions.removeLast()
            if let pending = rows.first(where:{ $0.reason == "recovered" }) { recovery = pending }
        }
    }

    func apply(_ patch: SessionPatch, ids:Set<String>, catalog:[SessionTag]) throws {
        let rows = sessions.filter { ids.contains($0.id) && $0.end != nil }
        guard !rows.isEmpty, rows.count == ids.count, let store else { throw Problem("Проверь время сессии") }
        try store.batch(rows.map { patch.apply($0) },catalog:catalog)
        try reload()
        publish()
        changed?()
        backup()
    }

    func backup(manual: Bool = false) {
        guard (preferences.backup || manual), store != nil, recovery == nil else { return }
        let source = database
        let folder = URL(fileURLWithPath:preferences.folder,isDirectory:true)
        saving = true
        queue.async { [weak self] in
            let failure: String?
            do {
                try Archive.update(source:source,folder:folder)
                if manual {
                    try Store(source,readOnly:true).copy(to:folder.appendingPathComponent("Manual-\(Clock.date(Date(),"yyyyMMdd-HHmmss")).sqlite"))
                }
                failure = nil
            } catch { failure = error.localizedDescription }
            let completed = Date()
            Task { @MainActor in
                guard let self else { return }
                self.saving = false
                self.backupError = failure
                self.defaults.set(failure,forKey:"backupError")
                if failure == nil {
                    self.lastBackup = completed
                    self.defaults.set(completed,forKey:"lastBackup")
                }
            }
        }
    }
    func flush() { queue.sync {} }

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
        deletions.removeAll()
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

    func chooseTransfer() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "CodeTime-"+Clock.date(Date(),"yyyyMMdd-HHmmss")+".sqlite"
        if panel.runModal() == .OK, let url = panel.url {
            do { try transfer(to:url) } catch { warning = error.localizedDescription }
        }
    }

    func chooseFolder() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.prompt = language("Выбрать")
        if panel.runModal() == .OK, let url = panel.url {
            preferences.folder = url.appendingPathComponent("CodeTime Backups").path
        }
    }

    func chooseRestore() {
        let panel = NSOpenPanel()
        panel.prompt = language("Восстановить")
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let count = try Store(url,readOnly:true).read().count
            let alert = NSAlert()
            alert.messageText = language("Заменить текущую историю?")
            alert.informativeText = language == .ru
                ? "Сессий в копии — \(count). Старая база сохранится в папке приложения."
                : language == .es ? "Sesiones en la copia: \(count). Se guardará la base actual en la carpeta de la aplicación."
                : "This backup contains \(count) \(count == 1 ? "session" : "sessions"). The current database will be saved in the app’s data folder."
            alert.addButton(withTitle:language("Отмена"))
            alert.addButton(withTitle:language("Восстановить"))
            if alert.runModal() == .alertSecondButtonReturn { try restore(url) }
        } catch { warning = error.localizedDescription }
    }

    func export(json: Bool) {
        let panel = NSSavePanel()
        panel.prompt = language("Сохранить")
        panel.nameFieldStringValue = json ? "CodeTime.json" : "CodeTime.csv"
        panel.allowedContentTypes = [json ? .json : .commaSeparatedText]
        if panel.runModal() == .OK, let url = panel.url {
            do { try Archive.export(sessions,json:json).write(to:url,options:.atomic) }
            catch { warning = error.localizedDescription }
        }
    }
}
