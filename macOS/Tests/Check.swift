import Foundation

@main @MainActor
struct Check {
    static var count = 0
    static func verify(_ condition: Bool, _ label: String) throws {
        if !condition { throw Problem("FAIL: "+label) }
        count += 1
        print("PASS",label)
    }
    static func main() throws {
        setvbuf(stdout,nil,_IOLBF,0)
        let path = URL.temporaryDirectory.appendingPathComponent("CodeTimeTest-"+UUID().uuidString)
        defer { try? FileManager.default.removeItem(at:path) }
        let m = Model(testDirectory:path)
        let decoder = JSONDecoder()
        let originalThemes = try decoder.decode([AppTheme].self,from:Data("[0,1,2]".utf8))
        try verify(originalThemes == [.system,.olive,.dark],"previous theme values preserved")
        try verify(AppTheme.light.colorScheme == .light && AppTheme.olive.colorScheme == .light && AppTheme.dark.colorScheme == .dark && AppTheme.system.colorScheme == nil,"three themes and system appearance")
        for theme in AppTheme.allCases {
            var settings = Preferences()
            settings.theme = theme
            let saved = try JSONEncoder().encode(settings)
            let restored = try decoder.decode(Preferences.self,from:saved)
            try verify(restored.theme == theme,"appearance round trip \(theme)")
        }
        m.preferences.backup = false
        let now = Date().addingTimeInterval(-172800)
        let day = Calendar.current.startOfDay(for:now)
        let t = day.addingTimeInterval(36000)
        try verify(m.sessions.isEmpty && m.warning == nil,"empty database")
        try verify(m.language == .ru && m.snapshot.language == .ru,"default language")
        let legacy = Data(#"{"sessions":[],"showStreak":true,"paused":false}"#.utf8)
        let oldSnapshot = try JSONDecoder().decode(Snapshot.self,from:legacy)
        try verify(oldSnapshot.language == nil,"pre-language widget snapshot")
        let december = Calendar.current.date(from:DateComponents(year:2026,month:12,day:20))!
        try verify(AppLanguage.ru.date(december,"EEE").capitalized == "Вс" && AppLanguage.en.date(december,"EEE") == "Sun" && AppLanguage.ru.date(december,"EEE").capitalized == "Вс","weekday cache by language")
        try verify(AppLanguage.en.summary(24,of:31,total:172800) == "24 of 31 · 48 h" && AppLanguage.en.units(3720) == "1 h 2 min","English time summaries")
        try verify(AppLanguage.ru.streak(21) == "21 день подряд" && AppLanguage.en.streak(21) == "21-day streak","streak languages")
        m.start(t)
        let liveID = m.live?.id
        m.language = .en
        try verify(m.live?.id == liveID && m.snapshot.language == .en && !m.preferences.backup,"switch during active session")
        m.start(t.addingTimeInterval(300))
        try verify(m.sessions.count == 1 && m.live?.start == t,"double start")
        m.stop(t.addingTimeInterval(3600))
        let reloaded = Model(testDirectory:path)
        try verify(reloaded.language == .en && reloaded.sessions == m.sessions && !reloaded.preferences.backup,"language persists independently")
        m.language = .ru
        m.stop()
        m.start(t.addingTimeInterval(7200))
        m.stop(t.addingTimeInterval(8100))
        try verify(History(m.sessions,now:now.addingTimeInterval(86400))[day] == 4500,"start/stop/resume")
        m.start(t.addingTimeInterval(9000))
        m.check(now:t.addingTimeInterval(10000),idleOverride:899)
        try verify(m.live != nil,"before idle threshold")
        m.check(now:t.addingTimeInterval(10015),idleOverride:914)
        try verify(m.sessions.first?.end == t.addingTimeInterval(9101) && m.paused,"idle deducted")
        m.start(t.addingTimeInterval(11000))
        m.check(now:t.addingTimeInterval(11123),sleeping:true,idleOverride:1)
        try verify(m.live == nil && m.sessions.first?.reason == "sleep","sleep")
        m.preferences.idle = false
        m.preferences.sleep = false
        m.start(t.addingTimeInterval(12000))
        m.check(now:t.addingTimeInterval(13200),sleeping:true,idleOverride:1000)
        try verify(m.live != nil,"autopause disabled")
        let reopened = Model(testDirectory:path)
        try verify(reopened.recovery?.end == t.addingTimeInterval(13200) && reopened.live == nil,"recover open session from checkpoint")
        guard let last = reopened.recovery else { throw Problem("missing checkpoint") }
        try reopened.saveEdit(last)
        let midnight = Clock.shift(day,by:1)
        let cross = Session(midnight.addingTimeInterval(-1800),midnight.addingTimeInterval(3600))
        try reopened.saveEdit(cross)
        let h = History([cross],now:Date())
        try verify(h[day]==1800 && h[midnight]==3600,"midnight split")
        let active = History([Session(midnight.addingTimeInterval(-1800))],now:midnight)
        try verify(active[midnight]==0 && active[day]==1800,"running at midnight")
        var calendar = Calendar(identifier:.gregorian)
        calendar.timeZone = TimeZone(identifier:"Europe/Prague")!
        for (month,d,hours) in [(3,29,23),(10,25,25)] {
            let start = calendar.date(from:DateComponents(year:2026,month:month,day:d))!
            let end = Clock.shift(start,by:1,calendar:calendar)
            try verify(History([Session(start,end)],now:end,calendar:calendar)[start] == Double(hours*3600),"DST \(hours) hours")
        }
        let example = (0..<24).map { i in
            let start = Clock.shift(day,by:-i)
            return Session(start,start.addingTimeInterval(7200))
        }
        let summary = History(example,now:t)
        let days = summary.recent(31)
        try verify(days.count==31 && days.filter { summary[$0]>0 }.count==24 && summary.streak==24 && Clock.units(days.reduce(0){$0+summary[$1]})=="48 ч","24 of 31 / 48 hours")
        var rejected = false
        do { try reopened.saveEdit(Session(t,t.addingTimeInterval(2))) } catch { rejected = true }
        try verify(rejected,"overlap rejected")
        var annotated = cross
        annotated.title = "Изучал Си"
        annotated.notes = "Строки, \"указатели\"\nПроверить malloc 🧪"
        try reopened.saveEdit(annotated)
        let updated = Model(testDirectory:path)
        try verify(updated.sessions.first == annotated,"session details persist on reopen")
        let detailCSV = String(decoding:try Archive.export([annotated],json:false),as:UTF8.self)
        try verify(detailCSV.contains("\"Изучал Си\",\"Строки, \"\"указатели\"\"\nПроверить malloc 🧪\""),"CSV quoting and multiline notes")
        let detailJSON = try JSONSerialization.jsonObject(with:Archive.export([annotated],json:true)) as? [[String:Any]]
        try verify(detailJSON?.first?["notes"] as? String == annotated.notes,"JSON preserves notes")
        let january = calendar.date(from:DateComponents(year:2024,month:1,day:1))!
        let newYear = Session(january.addingTimeInterval(-1800),january.addingTimeInterval(3600))
        let spanning = History([newYear],now:january.addingTimeInterval(7200),calendar:calendar)
        for (period,count) in [(SummaryPeriod.week,7),(.month,30),(.halfYear,6),(.year,12)] {
            let bars = spanning.bars(period)
            try verify(bars.count == count && bars.last?.seconds == 3600 && bars.dropLast().last?.seconds == 1800 &&
                       bars.reduce(0){ $0+$1.seconds } == 5400,"split, total and bucket count \(period)")
        }
        let leap = ActivityPeriod(.year,containing:january,history:spanning)
        try verify(leap.dates.count == 366 && leap.active == 1 && leap.total == 3600,"leap year summary")
        let feb = ActivityPeriod(.month,containing:leap.dates[45],history:spanning)
        try verify(feb.dates.count == 29 && feb.offset == 3,"Monday-based February grid")
        let jan = ActivityPeriod(.month,containing:january,history:spanning)
        let priorMonth = calendar.date(from:DateComponents(year:2023,month:12,day:1))
        try verify(jan.adjacent(-1,by:.month,history:spanning) == priorMonth,"calendar pages back across January")
        try verify(jan.adjacent(1,by:.month,history:spanning) == nil && leap.adjacent(1,by:.year,history:spanning) == nil,"no future pages")
        let oldYear = ActivityPeriod(.year,containing:newYear.start,history:spanning)
        try verify(oldYear.adjacent(1,by:.year,history:spanning) == january && leap.adjacent(-1,by:.year,history:spanning) == oldYear.first,"calendar year navigation")
        let decemberBars = spanning.bars(.month,calendarMonth:newYear.start)
        try verify(decemberBars.count == 31 && decemberBars.first?.id == priorMonth &&
                   decemberBars.last?.seconds == 1800 && decemberBars.reduce(0){ $0+$1.seconds } == oldYear.total,
                   "selected month excludes time after midnight on January 1")
        let januaryBars = spanning.bars(.month,calendarMonth:january)
        try verify(januaryBars.first?.seconds == 3600 && januaryBars.dropFirst().allSatisfy{ $0.seconds == 0 },
                   "current month contains only elapsed time")
        try verify(spanning.sessionCounts[january] == 1 && spanning.sessionCounts[decemberBars.last!.id] == 1,
                   "tooltip session counts across midnight")
        try verify(spanning.bars(.month,calendarMonth:feb.first).map(\.id) == feb.dates &&
                   spanning.bars(.month).count == 30,"calendar February separate from rolling 30 days")
        let start = CalendarMode.three.firstMonth(endingAt:january,calendar:calendar)
        try verify(calendar.component(.month,from:start) == 11 && calendar.component(.year,from:start) == 2023,
                   "rolling three months span New Year")
        let tri = (0..<3).map { ActivityPeriod(.month,containing:calendar.date(byAdding:.month,value:$0,to:start)!,history:spanning) }
        try verify(tri.reduce(0){ $0+$1.dates.count } == 92 && tri.reduce(0){ $0+$1.total } == 5400,
                   "rolling totals count both sides of midnight once")
        let widths:[CGFloat] = [880,535,430,535,880]
        let levels = widths.map { CalendarCapacity(CGSize(width:$0,height:500)) }
        try verify(levels == [.numberedYear,.threeMonths,.dots,.threeMonths,.numberedYear] &&
                   levels.map { $0.display(.year,forceYear:false) } == [.year,.three,.year,.three,.year],
                   "year to three months to dots and back")
        try verify(levels.allSatisfy { $0.display(.month,forceYear:false) == .month &&
            $0.display(.three,forceYear:false) == .three && $0.display(.year,forceYear:true) == .year },
                   "explicit calendar choices")
        try verify(CalendarCapacity(CGSize(width:879,height:275)).display(.year,forceYear:false) == .three,"wide short windows prefer three months")
        let quarters = widths.map { CalendarGridLayout(CGSize(width:$0,height:216),months:3) }
        try verify(quarters.allSatisfy { l in
            l.columns == 3 && l.numbered && l.rect(month:2,slot:41).maxY <= 216 &&
            l.rect(month:2,slot:41).maxX <= l.block.width*3 && l.cell.width >= 18 &&
            l.rect(month:1,slot:nil).maxY < l.rect(month:1,slot:0).minY
        },"three month titles and all six weeks fit")
        try checkOverview(calendar:calendar,midnight:january)
        let small = CalendarGridLayout(CGSize(width:430,height:240))
        let large = CalendarGridLayout(CGSize(width:1140,height:620))
        let laptop = CalendarGridLayout(CGSize(width:879,height:433))
        try verify(laptop.numbered && laptop.cell.height >= 18,"numbered days at 1280 by 803 with default dividers")
        let tall = CalendarGridLayout(CGSize(width:530,height:770))
        try verify(!small.numbered && small.columns == 4 && large.numbered && large.columns == 4 &&
                   tall.numbered && tall.columns == 3,"adaptive annual layouts")
        let minimum = DashboardLayout(CGSize(width:832,height:557))
        try verify(minimum.sidebar.contains(340) && minimum.chart.contains(250) &&
                   minimum.sidebar.upperBound <= 372 && minimum.chart.upperBound <= 273,"minimum dashboard bounds")
        let layouts = stride(from:425,through:1500,by:25).flatMap { w in
            stride(from:215,through:900,by:10).map { h in CalendarGridLayout(CGSize(width:w,height:h)) }
        }
        try verify(layouts.allSatisfy { l in
            l.cell.width * 7 <= l.block.width && l.cell.height * 6 + l.header <= l.block.height &&
            (!l.numbered || min(l.cell.width,l.cell.height) >= 18)
        },"no clipped sixth weeks or crowded numbers while dragging")
        let febGrid = CalendarGridLayout(CGSize(width:700,height:430),monthWeeks:5)
        try verify(febGrid.rect(month:0,slot:feb.offset).midX == 350 &&
                   febGrid.rect(month:0,slot:feb.offset+28).midY == 390,"monthly hit areas align with leap dates")
        try verify(layouts.allSatisfy { l in
            let last = l.rect(month:11,slot:41)
            let label = l.rect(month:11,slot:nil)
            return label.maxY <= l.rect(month:11,slot:0).minY &&
                last.maxX <= l.block.width * CGFloat(l.columns) &&
                last.maxY <= l.block.height * CGFloat(12 / l.columns)
        },"year headers and dates stay inside their blocks")
        let delta = CalendarGridLayout(CGSize(width:1140,height:621)).cell.height - large.cell.height
        try verify(delta > 0 && delta < 0.1,"subpoint resize is continuous across calendar rows")
        try verify(oldYear.dates.count == 365 && oldYear.total == 1800,"previous year")
        for theme in AppTheme.allCases {
            updated.preferences.theme = theme
            let snapshot = try decoder.decode(Snapshot.self,from:JSONEncoder().encode(updated.snapshot))
            try verify(snapshot.theme == theme,"widget appearance \(theme)")
        }
        if let source = CommandLine.arguments.dropFirst().first {
            let original = URL(fileURLWithPath:source)
            let legacyRows = try Store(original,readOnly:true).read()
            let target = path.appendingPathComponent("prior.sqlite")
            try FileManager.default.copyItem(at:original,to:target)
            let migrated = try Store(target)
            try migrated.check()
            let migratedRows = try migrated.read()
            try verify(!legacyRows.isEmpty && migratedRows == legacyRows,"all \(legacyRows.count) original records preserved")
            var test = migratedRows[0]
            test.title = "Проверка"
            test.notes = "one\ntwo"
            try migrated.save(test)
            let checkRow = try Store(target).read()[0]
            try verify(checkRow == test,"legacy record is editable")
            try migrated.restore(from:original)
            let restoredRows = try migrated.read()
            try verify(restoredRows == legacyRows,"read-only pre-tag backup restores to v3")
        }
        let rows = reopened.sessions
        let json = try Archive.export(rows,json:true)
        let csv = try Archive.export(rows,json:false)
        let decoded = try JSONSerialization.jsonObject(with:json) as? [[String:Any]]
        try verify(decoded?.count==rows.count && String(decoding:csv,as:UTF8.self).components(separatedBy:"\r\n").count == rows.count+2,"JSON and CSV")
        reopened.backup(manual:true)
        reopened.flush()
        let folder = reopened.backupFolder
        let latest = folder.appendingPathComponent("Latest.sqlite")
        let saved = try Store(latest,readOnly:true).read()
        try verify(saved==rows,"SQLite snapshot")
        reopened.remove(cross.id)
        try verify(reopened.sessions.count==rows.count-1,"delete")
        try reopened.restore(latest)
        try verify(reopened.sessions==rows,"restore after deletion")
        let bad = path.appendingPathComponent("corrupt.sqlite")
        try Data("invalid".utf8).write(to:bad)
        rejected = false
        do { try reopened.restore(bad) } catch { rejected = true }
        try verify(rejected && reopened.sessions == rows,"invalid restore preserves original")
        for i in 0..<40 {
            try Archive.update(source:reopened.database,folder:folder,now:Clock.shift(day,by:-i*32))
        }
        let copies = try FileManager.default.contentsOfDirectory(atPath:folder.path)
        try verify(copies.filter{$0.hasPrefix("CodeTime-")}.count==42 && copies.contains(where:{$0.hasPrefix("Manual-")}),"retention 30 + 12 and manual")
        let clean = Model(testDirectory:path.appendingPathComponent("reinstall-"+UUID().uuidString))
        try clean.restore(latest)
        try verify(clean.sessions==rows,"restore in fresh install")
        let broken = path.appendingPathComponent("broken-"+UUID().uuidString)
        try FileManager.default.createDirectory(at:broken,withIntermediateDirectories:true)
        try Data("corrupt".utf8).write(to:broken.appendingPathComponent("CodeTime.sqlite"))
        let damaged = Model(testDirectory:broken)
        try damaged.restore(latest)
        try verify(damaged.sessions==rows,"recover damaged database")
        try checkProjects(path.appendingPathComponent("projects-"+UUID().uuidString),calendar:calendar,midnight:january)
        try checkBatch(path.appendingPathComponent("group-"+UUID().uuidString),now:t)
        try checkClockChanges()
        try checkPauses(path.appendingPathComponent("pause-"+UUID().uuidString),now:t)
        try checkSettings(path)
        try checkBackups(path)
        try checkStore(path)
        try checkTags(path)
        try checkResets(path)
        try checkBars()
        print(count,"checks passed")
    }

    static func checkOverview(calendar:Calendar,midnight:Date) throws {
        let now = midnight.addingTimeInterval(3600)
        var snapshot = Snapshot.empty
        let empty = WidgetOverview(snapshot,now:now,calendar:calendar)
        try verify(empty.days.count == 30 && empty.intervals.isEmpty && empty.average == 0,"empty XL")
        snapshot.sessions = [-30,-29,-7,-6,0].map {
            let start = Clock.shift(midnight,by:$0,calendar:calendar)
            return Session(start,start.addingTimeInterval(600))
        }
        let overview = WidgetOverview(snapshot,now:now,calendar:calendar)
        try verify(overview.weekly == 1200 && overview.monthly == 2400 && overview.average == 600,
                   "XL 7 and 30 day boundaries and average per active day")
        snapshot.sessions = [Session(midnight.addingTimeInterval(-120))]
        snapshot.recentIntervals = [WidgetInterval(start:midnight.addingTimeInterval(-120),end:nil),
                                    WidgetInterval(start:midnight.addingTimeInterval(-900),end:midnight)]
        let live = WidgetOverview(snapshot,now:now,calendar:calendar)
        try verify(live.intervals == [WidgetInterval(start:midnight,end:nil)] && live.history[midnight] == 3600 &&
                   live.monthly == 3720 && live.streak == 2,"XL resets a running session at midnight")
    }

    static func checkBatch(_ path:URL,now:Date) throws {
        let m = Model(testDirectory:path)
        m.preferences.backup = false
        let a = SessionTag(name:"libft",rgb:0x5447cc)
        let b = SessionTag(name:"42",rgb:0xff0022)
        let c = SessionTag(name:"push-swap",rgb:0x26ac88)
        for i in 0..<4 {
            let start = now.addingTimeInterval(Double(i)*600)
            var row = Session(start,start.addingTimeInterval(300))
            row.tags = [a,b]
            row.title = "item\(i)"
            row.notes = "private"
            try m.saveEdit(row,catalog:[a,b,c])
        }
        let tickBefore = now.addingTimeInterval(3600)
        let widget = m.widgetSnapshot(now:tickBefore)
        let xl = WidgetOverview(widget,now:tickBefore)
        try verify(xl.intervals.count == 3 && xl.intervals.map(\.start) == Array(m.sessions.prefix(3).map(\.start).reversed()),
                   "XL shows the latest three sessions in chronological order")
        let encoded = String(decoding:try JSONEncoder().encode(widget),as:UTF8.self)
        try verify(!encoded.contains("private") && !encoded.contains("item") && !encoded.contains("libft"),
                   "XL omits notes, titles and private project names")
        let before = m.report(filter:.all,period:.all,now:tickBefore,from:now,to:now)
        try verify(before.total == 1200 && m.todaySeconds(at:tickBefore) == 1200,"warm history and report")
        let orig = m.sessions
        let order = orig.map(\.id)
        var selection = RowSelection()
        selection.select(order[1],in:order,range:false,additive:false)
        selection.select(order[3],in:order,range:true,additive:false)
        try verify(selection.ids == Set(order[1...3]),"shift selection includes both ends")
        selection.select(order[2],in:order,range:false,additive:true)
        try verify(selection.ids == Set([order[1],order[3]]),"toggle individual row")
        var patch = SessionPatch()
        try verify(patch.apply(orig[0]) == orig[0],"default edit is lossless")
        patch.project = c
        patch.notesAction = .append
        patch.notes = "next"
        try m.apply(patch,ids:selection.ids,catalog:m.tags)
        try verify(m.sessions[0] == orig[0] && m.sessions[2] == orig[2],"unselected sessions untouched")
        let updated = m.sessions[1]
        try verify(updated.tags == [c,a,b] && updated.notes == "private\nnext" && updated.title == orig[1].title,"group project and append")
        try verify(updated.start == orig[1].start && updated.end == orig[1].end && updated.checkpoint == orig[1].checkpoint,"unchanged timestamps")
        patch = SessionPatch()
        patch.tagAction = .remove; patch.tags = [a]
        try verify(patch.apply(updated).tags == [c,b],"remove specific tag")
        patch.tagAction = .add
        try verify(patch.apply(updated).tags == [c,a,b],"add avoids duplicates")
        patch.tagAction = .replace
        patch.titleAction = .clear
        try verify(patch.apply(updated).tags == [a] && patch.apply(updated).title == nil,"replace tags and clear title")
        let batchStore = try Store(m.database)
        var first = m.sessions[0]
        first.title = "Only first"
        first.notes = nil
        var second = m.sessions[1]
        second.title = nil
        second.notes = "Only second"
        try batchStore.batch([first,second])
        let two = try batchStore.read()
        try verify(two[0] == first && two[1] == second,"metadata bindings cleared between rows")
        var overlapping = second
        overlapping.end = first.start.addingTimeInterval(10)
        var rejected = false
        do { try batchStore.batch([m.sessions[0],overlapping]) } catch { rejected = true }
        let after = try batchStore.read()
        try verify(rejected && after == two,"changed boundaries still checked and entire batch rolled back")
        try batchStore.batch(Array(m.sessions.prefix(2)))
        let expected = m.sessions
        m.delete(selection.ids)
        try verify(m.report(filter:.all,period:.all,now:tickBefore,from:now,to:now).total == 600 &&
                   m.todaySeconds(at:tickBefore) == 600,"deletion invalidates same-minute reports and summaries")
        try verify(m.sessions.count == 2 && m.canUndo,"group deletion")
        m.undo()
        try verify(m.sessions == expected && m.canUndo,"single undo restores group and metadata")
        m.undo()
        try verify(m.sessions == orig && !m.canUndo,"second undo reverts the group edit")
        var retitled = orig[2]
        retitled.title = "Renamed"
        try m.saveEdit(retitled)
        m.undo()
        try verify(m.sessions == orig && !m.canUndo,"undo a single edit")
        m.remove(order[0])
        var conflict = orig[0]
        conflict.id = UUID().uuidString
        try m.saveEdit(conflict)
        m.undo()
        try verify(m.canUndo && m.warning != nil && m.sessions.first?.id == conflict.id,"undo cannot overwrite new session")
        let portable = path.appendingPathComponent("transfer.sqlite")
        try m.transfer(to:portable)
        let copy = Model(testDirectory:path.appendingPathComponent("other-"+UUID().uuidString))
        copy.preferences.backup = false
        try copy.restore(portable)
        try verify(copy.sessions == m.sessions && copy.tags == m.tags,"portable SQLite includes tags and notes")
        let tick = now.addingTimeInterval(5000)
        m.automatic(.login,now:tick)
        try verify(m.live == nil,"automatic start opt-in")
        m.preferences.options.mode = .ask
        m.start(tick)
        try verify(m.choosing && m.live == nil,"ask before starting")
        m.choosing = false
        m.preferences.options.onLogin = true
        m.preferences.options.automaticProject = c.id
        m.automatic(.login,now:tick)
        try verify(m.todaySeconds(at:tick.addingTimeInterval(15)) == 1215 &&
                   m.history(at:tick.addingTimeInterval(30)) == History(m.sessions,now:tick.addingTimeInterval(30)),
                   "menu and calendar add running time once")
        try verify(m.live?.project == c,"login project")
        let liveID = m.live?.id
        m.preferences.options.onWake = true
        m.automatic(.wake,now:tick)
        try verify(m.live?.id == liveID,"ignore duplicate wake")
        var privateView = m.widgetSnapshot(now:tick)
        try verify(privateView.week == nil && privateView.sessions.allSatisfy { $0.tags == nil && $0.title == nil && $0.notes == nil },"hide widget metadata")
        m.preferences.options.goal = true
        m.preferences.options.showProjects = true
        privateView = m.widgetSnapshot(now:tick)
        try verify(privateView.week?.reduce(0){ $0+$1.seconds } == 1200 && privateView.goalMinutes == 180 && privateView.sessions.first?.project == c,"weekly totals, goal and active project")
        m.stop(tick.addingTimeInterval(30))
        m.preferences.options.onUnlock = true
        m.automatic(.unlock,now:tick.addingTimeInterval(60))
        try verify(m.todaySeconds(at:tick.addingTimeInterval(75)) == 1245 &&
                   m.history(at:tick.addingTimeInterval(80)) == History(m.sessions,now:tick.addingTimeInterval(80)),
                   "unlock adds to the prior completed session")
        try verify(m.live?.project == c,"unlock triggers start")
        m.stop(tick.addingTimeInterval(90))
        m.automatic(.wake,now:tick.addingTimeInterval(120))
        try verify(m.live != nil,"wake triggers start")
        m.stop(tick.addingTimeInterval(150))
        m.preferences.options.mode = .last
        m.start(tick.addingTimeInterval(180))
        try verify(m.todaySeconds(at:tick.addingTimeInterval(195)) == 1305 &&
                   m.history(at:tick.addingTimeInterval(200)) == History(m.sessions,now:tick.addingTimeInterval(200)),
                   "manual restart retains three completed sessions")
        try verify(m.live?.project == c,"manual last project")
        m.stop(tick.addingTimeInterval(210))
        let settings = Model(testDirectory:path)
        try verify(settings.preferences.options == m.preferences.options,"persist launch and goal settings")
        try verify(AppLanguage.preferred(["fr","es-MX"]) == .es && AppLanguage.es.streak(3) == "3 días seguidos","Spanish locale and plurals")
        try verify(Clock.newer("v1.10",than:"1.3") && !Clock.newer("1.3.0",than:"1.3") && !Clock.newer("1.1",than:"1.3"),"release version comparison")
    }

    static func checkProjects(_ path: URL, calendar: Calendar, midnight: Date) throws {
        let model = Model(testDirectory:path)
        model.preferences.backup = false
        let c = SessionTag(name:"Си",rgb:0x00aa98)
        var lib = SessionTag(name:"libft",rgb:0x9154ec)
        let push = SessionTag(name:"push-swap",rgb:0xef5150)
        let catalog = [c,lib,push]
        func session(_ a: Int,_ b: Int,_ tags: [SessionTag]?) -> Session {
            var s = Session(midnight.addingTimeInterval(Double(a)*60),midnight.addingTimeInterval(Double(b)*60))
            s.tags = tags
            return s
        }
        let first = session(-30,60,[lib,c])
        try model.saveEdit(first,catalog:catalog)
        try model.saveEdit(session(90,120,[lib,c]))
        try model.saveEdit(session(180,240,[push,c,lib]))
        try model.saveEdit(session(250,260,nil))
        let rows = model.sessions
        let now = Clock.shift(midnight,by:2,calendar:calendar)
        func report(_ filter: TagFilter,_ period: ReportPeriod = .all) -> Report {
            Report(rows,filter:filter,period:period,now:now,from:midnight,to:midnight,calendar:calendar)
        }
        let all = report(.all)
        try verify(all.total == 190*60 && all.projects.reduce(0){ $0+$1.seconds } == all.total,"primary totals never double count")
        try verify(all.projects.map(\.seconds) == [7200,3600,600],"project order and untagged")
        let detail = report(.project(lib.id))
        try verify(detail.rows.count == 2 && detail.activeDays == 2 && detail.average == 3600 && detail.days.map(\.seconds) == [1800,5400],"project drill-down across midnight")
        try verify(report(.tag(lib.id)).total == 10800 && report(.tag(c.id)).total == 10800,"secondary tag search")
        try verify(report(.project(nil)).total == 600,"untagged filter")
        try verify(report(.project(lib.id),.custom).total == 5400,"custom interval clips overnight sessions")
        try verify(report(.tag("missing")).average == 0 && report(.tag("missing")).days.isEmpty,"empty selection")
        try verify(report(.all,.week).days.count == 7 && report(.all,.month).days.count == 30,"day chart includes gaps")
        let tagCSV = String(decoding:try Archive.export(rows,json:false),as:UTF8.self)
        try verify(tagCSV.contains("\"libft\",\"libft; Си\""),"CSV primary and secondary tags")
        let encoded = try Archive.export(rows,json:true)
        try verify(String(decoding:encoded,as:UTF8.self).contains("push-swap"),"JSON includes projects")
        var rejected = false
        do { try model.saveEdit(first,catalog:catalog+[SessionTag(name:" LIBFT ",rgb:0)]) } catch { rejected = true }
        try verify(rejected && model.sessions == rows,"duplicate name rejected")
        lib.name = "Libft updated"
        lib.rgb = 0xffac20
        rejected = false
        do { try model.saveEdit(session(10,20,[lib]),catalog:[lib,c,push]) } catch { rejected = true }
        let disk = try Store(model.database,readOnly:true).read()
        try verify(rejected && disk == rows,"overlap rolls back catalog changes")
        try model.saveEdit(first,catalog:[lib,c,push])
        let updated = Model(testDirectory:path)
        try verify(updated.sessions.filter { $0.tags?.contains(lib) == true }.count == 3,"rename and color updated globally")
        var changed = first
        changed.tags = [c,lib]
        try updated.saveEdit(changed)
        try verify(updated.sessions.last?.project == c,"switch primary project")
        updated.backup(manual:true)
        updated.flush()
        let copy = Model(testDirectory:path.appendingPathComponent("restored-"+UUID().uuidString))
        try copy.restore(updated.backupFolder.appendingPathComponent("Latest.sqlite"))
        try verify(copy.tags == updated.tags && copy.sessions == updated.sessions,"restore catalog, colors and ordered links")
        copy.remove(first.id)
        try verify(copy.sessions.count == 3 && copy.tags.count == 3,"deletion keeps reusable tags")
        let running = Report([Session(midnight)],filter:.all,period:.all,now:midnight.addingTimeInterval(30),from:midnight,to:midnight,calendar:calendar)
        try verify(running.total == 30 && running.activeDays == 1,"live time in report")
    }

    // Midnight does not exist on these days. The clocks jump from 00:00 to 01:00.
    static func checkClockChanges() throws {
        for (zone,month,day) in [("America/Santiago",9,6),("Africa/Cairo",4,24),("America/Havana",3,8),("Asia/Beirut",3,29)] {
            var cal = Calendar(identifier:.gregorian)
            cal.timeZone = TimeZone(identifier:zone)!
            let noon = cal.date(from:DateComponents(year:2026,month:month,day:day,hour:12))!
            try verify(cal.component(.hour,from:cal.startOfDay(for:noon)) == 1,"\(zone) skips midnight")
            for offset in [0,3] {
                let now = cal.date(byAdding:.day,value:offset,to:noon.addingTimeInterval(7200))!
                let rows = (0..<7).map { i in
                    let start = cal.date(byAdding:.day,value:-i,to:now.addingTimeInterval(-7200))!
                    return Session(start,start.addingTimeInterval(3600))
                }
                let h = History(rows,now:now,calendar:cal)
                try verify(h.recent(7).reduce(0) { $0+h[$1] } == 7*3600 && h.streak == 7 && h.recent(31).count == Set(h.recent(31)).count,
                           "\(zone) week and streak \(offset) days after the change")
                let report = Report(rows,filter:.all,period:.week,now:now,from:now,to:now,calendar:cal)
                try verify(report.days.count == 7 && report.days.last?.id == h.today && report.days.allSatisfy { $0.seconds == 3600 },
                           "\(zone) weekly report \(offset) days after the change")
            }
        }
    }

    static func checkPauses(_ path: URL, now t: Date) throws {
        let m = Model(testDirectory:path)
        m.preferences.backup = false
        let a = SessionTag(name:"libft",rgb:0x5447cc), b = SessionTag(name:"42",rgb:0xff0022)
        m.preferences.options.onWake = true
        m.automatic(.wake,now:t)
        m.check(now:t.addingTimeInterval(900),idleOverride:8000)
        try verify(m.sessions.isEmpty && m.live == nil && m.warning == nil,"automatic start nobody used leaves no session")
        var first = Session(t.addingTimeInterval(1000),t.addingTimeInterval(1600))
        first.tags = [a,b]; first.title = "Title"; first.notes = "Notes"
        try m.saveEdit(first,catalog:[a,b])
        m.resume(first,now:t.addingTimeInterval(2000))
        try verify(m.live?.tags == [a,b] && m.live?.title == nil && m.live?.notes == nil,"continue copies tags only")
        var reminders = 0
        m.returned = { _ in reminders += 1 }
        m.check(now:t.addingTimeInterval(4000),idleOverride:1000)
        try verify(m.sessions.first?.end == t.addingTimeInterval(3000) && m.pausedSession(now:t.addingTimeInterval(4000)) != nil,"idle pause can be counted")
        m.checkReturn(idle:700,now:t.addingTimeInterval(4100))
        m.locked = true
        m.checkReturn(idle:1,now:t.addingTimeInterval(4100))
        try verify(reminders == 0,"no reminder while away or locked")
        m.locked = false
        m.checkReturn(idle:1,now:t.addingTimeInterval(4200))
        try verify(reminders == 1,"one reminder on return")
        m.countPause(now:t.addingTimeInterval(4200))
        try verify(m.live?.start == t.addingTimeInterval(2000) && m.live?.tags == [a,b] && m.sessions.count == 2,"count time away reopens the session")
        m.check(now:t.addingTimeInterval(4300),locking:true,idleOverride:1)
        try verify(m.live != nil,"lock pause is opt-in")
        m.preferences.lock = true
        m.check(now:t.addingTimeInterval(4400),locking:true,idleOverride:1)
        try verify(m.live == nil && m.sessions.first?.end == t.addingTimeInterval(4400) && m.sessions.first?.reason == "sleep","pause on lock")
        try verify(m.pausedSession(now:t.addingTimeInterval(4400+13*3600)) == nil,"old pauses are not offered")
        m.stop()
        m.begin(t.addingTimeInterval(5000),project:nil)
        m.check(now:t.addingTimeInterval(5100),idleOverride:1)
        let crashed = Model(testDirectory:path)
        var shown = 0
        crashed.reveal = { shown += 1 }
        crashed.start(t.addingTimeInterval(6000))
        crashed.resume(now:t.addingTimeInterval(6000))
        try verify(crashed.recovery != nil && crashed.live == nil && shown == 2,"start after a crash opens the window")
        try crashed.saveEdit(crashed.recovery!)
        try verify(!crashed.canUndo && crashed.recovery == nil,"accepting recovery is final")
        crashed.begin(t.addingTimeInterval(7000),project:nil)
        let empty = Model(testDirectory:path)
        try verify(empty.recovery == nil && empty.live == nil && empty.sessions.count == 3,"crash right after start leaves nothing to confirm")
    }

    static func checkSettings(_ path: URL) throws {
        var saved = Preferences()
        saved.minutes = 40; saved.theme = .olive; saved.options.goal = true; saved.options.minutes = 90
        var json = try JSONSerialization.jsonObject(with:JSONEncoder().encode(saved)) as! [String:Any]
        for key in ["streak","lock","notify","hotKey","hotKeyEnabled"] { json[key] = nil }
        json["menu"] = "unexpected"
        var extra = json["extra"] as! [String:Any]
        extra["mode"] = "future"; extra["onWake"] = nil
        json["extra"] = extra
        let read = try JSONDecoder().decode(Preferences.self,from:JSONSerialization.data(withJSONObject:json))
        try verify(read.minutes == 40 && read.theme == .olive && read.options.goal && read.options.minutes == 90 &&
                   read.options.mode == .none && read.menu && read.streak && read.hotKey == HotKey(),"settings survive missing and unknown values")
        try verify(HotKey().label == "⌃⌥⌘T","shortcut label")
        let suite = path.appendingPathComponent("legacy-"+UUID().uuidString).path
        let defaults = UserDefaults(suiteName:suite)!
        defer { defaults.removePersistentDomain(forName:suite) }
        let old: [String:Any] = ["settings":Data("{}".utf8),"language":"es","sidebarWidth":320.0,"NSWindow Frame CodeTimeWindow":"1 2","NSOther":1]
        try verify(!LegacySettings.adopt([:],into:defaults) && LegacySettings.adopt(old,into:defaults) &&
                   defaults.string(forKey:"language") == "es" && defaults.double(forKey:"sidebarWidth") == 320 &&
                   defaults.string(forKey:"NSWindow Frame CodeTimeWindow") == "1 2" && defaults.object(forKey:"NSOther") == nil,"settings follow the new identifier")
        defaults.set("ru",forKey:"language")
        try verify(!LegacySettings.adopt(old,into:defaults) && defaults.string(forKey:"language") == "ru","settings are copied once")
    }

    static func checkBackups(_ path: URL) throws {
        let fm = FileManager.default
        let root = path.appendingPathComponent("shared-"+UUID().uuidString)
        let now = Date()
        func history(_ count: Int) throws -> URL {
            let url = path.appendingPathComponent("source-\(UUID().uuidString).sqlite")
            let base = now.addingTimeInterval(-900000)
            try Store(url).batch((0..<count).map { Session(base.addingTimeInterval(Double($0)*1000),base.addingTimeInterval(Double($0)*1000+500)) },inserting:true)
            return url
        }
        let one = Archive.folder(in:root,name:"Mac: one/two",id:"aaaa")
        let full = try history(50), nearly = try history(40), empty = try history(0)
        try Archive.update(source:full,folder:one,now:now)
        try verify(one.lastPathComponent == "Mac  one two-aaaa" && Archive.folder(in:root,name:"Renamed",id:"aaaa").lastPathComponent == one.lastPathComponent,
                   "folder survives a renamed Mac")
        let two = Archive.folder(in:root,name:"Other",id:"bbbb")
        try Archive.update(source:nearly,folder:two,now:now)
        func latest(_ folder: URL) throws -> Int { try Store(folder.appendingPathComponent("Latest.sqlite"),readOnly:true).count() }
        try verify(try latest(one) == 50 && latest(two) == 40,"two Macs keep separate copies")
        try Archive.update(source:nearly,folder:one,now:now)
        func kept() throws -> [URL] { try fm.contentsOfDirectory(at:one,includingPropertiesForKeys:nil).filter { $0.lastPathComponent.hasPrefix("Kept-") } }
        try verify(try kept().isEmpty && latest(one) == 40,"ordinary deletions rotate normally")
        try Archive.update(source:empty,folder:one,now:now)
        try Archive.update(source:empty,folder:one,now:now.addingTimeInterval(60))
        let copies = try kept()
        try verify(try copies.count == 1 && Store(copies[0],readOnly:true).count() == 40 && latest(one) == 0,"a sudden drop keeps the previous copy")
        try verify(Archive.newest(in:root,own:one)?.count == 40 && Archive.newest(in:root,own:root.appendingPathComponent("New-cccc"))?.count == 40,
                   "offer the newest copy that has sessions")
        try verify(Archive.newest(in:path.appendingPathComponent("missing"),own:one.appendingPathComponent("missing")) == nil,"nothing to offer")
    }

    static func checkStore(_ path: URL) throws {
        let url = path.appendingPathComponent("rules-\(UUID().uuidString).sqlite")
        let store = try Store(url)
        var state: UInt64 = 42
        func random(_ limit: UInt64) -> Double {
            state = state &* 6364136223846793005 &+ 1442695040888963407
            return Double((state >> 33) % limit)
        }
        var rows: [Session] = []
        var accepted = 0, rejected = 0, same = true
        for _ in 0..<1500 {
            let start = Date(timeIntervalSince1970:1_700_000_000+random(400))
            var candidate = Session(start,start.addingTimeInterval(random(6)))
            if !rows.isEmpty, random(3) == 0 { candidate.id = rows[Int(random(UInt64(rows.count)))].id }
            let others = rows.filter { $0.id != candidate.id }
            let clash = others.contains { $0.end! > candidate.start && $0.start < candidate.end! }
            do {
                try store.save(candidate)
                same = same && !clash
                accepted += 1
                rows = others + [candidate]
            } catch { same = same && clash; rejected += 1 }
        }
        let stored = try store.read()
        try verify(same && stored.count == rows.count && accepted > 100 && rejected > 100,"overlap rule matches a full scan on 1500 random edits")
        let end = rows.map { $0.end! }.max()!
        var blocked = false
        do { try store.save(Session(end.addingTimeInterval(-1))) } catch { blocked = true }
        try store.save(Session(end))
        do { try store.save(Session(end.addingTimeInterval(5),end.addingTimeInterval(9))); blocked = false } catch {}
        try verify(blocked,"running session follows the same rule")
        let future = path.appendingPathComponent("future.sqlite")
        do { _ = try Store(future) }
        var bytes = try Data(contentsOf:future)
        bytes[63] = 9 // user_version in the SQLite header
        try bytes.write(to:future)
        var refused = 0
        for readOnly in [true,false] { do { _ = try Store(future,readOnly:readOnly) } catch { refused += 1 } }
        let untouched = try Data(contentsOf:future)
        try verify(refused == 2 && untouched == bytes,"newer database is left untouched")
        let large = try Store(path.appendingPathComponent("large.sqlite"))
        let tag = SessionTag(name:"tag",rgb:1)
        let many = (0..<10000).map { i in
            var s = Session(Date(timeIntervalSince1970:1_600_000_000+Double(i)*1000),Date(timeIntervalSince1970:1_600_000_500+Double(i)*1000))
            s.tags = [tag]
            return s
        }
        try large.batch(many,inserting:true,catalog:[tag])
        let target = try Store(path.appendingPathComponent("target.sqlite"))
        let time = try ContinuousClock().measure { try target.restore(from:large.url) }
        let restored = try target.read()
        print("     restore of 10000 sessions",time)
        try verify(restored == many.reversed() && time < .seconds(1),"large history restores in full and quickly")
    }

    static func checkTags(_ path: URL) throws {
        let m = Model(testDirectory:path.appendingPathComponent("tags-"+UUID().uuidString))
        m.preferences.backup = false
        let a = SessionTag(name:"A",rgb:1), b = SessionTag(name:"B",rgb:2), c = SessionTag(name:"C",rgb:3), d = SessionTag(name:"D",rgb:4)
        let base = Date().addingTimeInterval(-90000)
        for (i,tags) in [[a,b,c,d],[b],[c,a],[b,c],nil].enumerated() {
            var s = Session(base.addingTimeInterval(Double(i)*1000),base.addingTimeInterval(Double(i)*1000+600))
            s.tags = tags
            try m.saveEdit(s,catalog:[a,b,c,d])
        }
        m.begin(base.addingTimeInterval(6000),project:b)
        m.preferences.options.automaticProject = b.id
        let before = m.sessions
        func names() -> [String] { m.sessions.map { ($0.tags ?? []).map(\.name).joined() } }
        try verify(names() == ["B","","BC","CA","B","ABCD"],"tags before")
        m.deleteTag(b)
        try verify(names() == ["","","C","CA","","ACD"] && m.tags.map(\.name) == ["A","C","D"] && m.warning == nil,"deleting a tag closes the gaps")
        try verify(m.sessions.map(\.start) == before.map(\.start) && m.sessions.map(\.end) == before.map(\.end),"deleting a tag keeps sessions and time")
        try verify(m.preferences.options.automaticProject == "none" && m.canUndoTag,"automatic start forgets a deleted project")
        try Store(m.database,readOnly:true).check()
        m.undo()
        try verify(m.sessions == before && m.tags == [a,b,c,d] && m.preferences.options.automaticProject == b.id,"undo restores the tag everywhere")
        m.deleteTag(b)
        m.assign(d,ids:[m.live!.id])
        m.undo()
        try verify(m.live?.tags == [d] && m.sessions[2].tags == [b,c],"undo keeps newer choices")
        var renamed = a
        renamed.name = "  Renamed "; renamed.rgb = 9
        try m.saveTag(renamed)
        try verify(m.sessions.filter { $0.tags?.contains { $0.name == "Renamed" && $0.rgb == 9 } == true }.count == 2,"rename applies everywhere")
        var refused = 0
        for name in ["c","  "] { var bad = a; bad.name = name; do { try m.saveTag(bad) } catch { refused += 1 } }
        try verify(refused == 2 && m.tags.contains { $0.name == "Renamed" },"duplicate and empty names refused")
        m.undo()
        try verify(m.tags == [a,b,c,d],"undo a rename")
        try m.saveTag(SessionTag(name:"New",rgb:5))
        try verify(m.tags.count == 5 && !m.canUndoTag,"new tag without a session")
        let done = m.sessions.last!
        m.assign(c,ids:[done.id])
        try verify(m.sessions.last?.tags == [c,a,b,d],"menu project moves to the front")
        m.assign(nil,ids:[done.id])
        try verify(m.sessions.last?.tags == [a,b,d],"menu removes the project only")
        let local = SessionTag(name:"Local",rgb:7)
        var edited = c; edited.name = "Edited here"
        var elsewhere = d; elsewhere.name = "Changed there"
        let merged = [a,b,edited,d,local].merging(from:[a,b,c,d],to:[a,c,elsewhere,renamedCopy(b)],adding:true)
        try verify(merged.map(\.name) == ["A","Edited here","Changed there","Local","Copy"],"open editor follows tag changes")
        try verify([b].merging(from:[a,b],to:[a],adding:false).isEmpty,"deleted tag leaves the open editor")
    }
    private static func renamedCopy(_ tag: SessionTag) -> SessionTag { SessionTag(name:"Copy",rgb:tag.rgb) }

    static func checkResets(_ path: URL) throws {
        let m = Model(testDirectory:path.appendingPathComponent("reset-"+UUID().uuidString))
        let tag = SessionTag(name:"Tag",rgb:1)
        let base = Date().addingTimeInterval(-90000)
        for i in 0..<3 {
            var s = Session(base.addingTimeInterval(Double(i)*1000),base.addingTimeInterval(Double(i)*1000+600))
            s.tags = [tag]
            try m.saveEdit(s,catalog:[tag])
        }
        m.remove(m.sessions[0].id)
        m.begin(Date().addingTimeInterval(-60),project:tag)
        m.preferences.minutes = 40; m.preferences.theme = .olive; m.preferences.options.goal = true
        m.resetSettings()
        try verify(m.preferences.minutes == 15 && m.preferences.theme == .system && !m.preferences.options.goal && m.preferences.hotKey == HotKey(),"settings reset")
        try verify(m.sessions.count == 3 && m.live != nil && m.tags == [tag],"settings reset keeps history and the timer")
        m.resetSessions(tags:false)
        m.flush()
        try verify(m.sessions.isEmpty && m.live == nil && m.tags == [tag] && !m.canUndo && m.warning == nil,"session reset keeps tags")
        let copies = try FileManager.default.contentsOfDirectory(at:m.backupFolder,includingPropertiesForKeys:nil).filter { $0.lastPathComponent.hasPrefix("BeforeReset-") }
        try verify(copies.count == 1,"reset saves a copy next to the backups")
        let again = Model(testDirectory:path.appendingPathComponent("after-"+UUID().uuidString))
        again.preferences.backup = false
        try again.restore(copies[0])
        try verify(again.sessions.count == 3 && again.recovery == nil && again.live == nil,"copy includes the session that was running")
        again.preferences.folder = "/dev/null/unplugged"
        again.preferences.options.automaticProject = tag.id
        again.resetSessions(tags:true)
        try verify(again.sessions.isEmpty && again.tags.isEmpty && again.warning == nil && again.preferences.options.automaticProject == "none","full reset works without the backup drive")
        again.begin(Date(),project:nil)
        try verify(again.live != nil,"timer works after a reset")
    }

    static func checkBars() throws {
        var cal = Calendar(identifier:.gregorian)
        cal.timeZone = TimeZone(identifier:"Europe/Prague")!
        cal.firstWeekday = 2
        let now = cal.date(from:DateComponents(year:2026,month:12,day:22,hour:20))!
        let rows = (0..<800).map { i -> Session in
            let start = Clock.shift(cal.startOfDay(for:now),by:-i,calendar:cal).addingTimeInterval(36000)
            return Session(start,start.addingTimeInterval(3600))
        }
        func report(_ period: ReportPeriod,_ filter: TagFilter = .all) -> Report {
            Report(rows,filter:filter,period:period,now:now,from:now,to:now,calendar:cal)
        }
        for (period,unit,count) in [(ReportPeriod.week,Calendar.Component.day,7),(.month,.day,30),(.halfYear,.weekOfYear,26),(.year,.month,12),(.all,.month,27),(.custom,.day,1)] {
            let r = report(period)
            try verify(r.unit == unit && r.bars.count == count,"bars \(period) \(r.bars.count)")
            let joined = zip(r.bars,r.bars.dropFirst()).allSatisfy { Clock.shift($0.last,by:1,calendar:cal) == $1.id }
            try verify(joined && r.bars.first?.id == r.days.first?.id && r.bars.last?.last == r.days.last?.id &&
                       r.bars.reduce(0) { $0+$1.seconds } == r.total,"bars cover the period \(period)")
        }
        let first = SessionTag(name:"1",rgb:1), second = SessionTag(name:"2",rgb:2)
        var x = rows[0], y = rows[1], z = rows[2]
        x.tags = [first,second]; y.tags = [second]; z.tags = [first]
        let split = Report([x,y,z],filter:.tag(second.id),period:.week,now:now,from:now,to:now,calendar:cal)
        try verify(split.projects.count == 2 && split.projects.reduce(0) { $0+$1.seconds } == split.total && split.total == 7200,"projects follow the tag filter")
        let many = (0..<10000).map { i -> Session in
            var s = Session(now.addingTimeInterval(-Double(i)*9000-4000),now.addingTimeInterval(-Double(i)*9000))
            s.tags = [i%2 == 0 ? first : second]
            return s
        }
        let clock = ContinuousClock()
        let time = (0..<5).map { _ in clock.measure { _ = Report(many,filter:.all,period:.all,now:now,from:now,to:now,calendar:cal) } }.min()!
        print("     summary of 10000 sessions",time)
        try verify(time < .milliseconds(500),"summary of a large history")
    }
}
