import Foundation

enum ReportPeriod: String, CaseIterable {
    case all = "За всё время"
    case week = "Последние 7 дней"
    case month = "Последние 30 дней"
    case halfYear = "Последние 6 месяцев"
    case year = "Последние 12 месяцев"
    case custom = "Выбрать даты…"

    func bounds(now: Date, from: Date, to: Date, calendar: Calendar) -> Range<Date> {
        let today = calendar.startOfDay(for:now)
        let start: Date
        switch self {
        case .all: start = .distantPast
        case .week, .month: start = Clock.shift(today,by:self == .week ? -6 : -29,calendar:calendar)
        case .halfYear, .year:
            let month = calendar.dateInterval(of:.month,for:now)?.start ?? today
            start = calendar.date(byAdding:.month,value:self == .halfYear ? -5 : -11,to:month) ?? month
        case .custom: start = calendar.startOfDay(for:min(from,to))
        }
        let end = self == .custom ? min(now,Clock.shift(calendar.startOfDay(for:max(from,to)),by:1,calendar:calendar)) : now
        return min(start,end)..<end
    }
}

enum TagFilter: Hashable {
    case all
    case tag(String)
    case project(String?)

    func includes(_ session: Session) -> Bool {
        switch self {
        case .all: true
        case .tag(let id): session.tags?.contains { $0.id == id } == true
        case .project(let id): session.project?.id == id
        }
    }

    var tagID: String? {
        switch self {
        case .all: nil
        case .tag(let id): id
        case .project(let id): id
        }
    }
}

struct ProjectTotal: Identifiable {
    let tag: SessionTag?
    var id: String? { tag?.id }
    var seconds: TimeInterval
}

struct ReportRow: Identifiable {
    let session: Session
    let start: Date
    let seconds: TimeInterval
    var id: String { session.id }
}

struct Report {
    let rows: [ReportRow]
    let projects: [ProjectTotal]
    let days: [ActivityBar]
    let total: TimeInterval
    let activeDays: Int
    var average: TimeInterval { activeDays > 0 ? total / Double(activeDays) : 0 }

    init(_ sessions: [Session], filter: TagFilter, period: ReportPeriod, now: Date,
         from: Date, to: Date, calendar: Calendar = .current) {
        let bounds = period.bounds(now:now,from:from,to:to,calendar:calendar)
        var groups: [String?:ProjectTotal] = [:]
        var matches: [ReportRow] = []
        var history = History([],now:now,calendar:calendar)
        for session in sessions {
            let start = max(bounds.lowerBound,session.start)
            let end = min(bounds.upperBound,session.end ?? now)
            guard end > start else { continue }
            let duration = end.timeIntervalSince(start)
            // The project chart always partitions the entire selected period.
            let tag = session.project
            groups[tag?.id,default:ProjectTotal(tag:tag,seconds:0)].seconds += duration
            if filter.includes(session) {
                matches.append(ReportRow(session:session,start:start,seconds:duration))
                history.add(start:start,end:end)
            }
        }
        projects = groups.values.sorted {
            if $0.seconds != $1.seconds { return $0.seconds > $1.seconds }
            return ($0.tag?.name ?? "") < ($1.tag?.name ?? "")
        }
        rows = matches
        total = matches.reduce(0) { $0+$1.seconds }
        activeDays = history.totals.count
        guard let earliest = history.totals.keys.min(), let latest = history.totals.keys.max() else {
            days = []
            return
        }
        let start = period == .all ? earliest : bounds.lowerBound
        let last: Date
        switch period {
        case .all: last = latest
        case .custom: last = calendar.startOfDay(for:min(now,max(from,to)))
        default: last = history.today
        }
        let count = max(0,calendar.dateComponents([.day],from:start,to:last).day ?? 0)
        days = (0...count).map { offset in
            let date = Clock.shift(start,by:offset,calendar:calendar)
            return ActivityBar(id:date,seconds:history[date])
        }
    }
}
