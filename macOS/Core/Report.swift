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

// One bar of the summary chart: a day, a week or a month, cut to the selected period.
struct ReportBar: Identifiable, Equatable {
    let id: Date
    var last: Date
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
    let bars: [ReportBar]
    let unit: Calendar.Component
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
            guard filter.includes(session) else { continue }
            // Every session counts once, so the projects always add up to the total.
            let tag = session.project
            groups[tag?.id,default:ProjectTotal(tag:tag,seconds:0)].seconds += duration
            matches.append(ReportRow(session:session,start:start,seconds:duration))
            history.add(start:start,end:end)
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
            bars = []
            unit = .day
            return
        }
        let start = period == .all ? earliest : bounds.lowerBound
        let last: Date
        switch period {
        case .all: last = latest
        case .custom: last = calendar.startOfDay(for:min(now,max(from,to)))
        default: last = history.today
        }
        let count = max(0,Clock.daysBetween(start,last,calendar:calendar))
        days = (0...count).map { offset in
            let date = Clock.shift(start,by:offset,calendar:calendar)
            return ActivityBar(id:date,seconds:history[date])
        }
        // Keep the whole period in view: up to a month by day, up to half a year by week.
        unit = days.count <= 31 ? .day : days.count <= 186 ? .weekOfYear : .month
        var grouped: [ReportBar] = []
        var next = Date.distantPast
        for day in days {
            if day.id >= next {
                grouped.append(ReportBar(id:day.id,last:day.id,seconds:0))
                next = calendar.dateInterval(of:unit,for:day.id)?.end ?? Clock.shift(day.id,by:1,calendar:calendar)
            }
            grouped[grouped.count-1].last = day.id
            grouped[grouped.count-1].seconds += day.seconds
        }
        bars = grouped
    }
}
