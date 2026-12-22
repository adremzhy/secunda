import SwiftUI

extension SessionTag {
    static let colors = [0xef5150,0xff9200,0xf5c100,0x55bc38,0x00aa98,0x368aff,0x9154ec,0xf158a4]
    static func blank(after count: Int) -> SessionTag { SessionTag(name:"",rgb:colors[count % colors.count]) }
}

struct TagColors: View {
    let language: AppLanguage
    @Binding var rgb: Int

    var body: some View {
        HStack(spacing:10) {
            ForEach(SessionTag.colors,id:\.self) { color in
                Button { rgb = color } label: {
                    Circle().fill(Color(rgb:color)).frame(width:21,height:21)
                        .overlay {
                            if rgb == color {
                                Image(systemName:"checkmark").font(.caption.bold()).foregroundStyle(.white)
                                Circle().stroke(Color(rgb:color),lineWidth:1.5).padding(-3)
                            }
                        }
                }.buttonStyle(.plain).accessibilityLabel(String(format:"#%06X",color))
            }
            ColorPicker(language("Свой цвет"),selection:Binding(get:{ Color(rgb:rgb) },set:{ color in
                guard let c = NSColor(color).usingColorSpace(.sRGB) else { return }
                func byte(_ component: CGFloat) -> Int { Int((min(1,max(0,component))*255).rounded()) }
                rgb = byte(c.redComponent)<<16 | byte(c.greenComponent)<<8 | byte(c.blueComponent)
            }),supportsOpacity:false).labelsHidden()
        }
    }
}

struct TagForm: View {
    let language: AppLanguage
    @Binding var tag: SessionTag
    let catalog: [SessionTag]
    let cancel: () -> Void
    let save: (SessionTag) -> Void

    var body: some View {
        let existing = catalog.contains { $0.id == tag.id }
        let duplicate = catalog.contains { $0.id != tag.id && $0.key == tag.key }
        VStack(alignment:.leading,spacing:8) {
            HStack {
                Text(language(existing ? "Изменить тег во всех сессиях" : "Новый тег")).bold()
                if duplicate { Text(language("Такой тег уже есть")).foregroundStyle(.red) }
                Spacer()
                Button(action:cancel) { Image(systemName:"xmark.circle.fill") }.buttonStyle(.plain)
                    .help(language("Отмена"))
            }
            TextField(language("Название тега"),text:$tag.name).textFieldStyle(.roundedBorder)
            HStack {
                TagColors(language:language,rgb:$tag.rgb)
                Spacer()
                Button(language(existing ? "Применить" : "Создать")) {
                    var updated = tag
                    updated.name = tag.name.trimmingCharacters(in:.whitespacesAndNewlines)
                    save(updated)
                }.disabled(tag.key.isEmpty || duplicate)
            }
        }.padding(12).background(.quaternary.opacity(0.5),in:RoundedRectangle(cornerRadius:12))
    }
}

struct TagEditor: View {
    @ObservedObject var model: Model
    @Binding var catalog: [SessionTag]
    @Binding var selected: [SessionTag]?
    @Binding var draft: SessionTag?
    var batch = false
    @State private var managing = false
    private var language: AppLanguage { model.language }
    private var chosen: [SessionTag] { selected ?? [] }
    private var remaining: [SessionTag] { catalog.filter { tag in !chosen.contains(where:{ $0.id == tag.id }) } }

    var body: some View {
        VStack(alignment:.leading,spacing:7) {
            HStack {
                Text(language("Теги"))
                Spacer()
                if !batch && !chosen.isEmpty {
                    Label(language("Основной проект"),systemImage:"star.fill").font(.caption).foregroundStyle(.secondary)
                }
            }
            HStack(spacing:8) {
                if !chosen.isEmpty {
                    ScrollView(.horizontal,showsIndicators:false) {
                        HStack(spacing:6) {
                            ForEach(chosen) { tag in chip(tag) }
                        }.padding(.vertical,2)
                    }.fixedSize(horizontal:false,vertical:true)
                }
                if catalog.isEmpty {
                    Button { newTag() } label: { Label(language("Добавить тег"),systemImage:"plus") }
                        .buttonStyle(.link).disabled(draft != nil)
                } else {
                    Menu {
                        ForEach(remaining) { tag in
                            Button { selected = chosen + [tag] } label: {
                                Label { Text(tag.name) } icon: { Circle().fill(Color(rgb:tag.rgb)).frame(width:10,height:10) }
                            }
                        }
                        if !remaining.isEmpty { Divider() }
                        Button(language("Новый тег")) { newTag() }
                        Button(language("Управление тегами…")) { managing = true }
                    } label: { Label(language("Добавить тег"),systemImage:"plus") }
                        .menuStyle(.borderlessButton).fixedSize().disabled(draft != nil)
                }
            }
            if let tag = draft {
                // AppKit can read a field once more while the form is disappearing.
                TagForm(language:language,tag:Binding(get:{ draft ?? tag },set:{ value in
                    if draft?.id == tag.id { draft = value }
                }),catalog:catalog,cancel:{ draft = nil },save:apply)
            }
        }
        .sheet(isPresented:$managing) { TagManager(model:model) }
        .onChange(of:model.tags) { old, new in
            catalog = catalog.merging(from:old,to:new,adding:true)
            let rest = chosen.merging(from:old,to:new,adding:false)
            selected = rest.isEmpty ? nil : rest
        }
    }

    private func apply(_ updated: SessionTag) {
        if let existing = catalog.firstIndex(where:{ $0.id == updated.id }) {
            catalog[existing] = updated
            selected = chosen.map { $0.id == updated.id ? updated : $0 }
        } else {
            catalog.append(updated)
            selected = chosen + [updated]
        }
        draft = nil
    }

    private func newTag() {
        draft = .blank(after:catalog.count)
    }

    private func chip(_ tag: SessionTag) -> some View {
        let color = Color(rgb:tag.rgb)
        let primary = chosen.first?.id == tag.id
        return HStack(spacing:5) {
            if !batch { Button {
                selected = [tag] + chosen.filter { $0.id != tag.id }
            } label: {
                Image(systemName:primary ? "star.fill" : "star").foregroundStyle(color)
            }.help(language(primary ? "Основной проект" : "Сделать основным")) }
            Button { draft = tag } label: { Text(tag.name).lineLimit(1).fontWeight(.medium) }
                .help(language("Изменить тег")).disabled(draft != nil || batch)
            Button {
                let rest = chosen.filter { $0.id != tag.id }
                selected = rest.isEmpty ? nil : rest
            } label: { Image(systemName:"xmark").font(.caption) }.help(language("Убрать тег"))
        }.buttonStyle(.plain).padding(.horizontal,10).padding(.vertical,6)
            .background(color.opacity(0.17),in:Capsule())
    }
}

// Every tag in one place. Changes apply at once, and ⌘Z takes them back.
struct TagManager: View {
    @ObservedObject var model: Model
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    @State private var draft: SessionTag?
    @State private var deleting: SessionTag?
    @State private var usage: [String:Usage] = [:]
    @State private var message = ""
    private struct Usage { var count = 0; var seconds = 0.0 }
    private var lang: AppLanguage { model.language }
    private var p: Palette { Palette(scheme,theme:model.preferences.theme) }

    var body: some View {
        VStack(alignment:.leading,spacing:14) {
            HStack {
                Text(lang("Теги")).font(.title2.bold())
                Spacer()
                Button(lang("Готово")) { dismiss() }.keyboardShortcut(.defaultAction).disabled(draft != nil)
            }
            if model.tags.isEmpty && draft == nil {
                VStack(spacing:10) {
                    Image(systemName:"tag").font(.system(size:25))
                    Text(lang("Тегов пока нет"))
                }.foregroundStyle(p.sub).frame(maxWidth:.infinity,maxHeight:.infinity)
            } else {
                ScrollView {
                    LazyVStack(spacing:0) {
                        ForEach(model.tags) { tag in
                            if draft?.id == tag.id { form.padding(.vertical,8) } else { row(tag) }
                            Divider()
                        }
                    }
                }
            }
            if let draft, !model.tags.contains(where:{ $0.id == draft.id }) { form }
            if !message.isEmpty { Text(lang(message)).foregroundStyle(.orange) }
            HStack {
                Button { draft = .blank(after:model.tags.count) } label: { Label(lang("Новый тег"),systemImage:"plus") }
                    .disabled(draft != nil)
                Spacer()
                if model.canUndoTag { Button(lang("Отменить")) { model.undo() }.help("⌘Z") }
            }
        }
        .padding(22).frame(width:480,height:440)
        .background(p.surface).foregroundStyle(p.ink).tint(p.accent)
        .environment(\.locale,lang.locale)
        .onAppear { model.managingTags = true }
        .onDisappear { model.managingTags = false }
        .onReceive(model.$sessions) { rows in
            usage = rows.reduce(into:[:]) { result, row in
                let seconds = (row.end ?? row.checkpoint).timeIntervalSince(row.start)
                for tag in row.tags ?? [] {
                    result[tag.id,default:Usage()].count += 1
                    result[tag.id,default:Usage()].seconds += seconds
                }
            }
        }
        .confirmationDialog(lang("Удалить тег?")+" "+(deleting?.name ?? ""),
                            isPresented:Binding(get:{ deleting != nil },set:{ if !$0 { deleting = nil } }),
                            titleVisibility:.visible,presenting:deleting) { tag in
            Button(lang("Удалить"),role:.destructive) { model.deleteTag(tag) }
            Button(lang("Отмена"),role:.cancel) {}
        } message: { tag in
            Text(lang("Сессий с этим тегом:")+" \(usage[tag.id]?.count ?? 0). "+lang("Сессии и их время останутся. Отмена — ⌘Z."))
        }
    }

    @ViewBuilder private var form: some View {
        if let current = draft {
            TagForm(language:lang,tag:Binding(get:{ draft ?? current },set:{ value in
                if draft?.id == current.id { draft = value }
            }),catalog:model.tags,cancel:{ draft = nil; message = "" }) { tag in
                do { try model.saveTag(tag); draft = nil; message = "" }
                catch { message = error.localizedDescription }
            }
        }
    }

    private func row(_ tag: SessionTag) -> some View {
        let used = usage[tag.id] ?? Usage()
        return HStack(spacing:10) {
            Circle().fill(Color(rgb:tag.rgb)).frame(width:12,height:12)
            Text(tag.name).fontWeight(.medium).lineLimit(1)
            Spacer()
            Text(used.count == 0 ? lang("Не используется") : lang("Сессий:")+" \(used.count) · "+lang.units(used.seconds))
                .foregroundStyle(p.sub).font(.callout)
            Button { draft = tag } label: { Image(systemName:"pencil").frame(width:24,height:24).contentShape(Rectangle()) }
                .help(lang("Изменить тег")).accessibilityLabel(lang("Изменить тег")+" "+tag.name)
            Button {
                if used.count == 0 { model.deleteTag(tag) } else { deleting = tag }
            } label: { Image(systemName:"trash").foregroundStyle(.red).frame(width:24,height:24).contentShape(Rectangle()) }
                .help(lang("Удалить тег")).accessibilityLabel(lang("Удалить тег")+" "+tag.name)
        }.buttonStyle(.plain).disabled(draft != nil).frame(height:42)
    }
}
