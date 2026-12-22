import SwiftUI

struct SessionList: View {
    @ObservedObject var model: Model
    let rows: [ReportRow]
    var day: Date? = nil
    var accent: Color? = nil
    var edit: (Session) -> Void
    @Environment(\.colorScheme) var scheme
    @State private var selection = RowSelection()
    @State private var selecting = false
    @State private var editing = false
    @State private var deleting = false
    @State private var projectsOnly = false
    private var lang: AppLanguage { model.language }
    private var p: Palette { Palette(scheme,theme:model.preferences.theme) }
    private var available: [String] { rows.filter { $0.session.end != nil }.map(\.id) }
    private var ids: Set<String> { selection.ids.isEmpty ? [] : selection.ids.intersection(available) }
    private var duration: Double {
        let selected = ids
        return rows.reduce(0) { sum, row in
            guard selected.contains(row.id), let end = row.session.end else { return sum }
            return sum + end.timeIntervalSince(row.session.start)
        }
    }
    private func finish() { selecting = false; selection = RowSelection() }
    private func choose(_ id:String) {
        if !ids.contains(id) { selection = RowSelection(); selection.ids = [id] }
        selecting = true
    }
    private func all() {
        selection.ids = Set(available)
        selecting = true
    }
    private func click(_ s:Session) {
        guard s.end != nil else { return }
        let flags = NSApp.currentEvent?.modifierFlags ?? []
        let shift = flags.contains(.shift), command = flags.contains(.command)
        if selecting || shift || command {
            selecting = true
            selection.select(s.id,in:available,range:shift,additive:command)
        } else { edit(s) }
    }

    var body: some View {
        VStack(spacing:4) {
            ScrollView {
                LazyVStack(spacing:0) {
                    ForEach(rows) { row in
                        let s = row.session
                        let checked = selection.ids.contains(row.id)
                        Button { click(s) } label: {
                            HStack(spacing:8) {
                                if selecting {
                                    Image(systemName:checked ? "checkmark.square.fill" : "square")
                                        .foregroundStyle(checked ? p.accent : p.sub)
                                }
                                item(row)
                            }.font(.system(size:day == nil ? 13 : 14,weight:.medium))
                            .lineLimit(1)
                            .padding(.horizontal,selecting ? 6 : 0)
                            .frame(height:day == nil ? 36 : 51)
                            .background(checked ? p.accent.opacity(0.15) : .clear,in:RoundedRectangle(cornerRadius:8))
                            .contentShape(Rectangle())
                        }.buttonStyle(.plain).disabled(s.end == nil)
                        .help(s.end == nil ? lang("Сначала останови таймер") : s.title ?? lang("Изменить сессию"))
                        .contextMenu {
                            if s.end != nil {
                                Button(lang("Продолжить")) { model.resume(s) }.disabled(!model.canContinue)
                                Button(lang("Изменить сессию")) { edit(s) }
                                Button(lang("Назначить проект")) { choose(s.id); projectsOnly = true; editing = true }
                                Divider()
                                Button(lang(checked ? "Снять выделение" : "Выбрать")) {
                                    selecting = true
                                    selection.select(s.id,in:available,range:false,additive:true)
                                }
                                Button(lang("Выбрать несколько…")) { choose(s.id) }
                                Button(lang("Выделить всё")) { all() }
                                if checked && ids.count > 1 {
                                    Button(lang("Изменить выбранные")) { projectsOnly = false; editing = true }
                                }
                                Divider()
                                Button(lang(checked && ids.count > 1 ? "Удалить выбранные" : "Удалить"),role:.destructive) {
                                    choose(s.id); deleting = true
                                }
                            }
                        }
                        Rectangle().fill(p.line).frame(height:1)
                    }
                }
            }
            if selecting {
                HStack {
                    Text(lang("Выбрано")+" \(ids.count)").fontWeight(.semibold)
                    Text(lang.units(duration)).foregroundStyle(p.accent)
                    Spacer()
                    Button(lang("Готово")) { finish() }.buttonStyle(.link)
                }
                HStack {
                    Button(role:.destructive) { deleting = true } label: {
                        Label(lang("Удалить"),systemImage:"trash").foregroundStyle(.red)
                    }
                    Spacer()
                    Button(lang("Изменить")) { projectsOnly = false; editing = true }.buttonStyle(.borderedProminent)
                }.disabled(ids.isEmpty)
            }
        }
        .onReceive(NotificationCenter.default.publisher(for:.init("CodeTimeSelectAll"))) { _ in
            if !available.isEmpty && (day == nil) == model.showingReport { all() }
        }
        .confirmationDialog(lang("Удалить выбранные сессии?")+" (\(ids.count))",isPresented:$deleting,titleVisibility:.visible) {
            Button(lang("Удалить"),role:.destructive) { model.delete(ids); finish() }
            Button(lang("Отмена"),role:.cancel) {}
        } message: { Text(lang("Удаляется вся сессия, включая время за пределами выбранного периода. Отмена — ⌘Z.")) }
        .sheet(isPresented:$editing) {
            BatchEditor(model:model,ids:ids,seconds:duration,projectsOnly:projectsOnly,done:finish)
        }
        .onChange(of:available) { _, visible in
            selection.ids.formIntersection(visible)
            if visible.isEmpty { finish() }
        }
    }

    @ViewBuilder private func item(_ row:ReportRow) -> some View {
        let s = row.session
        let color = accent ?? s.project.map { Color(rgb:$0.rgb) } ?? p.inactive
        let title = s.title ?? s.project?.name ?? ""
        let active = s.end == nil && day == model.today
        let end = row.start.addingTimeInterval(row.seconds)
        let interval = lang.date(row.start,"HH:mm")+" – "+(active ? lang("сейчас") : day.map { Clock.shift($0,by:1) == end } == true ? "24:00" : lang.date(end,"HH:mm"))
        if day == nil {
            Circle().fill(color).frame(width:9,height:9)
            Text(lang.date(row.start,"d MMM yy")).frame(width:86,alignment:.leading).foregroundStyle(p.sub)
            Text(title.isEmpty ? interval : title)
            Spacer()
        } else if selecting {
            VStack(alignment:.leading,spacing:3) {
                Text(interval).monospacedDigit()
                HStack(spacing:4) {
                    Circle().fill(color).frame(width:7,height:7)
                    Text(title.isEmpty ? lang("Без тега") : title).font(.caption).foregroundStyle(p.sub)
                }
            }
            Spacer()
        } else {
            Circle().fill(active ? p.accent : color).frame(width:8,height:8)
            Text(interval).monospacedDigit().fixedSize()
            Text(title).frame(maxWidth:.infinity,alignment:.leading)
        }
        if active {
            ElapsedText(seconds:row.seconds,at:end,running:true).monospacedDigit().foregroundStyle(p.accent)
        } else {
            Text(lang.units(row.seconds)).foregroundStyle(p.sub).fixedSize()
        }
        if day == nil { Image(systemName:"chevron.right").foregroundStyle(p.sub) }
    }
}

private struct BatchEditor: View {
    @ObservedObject var model: Model
    let ids:Set<String>
    let seconds:Double
    let projectsOnly:Bool
    let done:()->Void
    @State private var catalog:[SessionTag] = []
    @State private var selected:[SessionTag]?
    @State private var draft:SessionTag?
    @State private var project = ""
    @State private var patch = SessionPatch()
    @State private var message = ""
    @Environment(\.dismiss) var dismiss
    @Environment(\.colorScheme) var scheme
    private var lang: AppLanguage { model.language }
    private var incomplete: Bool {
        draft != nil || (patch.tagAction != .keep && selected?.isEmpty != false)
            || ([.replace,.append].contains(patch.titleAction) && patch.title.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty)
            || ([.replace,.append].contains(patch.notesAction) && patch.notes.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty)
    }

    var body: some View {
        VStack(alignment:.leading,spacing:12) {
            Text(lang("Изменить сессии")).font(.title.bold())
            Text(lang("Выбрано")+" \(ids.count) · "+lang.units(seconds)).foregroundStyle(.secondary)
            ScrollView {
                VStack(alignment:.leading,spacing:14) {
                    Picker(lang("Основной проект"),selection:$project) {
                        Text(lang("Не менять")).tag("")
                        Text(lang("Убрать основной")).tag("remove")
                        ForEach(catalog) { t in Text(t.name).tag(t.id) }
                    }
                    Text(lang("Первый оставшийся тег становится основным. Выбранный проект имеет приоритет.")).font(.caption).foregroundStyle(.secondary)
                    if !projectsOnly {
                        Divider()
                        Picker(lang("Теги"),selection:$patch.tagAction) {
                            ForEach(SessionPatch.Tags.allCases,id:\.self) { op in Text(lang(op.rawValue)).tag(op) }
                        }.disabled(draft != nil)
                        if patch.tagAction != .keep {
                            TagEditor(language:lang,catalog:$catalog,selected:$selected,draft:$draft,batch:true)
                        }
                        Divider()
                        field("Название",$patch.titleAction,$patch.title)
                        field("Заметки",$patch.notesAction,$patch.notes)
                    }
                    Label(lang("Время сессий сохранится"),systemImage:"info.circle").foregroundStyle(.secondary)
                }.padding(6)
            }
            if !message.isEmpty { Text(lang(message)).foregroundStyle(.orange) }
            HStack {
                Spacer()
                Button(lang("Отмена")) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(lang("Применить")) {
                    patch.tags = selected ?? []
                    patch.project = catalog.first { $0.id == project }
                    patch.clearProject = project == "remove"
                    do {
                        try model.apply(patch,ids:ids,catalog:catalog)
                        dismiss(); done()
                    } catch { message = error.localizedDescription }
                }.keyboardShortcut(.defaultAction).disabled(incomplete)
            }
        }.onAppear { catalog = model.tags }
        .padding(22).frame(width:540,height:projectsOnly ? 240 : patch.tagAction == .keep && patch.notesAction == .keep && patch.titleAction == .keep ? 390 : 530)
        .background(Palette(scheme,theme:model.preferences.theme).surface)
    }

    @ViewBuilder func field(_ label:String,_ action:Binding<SessionPatch.Field>,_ text:Binding<String>) -> some View {
        Picker(lang(label),selection:action) {
            ForEach(SessionPatch.Field.allCases,id:\.self) { op in Text(lang(op.rawValue)).tag(op) }
        }
        if [.replace,.append].contains(action.wrappedValue) {
            TextField(lang(label),text:text,axis:.vertical).lineLimit(1...(label == "Название" ? 1 : 5))
        }
    }
}
