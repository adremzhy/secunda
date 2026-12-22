import AppKit
import SwiftUI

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

struct HotKey: Codable, Equatable {
    var code: UInt32 = 17
    var modifiers: UInt = NSEvent.ModifierFlags([.control,.option,.command]).rawValue
    var key = "T"

    var flags: NSEvent.ModifierFlags { NSEvent.ModifierFlags(rawValue:modifiers) }
    var label: String {
        let symbols: [(NSEvent.ModifierFlags,String)] = [(.control,"⌃"),(.option,"⌥"),(.shift,"⇧"),(.command,"⌘")]
        return symbols.filter { flags.contains($0.0) }.map(\.1).joined() + key
    }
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
    var lock = false
    var notify = true
    var minutes = 15
    var menu = true
    var streak = true
    var desktop = false
    var backup = true
    var folder = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("CodeTime Backups").path
    var theme: AppTheme = .system
    var hotKeyEnabled = true
    var hotKey = HotKey()
}

// Read every setting on its own. A field added by another version, or one with
// an unknown value, falls back to its default without resetting the rest.
private extension KeyedDecodingContainer {
    func read<T:Decodable>(_ value: inout T, _ key: Key) {
        if let stored = try? decodeIfPresent(T.self,forKey:key) { value = stored }
    }
}

extension TimerOptions {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy:CodingKeys.self)
        c.read(&mode,.mode)
        c.read(&onLogin,.onLogin)
        c.read(&onWake,.onWake)
        c.read(&onUnlock,.onUnlock)
        c.read(&automaticProject,.automaticProject)
        c.read(&goal,.goal)
        c.read(&minutes,.minutes)
        c.read(&showProjects,.showProjects)
    }
}

extension Preferences {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy:CodingKeys.self)
        extra = try? c.decodeIfPresent(TimerOptions.self,forKey:.extra)
        c.read(&idle,.idle)
        c.read(&sleep,.sleep)
        c.read(&lock,.lock)
        c.read(&notify,.notify)
        c.read(&minutes,.minutes)
        c.read(&menu,.menu)
        c.read(&streak,.streak)
        c.read(&desktop,.desktop)
        c.read(&backup,.backup)
        c.read(&folder,.folder)
        c.read(&theme,.theme)
        c.read(&hotKeyEnabled,.hotKeyEnabled)
        c.read(&hotKey,.hotKey)
    }
}

enum LegacySettings {
    static let domain = "local.aider.CodeTime"

    // Version 1.6 changed the bundle identifier, and macOS files settings under it.
    // Returns true when the previous settings were copied.
    static func adopt(_ old: [String:Any], into defaults: UserDefaults) -> Bool {
        guard defaults.object(forKey:"settings") == nil, old["settings"] != nil else { return false }
        for (key,value) in old where !key.hasPrefix("NS") || key.hasPrefix("NSWindow Frame CodeTime") {
            defaults.set(value,forKey:key)
        }
        return true
    }
}
