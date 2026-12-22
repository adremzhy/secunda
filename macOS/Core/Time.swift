import Foundation

enum AppTheme: Int, Codable, CaseIterable {
    // Keep the original raw values so existing installations retain their colors.
    case system = 0, light = 3, olive = 1, dark = 2
}

enum AppLanguage: String, Codable, Sendable, CaseIterable {
    case ru, en, es
    static func preferred(_ languages:[String]) -> Self {
        languages.compactMap { AppLanguage(rawValue:String($0.prefix(2)).lowercased()) }.first ?? .en
    }
    var locale: Locale { Locale(identifier:self == .ru ? "ru_RU" : self == .es ? "es_ES" : "en_GB") }

    private static let bundles: [AppLanguage:Bundle] = {
        var result: [AppLanguage:Bundle] = [:]
        for language in allCases {
            if let url = Bundle.main.url(forResource:language.rawValue,withExtension:"lproj") {
                result[language] = Bundle(url:url)
            }
        }
        return result
    }()

    func callAsFunction(_ key: String) -> String {
        Self.bundles[self]?.localizedString(forKey:key,value:key,table:nil) ?? key
    }

    func date(_ date: Date, _ format: String) -> String {
        Clock.date(date,format,language:self)
    }

    func units(_ seconds: Double) -> String {
        Clock.units(seconds,language:self)
    }

    func streak(_ n: Int) -> String {
        self == .es ? (n == 1 ? "1 día seguido" : "\(n) días seguidos") : self == .ru ? Clock.days(n) + " подряд" : "\(n)-day streak"
    }

    func summary(_ active: Int, of count: Int, total: Double) -> String {
        let separator = self == .ru ? "из" : self == .es ? "de" : "of"
        return "\(active) \(separator) \(count) · \(units(total))"
    }

    var weekdays: [String] {
        self == .ru ? ["Пн","Вт","Ср","Чт","Пт","Сб","Вс"] : self == .es ? ["Lu","Ma","Mi","Ju","Vi","Sá","Do"] : ["Mon","Tue","Wed","Thu","Fri","Sat","Sun"]
    }
}

struct SessionTag: Codable, Equatable, Identifiable, Sendable {
    var id = UUID().uuidString
    var name: String
    var rgb: Int

    var key: String { name.trimmingCharacters(in:.whitespacesAndNewlines).lowercased() }
}

struct Session: Codable, Equatable, Identifiable, Sendable {
    var id = UUID().uuidString
    var start: Date
    var end: Date?
    var checkpoint: Date
    var title: String?
    var notes: String?
    // Order is significant. The first tag owns the time in the project breakdown.
    var tags: [SessionTag]?
    var project: SessionTag? { tags?.first }
    var reason: String = "manual"

    init(_ start: Date, _ end: Date? = nil) {
        self.start = start
        self.end = end
        checkpoint = end ?? start
    }

    mutating func finish(at date: Date, reason: String) {
        end = max(start, date)
        checkpoint = end ?? start
        self.reason = reason
    }

    func pauseDate(now: Date, idle: TimeInterval, limit: TimeInterval?, sleeping: Bool) -> Date? {
        let inactive = min(max(0, idle), max(0, now.timeIntervalSince(start)))
        if let limit, inactive >= limit { return now.addingTimeInterval(-inactive) }
        return sleeping ? now : nil
    }
}

enum Clock {
    static func newer(_ tag: String, than local: String) -> Bool {
        let value = tag.hasPrefix("v") ? String(tag.dropFirst()) : tag
        func parts(_ v:String) -> [Int] {
            v.split(separator:".",omittingEmptySubsequences:false).map { Int($0) ?? -1 }
        }
        let a = parts(value), b = parts(local)
        guard !a.contains(-1), !b.contains(-1) else { return false }
        for i in 0..<max(a.count,b.count) {
            let left = i < a.count ? a[i] : 0, right = i < b.count ? b[i] : 0
            if left != right { return left > right }
        }
        return false
    }
    static func duration(_ time: Double, seconds: Bool = false) -> String {
        let t = Int(max(0,time))
        return seconds ? String(format:"%02d:%02d:%02d", t/3600,t/60%60,t%60)
                       : String(format:"%d:%02d", t/3600,t/60%60)
    }

    static func units(_ time: Double, language: AppLanguage = .ru) -> String {
        let t = Int(max(0,time))
        let h = t/3600, m = t/60%60
        let hour = language == .ru ? "ч" : "h"
        let minute = language == .ru ? "мин" : "min"
        if t < 60 { return time > 0 ? "< 1 \(minute)" : "0 \(hour)" }
        return [h > 0 ? "\(h) \(hour)" : "", m > 0 ? "\(m) \(minute)" : ""].filter { !$0.isEmpty }.joined(separator:" ")
    }

    static func days(_ n: Int) -> String {
        if (11...14).contains(n%100) { return "\(n) дней" }
        switch n%10 {
        case 1: return "\(n) день"
        case 2...4: return "\(n) дня"
        default: return "\(n) дней"
        }
    }

    static func date(_ d: Date, _ format: String, language: AppLanguage = .ru) -> String {
        let key = "CodeTime.format." + language.rawValue + "." + format
        let cache = Thread.current.threadDictionary
        if let f = cache[key] as? DateFormatter { return f.string(from:d) }
        let f = DateFormatter()
        f.locale = language.locale
        f.timeZone = .autoupdatingCurrent
        f.dateFormat = format
        cache[key] = f
        return f.string(from:d)
    }

    // Always the start of a day. Some time zones skip midnight when the clocks change,
    // so step from noon: adding days to 01:00 would never return to 00:00.
    static func shift(_ day: Date, by n: Int, calendar: Calendar = .current) -> Date {
        let noon = calendar.startOfDay(for:day).addingTimeInterval(43200)
        return calendar.date(byAdding:.day,value:n,to:noon).map { calendar.startOfDay(for:$0) } ?? day
    }

    static func daysBetween(_ first: Date, _ last: Date, calendar: Calendar) -> Int {
        let a = calendar.startOfDay(for:first).addingTimeInterval(43200)
        let b = calendar.startOfDay(for:last).addingTimeInterval(50400)
        return calendar.dateComponents([.day],from:a,to:b).day ?? 0
    }
}

struct History: Equatable {
    var totals: [Date:TimeInterval] = [:]
    private(set) var sessionCounts: [Date:Int] = [:]
    let today: Date
    let calendar: Calendar

    init(_ sessions: [Session], now: Date, calendar: Calendar = .current) {
        self.calendar = calendar
        today = calendar.startOfDay(for:now)
        for s in sessions { add(start:s.start,end:min(s.end ?? now,now)) }
    }

    mutating func add(start:Date, end:Date) {
        var cursor = start
        while cursor < end {
            let day = calendar.startOfDay(for:cursor)
            let stop = min(Clock.shift(day,by:1,calendar:calendar),end)
            guard stop > cursor else { break }
            sessionCounts[day,default:0] += 1
            totals[day,default:0] += stop.timeIntervalSince(cursor)
            cursor = stop
        }
    }

    func recent(_ count: Int) -> [Date] {
        (1-count...0).map { Clock.shift(today,by:$0,calendar:calendar) }
    }
    subscript(_ day: Date) -> Double { totals[day] ?? 0 }
    var streak: Int {
        var n = 0
        var day = self[today] > 0 ? today : Clock.shift(today,by:-1,calendar:calendar)
        while self[day] > 0 {
            n += 1
            day = Clock.shift(day,by:-1,calendar:calendar)
        }
        return n
    }
}

struct WidgetTotal: Codable {
    let day: Date
    let project: SessionTag?
    var seconds: Double
}

struct Snapshot: Codable {
    var sessions: [Session]
    var showStreak: Bool
    var paused: Bool
    var previousStreak: Int? = nil
    var language: AppLanguage? = nil
    var theme: AppTheme? = nil
    var goalMinutes: Int?
    var week: [WidgetTotal]?
    var asksForProject: Bool?
    // XL only. No session identifiers, tags, titles or notes.
    var recentIntervals: [WidgetInterval]?
    var running: Bool { sessions.first?.end == nil && !sessions.isEmpty }
    static let empty = Snapshot(sessions:[],showStreak:true,paused:false)
}


enum SummaryPeriod: String, CaseIterable {
    case week, month, halfYear, year

    var monthly: Bool { self == .halfYear || self == .year }

    var name: String {
        switch self {
        case .week: "Последние 7 дней"
        case .month: "Последние 30 дней"
        case .halfYear: "Последние 6 месяцев"
        case .year: "Последние 12 месяцев"
        }
    }

    var label: String {
        switch self {
        case .week: "7Д"
        case .month: "1М"
        case .halfYear: "6М"
        case .year: "1Г"
        }
    }
}

struct ActivityPeriod {
    let first: Date
    let dates: [Date]
    let offset: Int
    let active: Int
    let total: TimeInterval

    func adjacent(_ step: Int, by unit: Calendar.Component, history: History) -> Date? {
        guard let target = history.calendar.date(byAdding:unit,value:step,to:first),
              step < 0 || target <= history.today else { return nil }
        return target
    }

    init(_ component: Calendar.Component, containing date: Date, history: History) {
        let calendar = history.calendar
        let start = calendar.dateInterval(of:component,for:date)?.start ?? date
        first = start
        offset = (calendar.component(.weekday,from:start)+5)%7
        let count = calendar.range(of:.day,in:component,for:start)?.count ?? 0
        dates = (0..<count).map { Clock.shift(start,by:$0,calendar:calendar) }
        active = dates.filter { history[$0] > 0 }.count
        total = dates.reduce(0) { $0 + history[$1] }
    }
}

struct ActivityBar: Identifiable {
    let id: Date
    let seconds: TimeInterval
}

extension History {
    func bars(_ period: SummaryPeriod, calendarMonth: Date? = nil) -> [ActivityBar] {
        if period == .month, let calendarMonth {
            return ActivityPeriod(.month,containing:calendarMonth,history:self).dates.map {
                ActivityBar(id:$0,seconds:self[$0])
            }
        }
        if !period.monthly {
            return recent(period == .week ? 7 : 30).map { ActivityBar(id:$0,seconds:self[$0]) }
        }
        let start = calendar.dateInterval(of:.month,for:today)?.start ?? today
        let count = period == .year ? 12 : 6
        return (1-count...0).compactMap { step in
            guard let month = calendar.date(byAdding:.month,value:step,to:start) else { return nil }
            let interval = ActivityPeriod(.month,containing:month,history:self)
            return ActivityBar(id:month,seconds:interval.total)
        }
    }
}

struct WidgetInterval: Codable, Equatable {
    let start: Date
    let end: Date?
}

struct WidgetOverview {
    let history: History
    let days: [Date]
    let weekly: Double
    let monthly: Double
    let average: Double
    let streak: Int
    let intervals: [WidgetInterval]

    init(_ snapshot: Snapshot, now: Date, calendar: Calendar = .current) {
        let h = History(snapshot.sessions,now:now,calendar:calendar)
        history = h
        let recent = h.recent(30)
        days = recent
        weekly = recent.suffix(7).reduce(0) { $0 + h[$1] }
        monthly = recent.reduce(0) { $0 + h[$1] }
        let count = recent.filter { h[$0] > 0 }.count
        average = count == 0 ? 0 : monthly / Double(count)
        let current = h.streak
        streak = current >= 31 ? max(current,snapshot.previousStreak ?? 0) : current
        intervals = (snapshot.recentIntervals ?? []).compactMap { item in
            guard item.start <= now, item.end.map({ $0 > h.today }) ?? true else { return nil }
            return WidgetInterval(start:max(item.start,h.today),end:item.end)
        }.prefix(3).reversed()
    }
}
