import SwiftUI
import AppKit

// Blur the actual desktop behind the window. Keep the data on one surface
// and reserve interactive Liquid Glass for the controls.
private struct WindowMaterial: NSViewRepresentable {
    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.blendingMode = .behindWindow
        view.material = .popover
        view.state = .active
        return view
    }

    func updateNSView(_ view: NSVisualEffectView, context: Context) {}
}

private struct GlassIcon: View {
    let name: String
    var size: CGFloat = 32
    @Environment(\.accessibilityReduceTransparency) private var opaque
    var body: some View {
        let icon = Image(systemName:name).font(.system(size:14,weight:.medium))
            .frame(width:size,height:size).contentShape(Circle())
        if #available(macOS 26, *), !opaque {
            icon.glassEffect(.regular.interactive(),in:Circle())
        } else {
            icon.background(.quaternary,in:Circle())
        }
    }
}

struct Dashboard: View {
    @ObservedObject var model: Model
    @Environment(\.colorScheme) var scheme
    @Environment(\.accessibilityReduceTransparency) private var opaque
    @State private var settings = false
    @State private var reports = false
    private var lang: AppLanguage { model.language }
    @AppStorage("summaryPeriod") private var period = SummaryPeriod.week
    @State private var calendarMode = CalendarMode.month
    @State private var capacity = CalendarCapacity.numberedYear
    @State private var forceYear = false
    private var displayedMode: CalendarMode { capacity.display(calendarMode,forceYear:forceYear) }
    @State private var linkedMonth = false
    @State private var editingGoal = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    private var p: Palette {
        Palette(scheme,theme:model.preferences.theme)
    }

    @ViewBuilder private var backdrop: some View {
        if p.white {
            Color.white
        } else if opaque {
            p.surface
        } else {
            ZStack {
                WindowMaterial()
                LinearGradient(colors:p.light
                    ? [Color(rgb:0xfff9ea).opacity(0.91), Color(rgb:0xfffaeb).opacity(0.86), Color(rgb:0xfbf0d8).opacity(0.84)]
                    : [Color(rgb:0x344c6c).opacity(0.28), Color(rgb:0x0a203d).opacity(0.36), Color(rgb:0x091325).opacity(0.42)],
                    startPoint:.topLeading,endPoint:.bottomTrailing)
            }
        }
    }

    var body: some View {
        VStack(spacing:0) {
            ZStack {
                HStack(spacing:8) {
                    Image(systemName:"chevron.left.forwardslash.chevron.right").foregroundStyle(p.accent)
                    Text("CodeTime").fontWeight(.semibold)
                }.font(.system(size:16))
                HStack {
                    Spacer()
                    Button { reports = true } label: { GlassIcon(name:"chart.bar.fill") }
                        .buttonStyle(.plain).help(lang("Сводка")).accessibilityLabel(lang("Сводка"))
                    Button { settings = true } label: { GlassIcon(name:"gearshape") }
                        .buttonStyle(.plain).help(lang("Настройки")).accessibilityLabel(lang("Настройки")).keyboardShortcut(",",modifiers:.command)
                }.padding(.horizontal,18)
            }.frame(height:52)
            Rectangle().fill(p.line).frame(height:0.75)
            if let message = model.warning {
                HStack {
                    Text(lang(message)).foregroundStyle(.orange).lineLimit(3)
                    Spacer()
                    Button(lang("Настройки")) { settings = true }
                    Button(lang("Закрыть")) { model.warning = nil }
                }.padding(10)
            }
            if let copy = model.offer {
                HStack {
                    let stamp = lang.date(copy.date,"d MMM HH:mm")
                    Text(lang == .ru ? "Найдена резервная копия от \(stamp). Сессий — \(copy.count)." : lang == .es ? "Hay una copia del \(stamp). Sesiones: \(copy.count)." : "Found a backup from \(stamp). Sessions: \(copy.count).")
                        .help(copy.url.path)
                    Spacer()
                    Button(lang("Восстановить")) { model.answerOffer(restore:true) }
                    Button(lang("Не сейчас")) { model.answerOffer(restore:false) }
                }.padding(10)
            }
            if let s = model.recovery {
                HStack {
                    let stamp = lang.date(s.checkpoint,"d MMM HH:mm:ss")
                    Text(lang == .ru ? "Сессия прервалась. Последняя отметка — \(stamp)." : lang == .es ? "Sesión interrumpida. Último registro — \(stamp)." : "Session interrupted. Last checkpoint — \(stamp).")
                    Spacer()
                    Button(lang("Исправить")) { model.edit = s }
                    Button(lang("Принять")) {
                        if s.start == s.end { model.remove(s.id) }
                        else { do { try model.saveEdit(s) } catch { model.warning = error.localizedDescription } }
                    }
                }.padding(10)
            }
            TimelineView(.periodic(from:Date(),by:model.live == nil ? 3600 : 60)) { context in
                let now = max(Date(),model.today)
                let h = model.history(at:now)
                DashboardSplit(palette:p,lang:lang,sidebar:left(h,now),chart:chart(h),dates:calendar(h))
            }
        }
        .background { backdrop.ignoresSafeArea() }.foregroundStyle(p.ink).tint(p.accent)
        .frame(minWidth:832,minHeight:610)
        .sheet(isPresented:$reports,onDismiss:{ model.reportRequest = nil }) { ReportView(model:model) }
        .onChange(of:model.reportRequest,initial:true) { _, project in if project != nil { reports = true } }
        .sheet(isPresented:$model.choosing) { ProjectPicker(model:model) }
        .sheet(isPresented:$model.about) { AboutView(model:model) }
        .sheet(isPresented:$settings) { PreferencesView(model:model) }
        .sheet(item:$model.edit) { item in EditView(model:model,row:item) }
        .environment(\.locale,lang.locale)
        .onReceive(NotificationCenter.default.publisher(for:.init("CodeTimeSettings"))) { _ in settings = true }
    }

    private func left(_ h: History, _ now: Date) -> some View {
        let day = model.selected ?? h.today
        let tomorrow = Clock.shift(day,by:1)
        let rows = model.sessions.prefix { ($0.end ?? now) > day }.filter { $0.start < tomorrow }
        return VStack(alignment:.leading,spacing:0) {
            VStack(alignment:.leading,spacing:0) {
                HStack {
                    Text(lang("Сегодня")).font(.system(size:23,weight:.semibold))
                    Spacer()
                    Text(lang.date(now,"d MMMM, EEE")).font(.system(size:14)).foregroundStyle(p.sub)
                }
                Spacer()
                ElapsedText(seconds:h[h.today],at:now,running:model.live != nil)
                    .font(.system(size:66,weight:.medium).monospacedDigit()).tracking(-2)
                    .minimumScaleFactor(0.7).lineLimit(1).frame(maxWidth:.infinity,alignment:.leading)
                HStack(spacing:7) {
                    Circle().fill(model.live == nil ? p.sub : p.accent).frame(width:8,height:8)
                    Text(model.live != nil ? lang("Таймер запущен") : model.paused ? lang("Автопауза") : lang("На паузе"))
                    Spacer()
                    if model.pausedSession() != nil {
                        Button(lang("Засчитать простой")) { model.countPause() }.buttonStyle(.link)
                            .help(lang("Вернуть время с начала паузы и продолжить сессию"))
                    } else if model.preferences.streak && h.streak > 0 {
                        Text(lang.streak(h.streak)).foregroundStyle(p.sub)
                    }
                }.foregroundStyle(p.accent).font(.system(size:13,weight:.medium)).lineLimit(1).minimumScaleFactor(0.8)
                Spacer()
                if let goal = model.snapshot.goalMinutes {
                    Button { editingGoal = true } label: {
                        GoalLine(seconds:h[h.today],minutes:goal,lang:lang,p:p,compact:true)
                            .padding(.vertical,5).contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .help(lang("Изменить цель"))
                    .accessibilityLabel(lang("Изменить цель"))
                    .accessibilityValue(lang.units(Double(goal * 60)))
                    .popover(isPresented:$editingGoal) {
                        QuickGoal(lang:lang,minutes:goal) { model.preferences.options.minutes = $0 }
                    }
                    Spacer()
                }
                Controls(running:model.live != nil,language:lang,glass:true,theme:model.preferences.theme,action:{ if $0 { model.start() } else { model.stop() } })
                    .disabled(model.recovery != nil).frame(height:42)
            }.padding(.vertical,model.preferences.options.goal ? 9 : 27).frame(height:250)
            Rectangle().fill(p.line).frame(height:1)
            HStack {
                Text(model.selected == nil ? lang("Сессии") : lang.date(day,"d MMMM yyyy")).font(.system(size:20,weight:.semibold)).lineLimit(1).minimumScaleFactor(0.7)
                Spacer()
                if model.selected != nil { Button(lang("Сегодня")) { model.selected = nil; openMonth(Date()) }.buttonStyle(.plain).foregroundStyle(p.accent) }
                Button {
                    let end = min(Date(),day.addingTimeInterval(13*3600))
                    model.edit = Session(max(day,end.addingTimeInterval(-3600)),end)
                } label: { GlassIcon(name:"plus",size:28) }
                .buttonStyle(.plain).help(lang("Добавить сессию"))
            }.padding(.top,22).padding(.bottom,10)
            if model.selected != nil { Text(lang.units(h[day])).foregroundStyle(p.accent) }
            if rows.isEmpty {
                Spacer()
                VStack(spacing:10) {
                    Image(systemName:"clock").font(.system(size:25))
                    Text(lang("Нет сессий за этот день"))
                    if model.selected == nil { Text(lang("Нажми «Старт», чтобы начать.")).font(.callout) }
                }.foregroundStyle(p.sub).frame(maxWidth:.infinity)
                Spacer()
            } else {
                let visible = rows.map { s in
                    let start = max(day,s.start)
                    return ReportRow(session:s,start:start,seconds:min(s.end ?? now,tomorrow).timeIntervalSince(start))
                }
                SessionList(model:model,rows:visible,day:day) { model.edit = $0 }.id(day)
            }
        }.padding(.horizontal,30).padding(.bottom,16)
    }

    private func select(_ day: Date) {
        model.selected = day == model.today ? nil : day
        openMonth(day)
    }

    private func chart(_ h: History) -> some View {
        let selection = Binding<SummaryPeriod>(get:{ linkedMonth ? .month : period },set:{
            period = $0
            linkedMonth = false
        })
        let focus = linkedMonth ? model.month : nil
        let selected = selection.wrappedValue
        let bars = h.bars(selected,calendarMonth:focus)
        let total = bars.reduce(0) { $0 + $1.seconds }
        let title = focus.map { lang.date($0,"LLLL yyyy").capitalized } ?? lang(period.name)
        let series = PageStrip(items:SummaryPeriod.allCases,selection:selection) { page in
            barSeries(page == selected ? bars : h.bars(page,calendarMonth:focus),period:page,today:h.today,focused:page == .month && focus != nil)
        }
        return GeometryReader { geo in
            let inset = min(26,geo.size.height * 0.07)
            let plotHeight = max(10,geo.size.height - 2*inset - 26 - 12 - 26)
            VStack(spacing:12) {
                HStack(spacing:6) {
                    Text(title).font(.system(size:19,weight:.semibold))
                        .lineLimit(1).minimumScaleFactor(0.65)
                    if linkedMonth {
                        Button { linkedMonth = false } label: {
                            Image(systemName:"xmark.circle.fill").foregroundStyle(p.sub)
                        }.buttonStyle(.plain).help(lang("Вернуться к сводке"))
                            .accessibilityLabel(lang("Вернуться к сводке"))
                    }
                    Spacer(minLength:0)
                    Picker(lang("Период"),selection:selection) {
                        ForEach(SummaryPeriod.allCases,id:\.self) { option in
                            Text(lang(option.label)).tag(option)
                        }
                    }.pickerStyle(.segmented).labelsHidden().frame(width:150)
                    Spacer(minLength:0)
                    Text(lang.units(total)).font(.system(size:17,weight:.semibold))
                        .foregroundStyle(p.accent).lineLimit(1).minimumScaleFactor(0.75)
                }.frame(height:26)
                ZStack(alignment:.bottom) {
                    VStack(spacing:0) {
                        ForEach(0..<4,id:\.self) { i in
                            if i > 0 { Spacer() }
                            Rectangle().fill(p.line).frame(height:1)
                        }
                    }.frame(height:plotHeight).padding(.bottom,26)
                    series
                }.clipped()
            }.padding(.vertical,inset)
        }
    }

    private func barSeries(_ bars: [ActivityBar], period: SummaryPeriod,
                           today: Date, focused: Bool) -> some View {
        let peak = max(3600,bars.map(\.seconds).max() ?? 0)
        let dense = period == .month
        let small = period == .year
        let format = period.monthly ? "LLL" : dense ? "d" : "EEE"
        return HStack(spacing:0) {
            ForEach(Array(bars.enumerated()),id:\.element.id) { index, bar in
                let date = bar.id
                let current = focused ? date == (model.selected ?? today) : index == bars.count-1
                let label = lang.date(date,format).replacingOccurrences(of:".",with:"").capitalized
                let details = lang.date(date,period.monthly ? "LLLL yyyy" : "d MMMM yyyy").capitalized + " · " + lang.units(bar.seconds)
                Button {
                    if period.monthly { focusMonth(date) } else { select(date) }
                } label: {
                    BarColumn(fraction:bar.seconds / peak) {
                        if !dense {
                            Text(Clock.duration(bar.seconds))
                                .font(.system(size:small ? 11 : 13,weight:.medium))
                                .lineLimit(1).minimumScaleFactor(0.6)
                        }
                        RoundedRectangle(cornerRadius:dense ? 2 : 5)
                            .fill(current ? p.accent : bar.seconds == 0 ? p.inactive : p.bar)
                            .frame(maxWidth:dense ? 9 : small ? 21 : 34)

                        Text(!dense || (index%5 == 0 && index < bars.count-2) || index == bars.count-1 ? label : "")
                            .font(.system(size:dense ? 10 : small ? 11 : 13))
                            .lineLimit(1).minimumScaleFactor(0.65).frame(height:18)
                    }.foregroundStyle(current ? p.accent : p.ink)
                        .frame(maxWidth:.infinity).contentShape(Rectangle())
                }.buttonStyle(.plain).disabled(date > today).help(details).accessibilityLabel(details)
            }
        }
    }

    private func openMonth(_ date: Date) {
        model.month = date
        if displayedMode != .month { zoom(.month) }
    }

    private func focusMonth(_ date: Date) {
        linkedMonth = true
        openMonth(date)
    }

    private func zoom(_ mode: CalendarMode) {
        guard mode != displayedMode else { return }
        linkedMonth = mode == .month
        withAnimation(reduceMotion ? nil : .easeInOut(duration:0.20)) {
            forceYear = mode == .year && (capacity == .threeMonths || capacity == .shortWide)
            calendarMode = mode
        }
    }

    private func calendar(_ h: History) -> some View {
        let mode = displayedMode
        let unit = mode.unit
        let range = ActivityPeriod(unit,containing:model.month,history:h)
        let pages = CalendarPages(unit:unit,calendar:h.calendar,today:h.today)
        let first = mode.firstMonth(endingAt:range.first,calendar:h.calendar)
        let periods = mode == .three ? [ActivityPeriod(.month,containing:first,history:h),
            ActivityPeriod(.month,containing:Clock.shift(range.first,by:-1,calendar:h.calendar),history:h),range] : [range]
        let summary = lang.summary(periods.reduce(0){ $0+$1.active },of:periods.reduce(0){ $0+$1.dates.count },
                                   total:periods.reduce(0){ $0+$1.total })
        let title: String = switch mode {
        case .month: lang.date(range.first,"LLLL yyyy").capitalized
        case .year: lang.date(range.first,"yyyy")
        case .three: (lang.date(first,"LLL")+" – "+lang.date(range.first,"LLL yyyy")).capitalized
        }
        let setPage: @MainActor @Sendable (Date) -> Void = { date in
            if mode == .year {
                model.month = min(h.today,h.calendar.date(byAdding:.month,value:11,to:date) ?? date)
            } else { model.month = date }
        }
        let selection = Binding(get:{ range.first },set:setPage)
        return VStack(spacing:10) {
            HStack(spacing:6) {
                Text(title).font(.system(size:19,weight:.semibold)).lineLimit(1).minimumScaleFactor(0.61)
                calendarControls(yearView:mode == .year,canAdvance:range.adjacent(1,by:unit,history:h) != nil,
                                 canGoBack:range.first > pages.first) { step in
                    guard let target = range.adjacent(step,by:unit,history:h), target >= pages.first else { return }
                    setPage(target)
                }
                Spacer(minLength:0)
                Picker(lang("Календарь"),selection:Binding(get:{ mode },set:zoom)) {
                    Text(lang("Месяц")).tag(CalendarMode.month)
                    Text(lang("3 мес.")).tag(CalendarMode.three)
                    Text(lang("Год")).tag(CalendarMode.year)
                }.pickerStyle(.segmented).labelsHidden().frame(width:164)
                Spacer(minLength:0)
                Text(summary).foregroundStyle(p.sub).lineLimit(1).minimumScaleFactor(0.68)
            }.frame(height:27)
            PageStrip(items:pages,selection:selection) { date in
                CalendarPage(mode:mode,first:mode.firstMonth(endingAt:date,calendar:h.calendar),
                             history:h,selected:model.selected,lang:lang,palette:p,chooseMonth:focusMonth) { day in
                    model.selected = day == h.today ? nil : day
                    if mode != .three { model.month = day }
                }
            }
            .id(mode)
            .transition(.opacity)
            .frame(maxWidth:.infinity,maxHeight:.infinity,alignment:.top)
            .onGeometryChange(for:CalendarCapacity.self) { CalendarCapacity($0.size) } action: { value in
                guard capacity != value else { return }
                capacity = value
                forceYear = false
            }
        }.padding(.top,18).padding(.bottom,10)
        .clipped()
        .contentShape(Rectangle())
        .simultaneousGesture(MagnifyGesture().onEnded { value in
            if value.magnification < 0.9 { zoom(mode == .month ? .three : .year) }
            if value.magnification > 1.1 { zoom(mode == .year ? .three : .month) }
        })
    }

    @ViewBuilder private func calendarControls(yearView:Bool,canAdvance:Bool,canGoBack:Bool,
                                               changePage: @escaping (Int) -> Void) -> some View {
        let next = yearView ? "Следующий год" : "Следующий месяц"
        let previous = yearView ? "Предыдущий год" : "Предыдущий месяц"
        let controls = HStack(spacing:0) {
            ForEach([-1,1],id:\.self) { step in
                Button { changePage(step) } label: {
                    Image(systemName:step == 1 ? "chevron.right" : "chevron.left")
                        .font(.system(size:12,weight:.semibold)).frame(width:31,height:27).contentShape(Rectangle())
                }.buttonStyle(.plain).disabled(step == 1 ? !canAdvance : !canGoBack)
                    .accessibilityLabel(lang(step == 1 ? next : previous))
            }
        }
        if #available(macOS 26, *), !opaque {
            controls.glassEffect(.regular,in:Capsule())
        } else {
            controls.background(.quaternary,in:Capsule())
        }
    }
}


// Only re-position labels and bars on resize. Computing the underlying series
// and formatting their dates belongs to the chart data update.
private struct BarColumn: Layout {
    let fraction: Double

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        proposal.replacingUnspecifiedDimensions()
    }
    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let label = subviews.count - 1
        guard label >= 1 else { return }
        let base = bounds.maxY - 26
        let height = max(3,(bounds.height - 26 - (label == 1 ? 4 : 26)) * fraction)
        subviews[label].place(at:CGPoint(x:bounds.midX,y:bounds.maxY),anchor:.bottom,
                              proposal:.init(width:bounds.width,height:18))
        subviews[label-1].place(at:CGPoint(x:bounds.midX,y:base),anchor:.bottom,
                                proposal:.init(width:bounds.width,height:height))
        if label == 2 {
            subviews[0].place(at:CGPoint(x:bounds.midX,y:base-height-8),anchor:.bottom,
                              proposal:.init(width:bounds.width,height:18))
        }
    }
}

// Keep the dates stable across swipes. Only visible pages build calendar grids.
private struct CalendarPages: RandomAccessCollection {
    let unit: Calendar.Component
    let calendar: Calendar
    let first: Date
    let startIndex = 0
    let endIndex: Int

    init(unit: Calendar.Component, calendar: Calendar, today: Date) {
        self.unit = unit
        self.calendar = calendar
        let epoch = Date(timeIntervalSince1970:0)
        first = calendar.dateInterval(of:unit,for:epoch)?.start ?? epoch
        endIndex = (calendar.dateComponents([unit],from:first,to:today).value(for:unit) ?? 0) + 1
    }

    subscript(index: Int) -> Date {
        calendar.date(byAdding:unit,value:index,to:first) ?? first
    }
}

// One native scroll view owns the gesture, deceleration and snap. Do not feed
// intermediate scroll positions back into the picker during the gesture.
private struct PageStrip<Items: RandomAccessCollection, Content: View>: View where Items.Element: Hashable {
    let items: Items
    @Binding var selection: Items.Element
    @ViewBuilder let content: (Items.Element) -> Content
    @State private var position: Items.Element?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    init(items: Items, selection: Binding<Items.Element>, @ViewBuilder content: @escaping (Items.Element) -> Content) {
        self.items = items
        self._selection = selection
        self._position = State(initialValue:selection.wrappedValue)
        self.content = content
    }

    var body: some View {
        ScrollView(.horizontal) {
            LazyHStack(spacing:0) {
                ForEach(items,id:\.self) { item in
                    content(item)
                        .containerRelativeFrame(.horizontal)
                        .frame(maxHeight:.infinity,alignment:.top)
                        .clipped()
                }
            }.scrollTargetLayout()
        }
        .scrollIndicators(.hidden)
        .scrollTargetBehavior(.viewAligned(limitBehavior:.alwaysByOne))
        .scrollPosition(id:$position,anchor:.leading)
        .onScrollPhaseChange { _, phase in
            if phase == .idle, let position, position != selection { selection = position }
        }
        .onChange(of:selection) { _, target in
            guard target != position else { return }
            withAnimation(reduceMotion ? nil : .smooth(duration:0.28)) { position = target }
        }
    }
}
