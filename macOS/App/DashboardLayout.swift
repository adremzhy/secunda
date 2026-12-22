import Foundation

struct DashboardLayout {
    static let initialWidth: CGFloat = 340
    static let initialHeight: CGFloat = 250
    let sidebar: ClosedRange<CGFloat>
    let chart: ClosedRange<CGFloat>

    init(_ size: CGSize) {
        sidebar = 304...max(304, size.width - 461)
        chart = 146...max(146, size.height - 285)
    }
}

struct CalendarGridLayout {
    let columns: Int
    let block: CGSize
    let numbered: Bool
    let cell: CGSize
    let header: CGFloat

    init(_ size: CGSize, monthWeeks: Int? = nil, months: Int = 12) {
        if let weeks = monthWeeks {
            columns = 1
            block = size
            numbered = true
            header = 30
            cell = CGSize(width:size.width/7,height:max(1,(size.height-header)/CGFloat(weeks)))
            return
        }
        if months == 3 {
            columns = 3
            block = CGSize(width:size.width/3,height:size.height)
            numbered = true
            header = min(58, max(36, size.height * 0.18))
            cell = CGSize(width:max(1,(block.width-10)/7),height:max(1,(block.height-header-3)/6))
            return
        }
        // Always reserve six weeks so a long month never displaces the next row.
        func capacity(_ count: Int) -> CGFloat {
            min((size.width / CGFloat(count) - 12) / 7,
                (size.height / CGFloat(12 / count) - 35) / 6)
        }
        let count = capacity(3) > capacity(4) && capacity(3) >= 18 ? 3 : 4
        columns = count
        block = CGSize(width:size.width / CGFloat(count), height:size.height / CGFloat(12 / count))
        numbered = size.width >= 492 && capacity(count) >= 18
        header = numbered ? min(40, block.height - 111) : min(22, block.height * 0.24)
        let height = max(1, (block.height - header - (numbered ? 3 : 2)) / 6)
        let width = max(1, (block.width - 10) / 7)
        cell = CGSize(width:min(width, height * (numbered ? 1.55 : 1.28)), height:height)
    }

    // A nil slot denotes the heading. Day slots include Monday-based leading blanks.
    func rect(month: Int, slot: Int?) -> CGRect {
        let x = CGFloat(month % columns) * block.width
        let y = CGFloat(month / columns) * block.height
        guard let slot else {
            return CGRect(x:x,y:y,width:block.width,height:header - (numbered ? 14 : 0))
        }
        let left = x + (block.width - 7*cell.width)/2
        let origin = CGPoint(x:left + CGFloat(slot % 7)*cell.width,y:y + header + CGFloat(slot / 7)*cell.height)
        return CGRect(origin:origin,size:cell)
    }
}

enum CalendarMode: String, CaseIterable {
    case month, three, year
    var unit: Calendar.Component { self == .year ? .year : .month }
    var months: Int { self == .year ? 12 : self == .three ? 3 : 1 }

    func firstMonth(endingAt page: Date, calendar: Calendar) -> Date {
        self == .three ? (calendar.date(byAdding:.month,value:-2,to:page) ?? page) : page
    }
}

enum CalendarCapacity: Equatable {
    case numberedYear, shortWide, threeMonths, dots

    init(_ size: CGSize) {
        if size.width < 492 || size.height < 155 { self = .dots }
        else if size.width >= 600 { self = CalendarGridLayout(size).numbered ? .numberedYear : .shortWide }
        else { self = .threeMonths }
    }

    func display(_ choice:CalendarMode, forceYear:Bool) -> CalendarMode {
        choice == .year && (self == .threeMonths || self == .shortWide) && !forceYear ? .three : choice
    }
}
