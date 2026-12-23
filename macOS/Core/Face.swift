import SwiftUI
import AppIntents
import AppKit
import WidgetKit

struct SetTimer: AppIntent {
    static var title: LocalizedStringResource { "Управление таймером Secunda" }
    static var isDiscoverable: Bool { false }
    static var openAppWhenRun: Bool { false }
    @available(macOS 26.0, *)
    static var supportedModes: IntentModes { .background }
    @Parameter(title: "Запустить") var start: Bool

    init() {}
    init(start: Bool) { self.start = start }

    @MainActor
    func perform() async throws -> some IntentResult {
        #if WIDGET_EXTENSION
        let host = Bundle.main.bundleURL.deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent()
        guard host.pathExtension == "app",
              let command = URL(string:start ? "secunda-local://start" : "secunda-local://stop") else {
            throw CocoaError(.fileNoSuchFile)
        }
        let options = NSWorkspace.OpenConfiguration()
        options.activates = false
        options.addsToRecentItems = false
        options.promptsUserIfNeeded = false
        options.arguments = ["--widget-command"]
        _ = try await NSWorkspace.shared.open([command],withApplicationAt:host,configuration:options)
        // Launch Services can finish before the host has published its snapshot.
        for _ in 0..<40 {
            if let data = Provider.load(), data.running == start || (start && data.asksForProject == true) { return .result() }
            try await Task.sleep(for:.milliseconds(50))
        }
        throw CocoaError(.fileReadUnknown)
        #else
        guard let delegate = NSApp.delegate as? AppDelegate else { throw CocoaError(.fileReadUnknown) }
        delegate.handleTimer(start:start)
        return .result()
        #endif
    }
}

struct Palette {
    let light: Bool
    let olive: Bool
    let tinted: Bool

    init(_ scheme: ColorScheme, theme: AppTheme = .system, tinted: Bool = false) {
        light = theme == .system ? scheme == .light : theme != .dark
        olive = theme == .olive
        self.tinted = tinted
    }

    var white: Bool { light && !olive }
    var ink: Color { tinted ? .primary : Color(rgb:olive ? 0x302d22 : white ? 0x292929 : 0xf4f7fa) }
    var sub: Color { tinted ? .primary.opacity(0.75) : Color(rgb:olive ? 0x706957 : white ? 0x636366 : 0xabb8c9) }
    var accent: Color { tinted ? .primary : Color(rgb:olive ? 0x56662c : white ? 0x0068da : 0x72e7c3) }
    var line: Color { tinted ? .primary.opacity(0.14) : light ? Color(rgb:olive ? 0x78643e : 0x808084).opacity(0.18) : Color(rgb:0x36414d) }
    var inactive: Color { light ? Color(rgb:olive ? 0xb8ae96 : 0xbabac0) : sub }
    var bar: Color { Color(rgb:olive ? 0x92a363 : white ? 0x66adf5 : 0x428f84) }
    var sidebar: Color {
        guard light else { return .clear }
        return olive ? Color(rgb:0xf1dfb6).opacity(0.22) : Color(rgb:0xf7f7f7)
    }
    var surface: LinearGradient {
        let colors: [Color] = switch (white,olive) {
        case (true,_): [.white,.white]
        case (_,true): [Color(rgb:0xfffbef),Color(rgb:0xf7eedb)]
        default: [Color(rgb:0x232e3c),Color(rgb:0x151c26)]
        }
        return LinearGradient(colors:colors,startPoint:.topLeading,endPoint:.bottomTrailing)
    }
    func intensity(_ time: Double) -> Color {
        if tinted { return Color.primary.opacity(time == 0 ? 0.22 : time < 3600 ? 0.52 : time < 7200 ? 0.76 : 1) }
        switch time {
        case ...0: return Color(rgb:olive ? 0xebe2ce : white ? 0xededf0 : 0x485461)
        case ..<3600: return Color(rgb:olive ? 0xd3dfab : white ? 0xd7eaff : 0x387c74)
        case ..<7200: return Color(rgb:olive ? 0xa9bd77 : white ? 0x91c7ff : 0x46b69e)
        default: return accent
        }
    }
}

extension Color {
    init(rgb: Int) {
        self.init(red:Double(rgb>>16)/255,green:Double((rgb>>8)&255)/255,blue:Double(rgb&255)/255)
    }
}

struct Controls: View {
    @Environment(\.colorScheme) var scheme
    @Environment(\.accessibilityReduceTransparency) private var opaque
    @Environment(\.widgetRenderingMode) private var mode
    let running: Bool
    let language: AppLanguage
    var compact = false
    var glass = false
    var single = false
    var theme: AppTheme = .system
    var action: ((Bool)->Void)?
    var body: some View {
        let p = Palette(scheme,theme:theme)
        let lightWindow = p.light
        HStack(spacing:8) {
            ForEach(single ? [!running] : [true,false],id:\.self) { play in
                let enabled = play != running
                let lightTint = play ? (p.white ? Color(rgb:0x007aff) : p.accent) : Color(rgb:p.olive ? 0xa3412a : 0xd5322b)
                let color = lightWindow ? lightTint : (play ? p.accent : Color(rgb:0xff826f))
                let inactive = lightWindow ? Color(rgb:p.olive ? 0xede4ce : 0xe9e9eb) : Color(rgb:0x34404e)
                let label = HStack(spacing:5) {
                    Image(systemName:play ? "play.fill" : "stop.fill").font(.system(size:compact ? 10 : 12))
                    Text(language(play ? "Старт" : "Стоп")).font(.system(size:compact ? 13 : 15,weight:.semibold))
                }
                .lineLimit(1).minimumScaleFactor(0.7)
                .frame(maxWidth:.infinity,maxHeight:.infinity)
                .contentShape(Capsule())
                let button = label
                .foregroundStyle(enabled ? (lightWindow || (play && p.light) ? .white : Color(rgb:0x11252c)) : p.sub.opacity(0.72))
                .background(enabled ? color : inactive,in:Capsule())
                if let action {
                    Button { action(play) } label: {
                        if #available(macOS 26, *), glass, !opaque {
                            let tint = lightWindow ? lightTint : (play ? Color(rgb:0x64eac1) : Color(rgb:0xff927d))
                            let text = lightWindow ? Color.white : Color(rgb:0x092327)
                            label.foregroundStyle(enabled ? text : Color.primary.opacity(0.68))
                                .glassEffect(.regular.tint(enabled ? tint : nil).interactive(enabled),in:Capsule())
                        } else { button }
                    }.buttonStyle(.plain).disabled(!enabled)
                } else {
                    Button(intent:SetTimer(start:play)) {
                        if mode == .fullColor {
                            button
                        } else {
                            // Tinted widgets flatten opaque foreground and fill to the same tint.
                            label.foregroundStyle(.primary)
                                .background(Capsule().fill(.primary.opacity(enabled ? 0.13 : 0.04)))
                                .overlay(Capsule().strokeBorder(.primary.opacity(enabled ? 0.82 : 0.28),lineWidth:1.3))
                                .opacity(enabled ? 1 : 0.55)
                        }
                    }.buttonStyle(.plain).disabled(!enabled)
                }
            }
        }
    }
}

// Only this text needs a new value every second. The chart and calendar
// follow minute changes and updates to the session list.
struct ElapsedText: View {
    let seconds: Double
    let at: Date
    let running: Bool
    var body: some View {
        if running {
            TimelineView(.periodic(from:at,by:1)) { context in
                Text(Clock.duration(seconds + max(0,context.date.timeIntervalSince(at)),seconds:true))
            }
        } else {
            Text(Clock.duration(seconds,seconds:true))
        }
    }
}

/// The ring of days with a second hand, as in the icon.
struct Mark: Shape {
    func path(in rect: CGRect) -> Path {
        let unit = min(rect.width,rect.height)/24, center = CGPoint(x:rect.midX,y:rect.midY)
        var path = Path()
        for index in 0..<8 {
            let angle = Double(index) * .pi/4
            path.addEllipse(in:CGRect(x:center.x+9.8*unit*cos(angle)-1.7*unit,y:center.y+9.8*unit*sin(angle)-1.7*unit,width:3.4*unit,height:3.4*unit))
        }
        var hand = Path()
        hand.move(to:center)
        hand.addLine(to:CGPoint(x:center.x+3.9*unit,y:center.y-3.9*unit))
        path.addPath(hand.strokedPath(StrokeStyle(lineWidth:2.8*unit,lineCap:.round)))
        return path
    }
}

struct Face: View {
    @Environment(\.colorScheme) var scheme
    @Environment(\.widgetRenderingMode) private var mode
    let snapshot: Snapshot
    private var lang: AppLanguage { snapshot.language ?? .ru }
    let now: Date
    var action: ((Bool)->Void)?
    var body: some View {
        let theme = snapshot.theme ?? .system
        let p = Palette(scheme,theme:theme,tinted:action == nil && mode != .fullColor)
        let h = History(snapshot.sessions,now:now)
        let days = h.recent(31)
        let count = days.filter { h[$0] > 0 }.count
        let total = days.reduce(0) { $0 + h[$1] }
        let streak = h.streak >= 31 ? max(h.streak,snapshot.previousStreak ?? 0) : h.streak
        GeometryReader { geo in
            let scale = min(geo.size.width/404,geo.size.height/188)
            VStack(spacing:0) {
                HStack(spacing:7) {
                    Mark().fill(p.accent).frame(width:17,height:17).accessibilityHidden(true)
                    Text(lang("Сегодня")).font(.system(size:15,weight:.semibold))
                    Circle().fill(snapshot.running ? p.accent : p.sub).frame(width:6,height:6)
                    Text(lang(snapshot.running ? "Идёт" : snapshot.paused ? "Автопауза" : "Пауза")).foregroundStyle(p.sub).font(.system(size:12))
                    Spacer()
                    if snapshot.showStreak && streak > 0 {
                        Text(lang.streak(streak)).font(.system(size:13,weight:.semibold)).foregroundStyle(p.sub)
                    }
                }.frame(height:18)
                HStack(spacing:12) {
                    Group {
                        if snapshot.running && action == nil {
                            Text(now.addingTimeInterval(-h[h.today]),style:.timer)
                        } else { ElapsedText(seconds:h[h.today],at:now,running:snapshot.running) }
                    }
                    .font(.system(size:40,weight:.medium).monospacedDigit()).tracking(-1.3)
                    .minimumScaleFactor(0.75).frame(maxWidth:.infinity,alignment:.leading)
                    Controls(running:snapshot.running,language:lang,compact:true,glass:action != nil,theme:theme,action:action).frame(width:178,height:32)
                }.frame(height:43)
                Rectangle().fill(p.line).frame(height:1).padding(.vertical,4)
                HStack(spacing:0) {
                    ForEach(Array(days.suffix(7)),id:\.self) { day in
                        VStack(spacing:1) {
                            Text(lang.date(day,"EEE").capitalized).font(.system(size:12,weight:.medium))
                            Text(Clock.duration(h[day])).font(.system(size:14,weight:.semibold).monospacedDigit())
                        }.frame(maxWidth:.infinity)
                        .foregroundStyle(day == h.today ? p.accent : h[day] > 0 ? p.ink : p.sub)
                    }
                }.padding(.horizontal,-6).frame(height:35)
                VStack(spacing:6) {
                    ForEach(0..<2,id:\.self) { row in
                        HStack(spacing:0) {
                            ForEach(0..<16,id:\.self) { col in
                                let i = row*16+col
                                if i < 31 {
                                    let d = days[i]
                                    Circle().fill(p.intensity(h[d])).frame(width:11,height:11)
                                        .overlay { if i == 30 { Circle().stroke(p.accent,lineWidth:1.6).padding(-2.6) } }
                                        .frame(maxWidth:.infinity)
                                        .accessibilityLabel(lang.date(d,"d MMMM")+" "+lang.units(h[d]))
                                } else { Color.clear.frame(maxWidth:.infinity).frame(height:11) }
                            }
                        }
                    }
                }.padding(.horizontal,-6).frame(height:43)
                HStack {
                    Text(lang("31 день")).foregroundStyle(p.sub)
                    Spacer()
                    Text(lang.summary(count,of:31,total:total)).fontWeight(.semibold)
                }.font(.system(size:14)).frame(height:20)
            }
            .foregroundStyle(p.ink).lineLimit(1)
            .frame(width:364,height:188).frame(width:404)
            .scaleEffect(scale,anchor:.center)
            .frame(width:geo.size.width,height:geo.size.height)
        }
        .environment(\.locale,lang.locale)
    }
}

struct SmallFace: View {
    let snapshot: Snapshot
    let now: Date
    @Environment(\.colorScheme) private var scheme
    @Environment(\.widgetRenderingMode) private var mode
    var body: some View {
        let lang = snapshot.language ?? .ru
        let p = Palette(scheme,theme:snapshot.theme ?? .system,tinted:mode != .fullColor)
        let h = History(snapshot.sessions,now:now)
        let elapsed = h[h.today]
        VStack(alignment:.leading,spacing:0) {
            HStack(spacing:6) {
                Circle().fill(snapshot.running ? p.accent : p.sub).frame(width:7,height:7)
                Text(lang("Сегодня")).font(.system(size:14,weight:.semibold))
            }
            Spacer(minLength:4)
            Group {
                if snapshot.running { Text(now.addingTimeInterval(-elapsed),style:.timer) }
                else { Text(Clock.duration(elapsed,seconds:true)) }
            }.font(.system(size:31,weight:.medium).monospacedDigit()).tracking(-1)
            if let goal = snapshot.goalMinutes {
                let share = min(1,elapsed/Double(max(1,goal)*60))
                GeometryReader { frame in
                    Capsule().fill(p.sub.opacity(0.25)).overlay(alignment:.leading) {
                        Capsule().fill(p.accent).frame(width:frame.size.width*share)
                    }
                }.frame(height:4).padding(.top,6)
                    .accessibilityLabel(lang("Цель на день")).accessibilityValue("\(Int(share*100))%")
            } else {
                Text(lang(snapshot.running ? "Идёт" : snapshot.paused ? "Автопауза" : "Пауза"))
                    .font(.system(size:12)).foregroundStyle(p.sub)
            }
            Spacer(minLength:4)
            Controls(running:snapshot.running,language:lang,compact:true,single:true,theme:snapshot.theme ?? .system).frame(height:32)
        }.padding(16).foregroundStyle(p.ink).lineLimit(1).minimumScaleFactor(0.6)
        .environment(\.locale,lang.locale)
    }
}

struct GoalLine: View {
    let seconds: Double
    let minutes: Int
    let lang: AppLanguage
    let p: Palette
    var compact = false
    var body: some View {
        let target = Double(max(1,minutes)*60)
        let progress = min(1,max(0,seconds/target))
        VStack(spacing:4) {
            HStack {
                Text(lang(progress >= 1 ? "Цель выполнена" : "Цель на день"))
                Spacer()
                if compact { Text(lang.units(target)).foregroundStyle(p.sub) }
                Text("\(Int(progress*100))%").foregroundStyle(p.accent)
            }.font(.system(size:compact ? 11 : 14,weight:.semibold))
            GeometryReader { frame in
                Capsule().fill(p.sub.opacity(0.25)).overlay(alignment:.leading) {
                    Capsule().fill(p.accent).frame(width:frame.size.width*progress)
                }
            }.frame(height:compact ? 4 : 7)
            if !compact {
                HStack {
                    Text(lang.units(seconds)+" / "+lang.units(target))
                    Spacer()
                    Text((seconds > target ? "+ " : lang("Осталось")+" ")+lang.units(abs(target-seconds))).foregroundStyle(p.sub)
                }.font(.system(size:11))
            }
        }
    }
}

// ImageRenderer cannot render an AppKit link. A standalone preview uses the same label.
private struct WidgetLink<Content:View>: View {
    let destination:URL
    @ViewBuilder let label: ()->Content
    var body: some View {
        #if WIDGET_EXTENSION
        Link(destination:destination,label:label)
        #else
        label()
        #endif
    }
}

struct LargeFace: View {
    let snapshot:Snapshot
    let now:Date
    @Environment(\.colorScheme) var scheme
    @Environment(\.widgetRenderingMode) var mode
    private var lang:AppLanguage { snapshot.language ?? .ru }
    private var p:Palette { Palette(scheme,theme:snapshot.theme ?? .system,tinted:mode != .fullColor) }
    private var live:Session? { snapshot.running ? snapshot.sessions.first : nil }
    private func projects(_ days:[Date]) -> [WidgetTotal] {
        guard let start = days.first, let week = snapshot.week else { return [] }
        var groups: [String?:WidgetTotal] = [:]
        for entry in week where entry.day >= start {
            groups[entry.project?.id,default:WidgetTotal(day:start,project:entry.project,seconds:0)].seconds += entry.seconds
        }
        if let live {
            groups[live.project?.id,default:WidgetTotal(day:start,project:live.project,seconds:0)].seconds += max(0,now.timeIntervalSince(max(live.start,start)))
        }
        return groups.values.sorted { $0.seconds > $1.seconds }
    }

    var body: some View {
        let h = History(snapshot.sessions,now:now)
        let days = h.recent(7)
        let total = days.reduce(0) { $0+h[$1] }
        let top = projects(days)
        let peak = max(1,days.map { h[$0] }.max() ?? 1)
        VStack(spacing:8) {
            HStack(spacing:6) {
                Mark().fill(p.accent).frame(width:17,height:17).accessibilityHidden(true)
                Text(lang("Сегодня")).fontWeight(.bold)
                Spacer()
                if snapshot.week != nil {
                    WidgetLink(destination:URL(string:"secunda-local://choose")!) {
                        HStack(spacing:4) {
                            Circle().fill(live?.project.map { Color(rgb:$0.rgb) } ?? p.sub).frame(width:8,height:8)
                            Text(live?.project?.name ?? lang("Проект")).font(.system(size:12))
                            Image(systemName:"chevron.down").font(.caption2)
                        }
                    }
                }
                WidgetLink(destination:URL(string:"secunda-local://about")!) {
                    Image(systemName:"bubble.left").frame(width:24,height:22)
                }
            }
            HStack {
                Group {
                    if snapshot.running { Text(now.addingTimeInterval(-h[h.today]),style:.timer) }
                    else { Text(Clock.duration(h[h.today],seconds:true)) }
                }.font(.system(size:30,weight:.semibold).monospacedDigit()).frame(maxWidth:.infinity,alignment:.leading)
                Controls(running:snapshot.running,language:lang,compact:true,theme:snapshot.theme ?? .system)
                    .frame(width:144,height:30)
            }
            Divider()
            if let minutes = snapshot.goalMinutes {
                GoalLine(seconds:h[h.today],minutes:minutes,lang:lang,p:p)
                Divider()
            }
            HStack {
                Text(lang("Последние 7 дней"))
                Spacer()
                Text(lang.units(total)).foregroundStyle(p.accent)
            }.font(.system(size:14,weight:.bold))
            GeometryReader { space in
                HStack(alignment:.bottom,spacing:4) {
                    ForEach(days,id:\.self) { day in
                        VStack(spacing:3) {
                            Text(Clock.duration(h[day])).font(.system(size:10))
                            RoundedRectangle(cornerRadius:4)
                                .fill(h[day] == 0 ? p.inactive : day == h.today ? p.accent : p.accent.opacity(0.6))
                                .frame(width:20,height:max(3,(space.size.height-37)*h[day]/peak))
                            Text(lang.date(day,"EEE").capitalized).font(.system(size:11))
                        }.frame(maxWidth:.infinity,maxHeight:.infinity,alignment:.bottom)
                    }
                }
            }
            if snapshot.showStreak && h.streak > 0 {
                Text(lang.streak(h.streak >= 31 ? max(h.streak,snapshot.previousStreak ?? 0) : h.streak)).font(.caption.bold()).foregroundStyle(p.accent)
            }
            if !top.isEmpty {
                Divider()
                HStack {
                    ForEach(Array(top.prefix(3).enumerated()),id:\.offset) { _, group in
                        let tag = group.project
                        let target = tag.map { "secunda-local://project/"+$0.id } ?? "secunda-local://untagged"
                        WidgetLink(destination:URL(string:target)!) {
                            VStack(spacing:2) {
                                HStack(spacing:4) {
                                    Circle().fill(tag.map { Color(rgb:$0.rgb) } ?? p.inactive).frame(width:8,height:8)
                                    Text(tag?.name ?? lang("Без тега"))
                                }
                                Text(lang.units(group.seconds)).foregroundStyle(p.sub)
                            }.font(.system(size:11,weight:.medium)).frame(maxWidth:.infinity)
                        }
                    }
                }
            }
        }.padding(16).foregroundStyle(p.ink).lineLimit(1).minimumScaleFactor(0.7)
        .environment(\.locale,lang.locale)
    }
}

struct ExtraLargeFace: View {
    let snapshot: Snapshot
    let now: Date
    @Environment(\.colorScheme) private var scheme
    @Environment(\.widgetRenderingMode) private var mode
    private var lang: AppLanguage { snapshot.language ?? .ru }
    private var p: Palette { Palette(scheme,theme:snapshot.theme ?? .system,tinted:mode != .fullColor) }

    var body: some View {
        let data = WidgetOverview(snapshot,now:now)
        let elapsed = data.history[data.history.today]
        GeometryReader { geo in
            let scale = min(geo.size.width/680,geo.size.height/320)
            VStack(spacing:14) {
                HStack(spacing:18) {
                    VStack(alignment:.leading,spacing:0) {
                        HStack(spacing:6) {
                            Mark().fill(p.accent).frame(width:17,height:17).accessibilityHidden(true)
                            Text(lang("Сегодня")+", "+lang.date(now,"d MMMM")).foregroundStyle(p.sub)
                        }.font(.system(size:14,weight:.semibold))
                        Group {
                            if snapshot.running { Text(now.addingTimeInterval(-elapsed),style:.timer) }
                            else { Text(Clock.duration(elapsed,seconds:true)) }
                        }.font(.system(size:41,weight:.medium).monospacedDigit()).tracking(-1.4)
                    }.frame(width:204,alignment:.leading)
                    if let goal = snapshot.goalMinutes {
                        GoalLine(seconds:elapsed,minutes:goal,lang:lang,p:p,compact:true)
                    } else { Spacer() }
                    Controls(running:snapshot.running,language:lang,single:true,theme:snapshot.theme ?? .system)
                        .frame(width:128,height:38)
                }.frame(height:65)
                HStack(spacing:10) {
                    metric("За 7 дней",lang.units(data.weekly))
                    metric("За 30 дней",lang.units(data.monthly))
                    if snapshot.showStreak {
                        let n = data.streak
                        metric("Серия",lang == .ru ? Clock.days(n) : lang == .en ? (n == 1 ? "1 day" : "\(n) days") : (n == 1 ? "1 día" : "\(n) días"))
                    }
                    metric("За активный день",data.average > 0 ? lang.units(data.average) : "—")
                }
                HStack(alignment:.top,spacing:18) {
                    chart(data).frame(width:343)
                    Rectangle().fill(p.line).frame(width:1)
                    sessions(data)
                }
            }
            .foregroundStyle(p.ink).lineLimit(1).minimumScaleFactor(0.72)
            .padding(.horizontal,21).padding(.vertical,17)
            .frame(width:680,height:320)
            .scaleEffect(scale)
            .frame(width:geo.size.width,height:geo.size.height)
        }.environment(\.locale,lang.locale)
    }

    private func metric(_ key:String, _ value:String) -> some View {
        VStack(alignment:.leading,spacing:4) {
            Text(lang(key)).font(.system(size:12,weight:.medium)).foregroundStyle(p.sub)
            Text(value).font(.system(size:19,weight:.semibold).monospacedDigit())
        }.padding(.horizontal,12).frame(maxWidth:.infinity,minHeight:61,alignment:.leading)
            .background(p.sub.opacity(0.11),in:RoundedRectangle(cornerRadius:13,style:.continuous))
    }

    private func chart(_ data:WidgetOverview) -> some View {
        let peak = max(60,data.days.map { data.history[$0] }.max() ?? 0)
        return VStack(alignment:.leading,spacing:9) {
            Text(lang("Последние 30 дней")).font(.system(size:14,weight:.semibold))
            GeometryReader { geo in
                HStack(alignment:.bottom,spacing:4) {
                    ForEach(data.days,id:\.self) { date in
                        let seconds = data.history[date]
                        let color = seconds == 0 ? p.sub.opacity(0.32) : date == data.history.today ? p.accent : p.accent.opacity(0.52+0.38*seconds/peak)
                        RoundedRectangle(cornerRadius:2.5)
                            .fill(color)
                            .frame(height:max(seconds > 0 ? 6 : 3,geo.size.height*seconds/peak))
                            .accessibilityLabel(lang.date(date,"d MMMM")+" · "+lang.units(seconds))
                    }
                }.frame(maxHeight:.infinity,alignment:.bottom)
            }
            HStack {
                Text(lang.date(data.days[0],"d MMM"))
                Spacer()
                Text(lang("Сегодня"))
            }.font(.system(size:11)).foregroundStyle(p.sub)
        }
    }

    private func sessions(_ data:WidgetOverview) -> some View {
        VStack(alignment:.leading,spacing:5) {
            Text(lang("Сессии сегодня")).font(.system(size:14,weight:.semibold))
            if data.intervals.isEmpty {
                Text(lang("Сессий пока нет")).foregroundStyle(p.sub)
                    .frame(maxWidth:.infinity,maxHeight:.infinity,alignment:.center)
            }
            ForEach(Array(data.intervals.enumerated()),id:\.offset) { index, row in
                if index > 0 { Rectangle().fill(p.line).frame(height:1) }
                HStack(spacing:5) {
                    Circle().fill(row.end == nil ? p.accent : p.sub.opacity(0.5)).frame(width:6,height:6)
                    Text(lang.date(row.start,"HH:mm")+" –")
                    Text(row.end.map { lang.date($0,"HH:mm") } ?? lang("сейчас"))
                        .foregroundStyle(row.end == nil ? p.accent : p.ink)
                    Spacer()
                    Text(lang.units((row.end ?? now).timeIntervalSince(row.start))).foregroundStyle(p.sub)
                }.font(.system(size:13,weight:.medium).monospacedDigit()).frame(height:24)
            }
            Spacer(minLength:0)
        }.frame(maxWidth:.infinity,alignment:.leading)
    }
}
