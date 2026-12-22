import SwiftUI

struct ReportView: View {
    @ObservedObject var model: Model
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    @State private var period = ReportPeriod.all
    @State private var from = Clock.shift(Date(),by:-29)
    @State private var to = Date()
    @State private var filter = TagFilter.all
    @State private var byProject = false
    @State private var editing: Session?
    @State private var hover: String?
    private var lang: AppLanguage { model.language }
    private var p: Palette { Palette(scheme,theme:model.preferences.theme) }
    private var selectedTag: SessionTag? { model.tags.first { $0.id == filter.tagID } }
    private var accent: Color { selectedTag.map { Color(rgb:$0.rgb) } ?? p.accent }

    var body: some View {
        VStack(alignment:.leading,spacing:15) {
            HStack {
                Text(lang("Сводка")).font(.system(size:23,weight:.bold))
                Spacer()
                Button(lang("Готово")) { dismiss() }.keyboardShortcut(.defaultAction)
            }
            filters
            Divider()
            TimelineView(.periodic(from:Date(),by:model.live == nil ? 3600 : 60)) { context in
                let data = model.report(filter:filter,period:period,now:Date(),from:from,to:to)
                VStack(alignment:.leading,spacing:14) {
                    HStack(spacing:18) {
                        metric("Всего времени",lang.units(data.total))
                        Divider()
                        metric("Дней занятий",String(data.activeDays))
                        Divider()
                        metric("В среднем за день",data.activeDays > 0 ? lang.units(data.average) : "—",caption:"Только дни занятий")
                    }.frame(height:72)
                    Divider()
                    HStack {
                        Picker(lang("График"),selection:Binding(get:{ byProject },set:{ value in
                            hover = nil
                            if value { filter = .all }
                            byProject = value
                        })) {
                            Text(lang("По дням")).tag(false)
                            Text(lang("По проектам")).tag(true)
                        }.labelsHidden().pickerStyle(.segmented).frame(width:220)
                        Spacer()
                        if let hover {
                            Text(hover).lineLimit(1).fontWeight(.medium)
                        } else if byProject {
                            Text(lang("По основному тегу")).foregroundStyle(p.sub)
                        } else if let first = data.days.first, let last = data.days.last {
                            Text(lang.date(first.id,"d MMM yy")+" – "+lang.date(last.id,"d MMM yy")).foregroundStyle(p.sub)
                        }
                    }
                    if data.rows.isEmpty {
                        Text(lang("Нет сессий за этот период")).foregroundStyle(p.sub)
                            .frame(maxWidth:.infinity,maxHeight:.infinity)
                    } else {
                        chart(data).frame(height:145)
                        Divider()
                        HStack {
                            Text(byProject ? lang("Проекты") : lang("Сессии")).font(.title3.bold())
                            Spacer()
                            if case .project = filter {
                                Button(lang("Все проекты")) { filter = .all; byProject = true }.buttonStyle(.link)
                            } else if !byProject {
                                Text(String(data.rows.count)).foregroundStyle(p.sub)
                            }
                        }
                        if byProject {
                            ScrollView {
                                LazyVStack(spacing:0) {
                                    ForEach(data.projects) { project in projectRow(project,total:data.total) }
                                }
                            }
                        } else {
                            SessionList(model:model,rows:data.rows,accent:selectedTag == nil ? nil : accent) { editing = $0 }.id(filter)
                        }
                    }
                }
            }
        }
        .padding(24).frame(width:680,height:630,alignment:.top)
        .background(p.surface).foregroundStyle(p.ink).tint(p.accent)
        .environment(\.locale,lang.locale)
        .onAppear { model.showingReport = true }
        .onDisappear { model.showingReport = false; model.clearReport() }
        .sheet(item:$editing) { session in EditView(model:model,row:session) }
        .onChange(of:model.reportRequest,initial:true) { _, tag in
            if let tag { filter = .project(tag.id.isEmpty ? nil : tag.id); period = .week; byProject = false }
        }
        .onChange(of:period) { hover = nil }
        .onChange(of:filter) { hover = nil }
    }

    private var filters: some View {
        VStack(spacing:10) {
            HStack(spacing:18) {
                VStack(alignment:.leading,spacing:5) {
                    Text(lang("Тег")).fontWeight(.medium)
                    HStack(spacing:6) {
                        if selectedTag != nil { Circle().fill(accent).frame(width:11,height:11) }
                        Picker(lang("Тег"),selection:Binding(get:{ filter },set:{ value in
                            filter = value
                            byProject = false
                        })) {
                            Text(lang("Все теги")).tag(TagFilter.all)
                            Text(lang("Без тега")).tag(TagFilter.project(nil))
                            if case .project(.some) = filter, let tag = selectedTag {
                                Text(lang("Проект")+" · "+tag.name).tag(filter)
                            }
                            Divider()
                            ForEach(model.tags) { tag in Text(tag.name).tag(TagFilter.tag(tag.id)) }
                        }.labelsHidden()
                    }
                }
                VStack(alignment:.leading,spacing:5) {
                    Text(lang("Период")).fontWeight(.medium)
                    Picker(lang("Период"),selection:$period) {
                        ForEach(ReportPeriod.allCases,id:\.self) { item in Text(lang(item.rawValue)).tag(item) }
                    }.labelsHidden()
                }
            }.controlSize(.large)
            if period == .custom {
                HStack {
                    DatePicker(lang("С"),selection:$from,in:...to,displayedComponents:.date)
                    Spacer()
                    DatePicker(lang("По"),selection:$to,in:from...max(Date(),from),displayedComponents:.date)
                }
            }
        }
    }

    private func metric(_ key: String, _ value: String, caption: String? = nil) -> some View {
        VStack(alignment:.leading,spacing:3) {
            Text(lang(key)).foregroundStyle(p.sub)
            Text(value).font(.system(size:24,weight:.bold)).lineLimit(1).minimumScaleFactor(0.65)
            Text(caption.map { lang($0) } ?? " ").font(.caption).foregroundStyle(p.sub)
        }.frame(maxWidth:.infinity,alignment:.leading)
    }

    private func drillDown(_ project: ProjectTotal) {
        filter = .project(project.id)
        byProject = false
        hover = nil
    }

    private func chart(_ data: Report) -> some View {
        let count = byProject ? data.projects.count : data.days.count
        let peak = max(1,byProject ? data.projects.first?.seconds ?? 0 : data.days.map(\.seconds).max() ?? 0)
        return GeometryReader { geo in
            let width = max(byProject ? 90 : 48,geo.size.width/CGFloat(max(1,count)))
            ZStack(alignment:.bottomLeading) {
                VStack(spacing:0) {
                    ForEach(0..<4,id:\.self) { i in
                        if i > 0 { Spacer() }
                        Rectangle().fill(p.line).frame(height:1)
                    }
                }.frame(height:93).padding(.bottom,26)
                ScrollView(.horizontal) {
                    LazyHStack(spacing:0) {
                        if byProject {
                            ForEach(data.projects) { project in
                                let name = project.tag?.name ?? lang("Без тега")
                                let color = project.tag.map { Color(rgb:$0.rgb) } ?? p.inactive
                                Button { drillDown(project) } label: {
                                    bar(name,detail:name,seconds:project.seconds,peak:peak,width:width,color:color)
                                }.buttonStyle(.plain)
                            }
                        } else {
                            ForEach(data.days) { day in
                                let label = lang.date(day.id,count <= 7 ? "EEE" : "d MMM").capitalized
                                bar(label,detail:lang.date(day.id,"d MMMM yyyy"),seconds:day.seconds,peak:peak,width:width,color:accent)
                            }
                        }
                    }
                }.defaultScrollAnchor(byProject ? .leading : .trailing)
                    .id(byProject)
            }
        }
    }

    private func bar(_ label: String, detail: String, seconds: Double, peak: Double, width: CGFloat, color: Color) -> some View {
        let description = detail+" · "+lang.units(seconds)
        return VStack(spacing:6) {
            Spacer(minLength:0)
            Text(Clock.duration(seconds)).font(.system(size:12,weight:.semibold).monospacedDigit())
            RoundedRectangle(cornerRadius:5).fill(seconds > 0 ? color : p.inactive)
                .frame(width:min(66,width*0.68),height:max(3,92*seconds/peak))
            Text(label).font(.system(size:12)).lineLimit(1).frame(height:20)
        }.frame(width:width,height:145).contentShape(Rectangle())
        .help(description).accessibilityLabel(description)
        .onHover { inside in
            if inside { hover = description }
            else if hover == description { hover = nil }
        }
    }

    @ViewBuilder private func projectRow(_ project: ProjectTotal, total: Double) -> some View {
        Button { drillDown(project) } label: {
            HStack(spacing:10) {
                Circle().fill(project.tag.map { Color(rgb:$0.rgb) } ?? p.inactive).frame(width:10,height:10)
                Text(project.tag?.name ?? lang("Без тега")).lineLimit(1)
                Spacer()
                Text(lang.units(project.seconds)).fontWeight(.medium)
                Text(String(format:"%.1f%%",100*project.seconds/total)).frame(width:60,alignment:.trailing).foregroundStyle(p.sub)
                Image(systemName:"chevron.right").foregroundStyle(p.sub)
            }.frame(height:36).contentShape(Rectangle())
        }.buttonStyle(.plain)
        Divider()
    }

}
