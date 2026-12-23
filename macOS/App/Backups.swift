import Foundation
import IOKit
import SystemConfiguration

struct BackupState {
    var saving = false
    private(set) var last: Date?
    private(set) var problem: String?

    init(_ defaults: UserDefaults) {
        last = defaults.object(forKey:"lastBackup") as? Date
        problem = defaults.string(forKey:"backupError")
        // Versions before 1.2 stored one formatted sentence.
        guard last == nil, problem == nil, let legacy = defaults.string(forKey:"backupStatus") else { return }
        let formatter = DateFormatter()
        formatter.locale = AppLanguage.ru.locale
        formatter.dateFormat = "'Сохранено' dd.MM.yyyy 'в' HH:mm:ss"
        last = formatter.date(from:legacy)
        if legacy.hasPrefix("Ошибка копирования — ") {
            problem = String(legacy.dropFirst("Ошибка копирования — ".count))
        }
    }

    mutating func finish(_ failure: String?, at date: Date, defaults: UserDefaults) {
        saving = false
        problem = failure
        defaults.set(failure,forKey:"backupError")
        if failure == nil {
            last = date
            defaults.set(date,forKey:"lastBackup")
        }
    }

    func text(_ language: AppLanguage) -> String {
        if saving { return language("Сохраняю…") }
        if let problem { return language("Ошибка копирования") + " — " + language(problem) }
        guard let last else { return language("Копий пока нет") }
        let format = language == .ru ? "dd.MM.yyyy 'в' HH:mm:ss" : language == .es ? "d MMM yyyy HH:mm:ss" : "d MMM yyyy 'at' HH:mm:ss"
        return language("Сохранено") + " " + language.date(last,format)
    }
}

// Copies run one at a time away from the main thread.
final class BackupQueue: Sendable {
    private let queue = DispatchQueue(label:"local.secunda.backups",qos:.utility)

    func save(_ source: URL, root: URL, machine: Machine, manual: Bool, done: @escaping @Sendable (String?) -> Void) {
        queue.async {
            do {
                let folder = Archive.folder(in:root,name:machine.name,id:machine.id)
                try Archive.update(source:source,folder:folder)
                if manual {
                    let name = "Manual-\(Clock.date(Date(),"yyyyMMdd-HHmmss")).sqlite"
                    try Store(source,readOnly:true,live:true).copy(to:folder.appendingPathComponent(name))
                }
                done(nil)
            } catch { done(error.localizedDescription) }
        }
    }

    func find(in root: URL, machine: Machine, done: @escaping @Sendable (Archive.Copy?) -> Void) {
        queue.async { done(Archive.newest(in:root,own:Archive.folder(in:root,name:machine.name,id:machine.id))) }
    }

    func flush() { queue.sync {} }
}

struct Machine: Sendable {
    let name: String
    let id: String

    // The hardware identifier survives a reinstall. Only a short hash reaches the folder name.
    static let current: Machine = {
        let entry = IOServiceGetMatchingService(kIOMainPortDefault,IOServiceMatching("IOPlatformExpertDevice"))
        defer { IOObjectRelease(entry) }
        let uuid = IORegistryEntryCreateCFProperty(entry,kIOPlatformUUIDKey as CFString,kCFAllocatorDefault,0)?
            .takeRetainedValue() as? String ?? "unknown"
        var hash: UInt32 = 2166136261
        for byte in uuid.utf8 { hash = (hash ^ UInt32(byte)) &* 16777619 }
        let name = SCDynamicStoreCopyComputerName(nil,nil) as String? ?? "Mac"
        return Machine(name:name,id:String(format:"%08x",hash))
    }()
}
