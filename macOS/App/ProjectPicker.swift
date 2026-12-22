import SwiftUI

struct ProjectPicker: View {
    @ObservedObject var model: Model
    @Environment(\.dismiss) var dismiss
    @Environment(\.colorScheme) var scheme
    @State private var query = ""
    @State private var selection = ""
    @State private var changing = false
    @State private var creating = false
    @State private var rgb = 0x00aa98
    private var lang:AppLanguage { model.language }
    private var p:Palette { Palette(scheme,theme:model.preferences.theme) }
    private var name:String { query.trimmingCharacters(in:.whitespacesAndNewlines) }
    private var duplicate:Bool { model.tags.contains { $0.key == name.lowercased() } }
    private var choices:[SessionTag] {
        let last = model.lastProject
        return ([last].compactMap { $0 } + model.tags.filter { $0.id != last?.id })
            .filter { name.isEmpty || $0.name.localizedCaseInsensitiveContains(name) }
    }
    var body: some View {
        VStack(alignment:.leading,spacing:14) {
            Text(lang(model.live == nil ? "Начать сессию" : "Назначить проект")).font(.title.bold())
            TextField(lang(creating ? "Название тега" : "Найти проект"),text:$query).textFieldStyle(.roundedBorder).controlSize(.large)
            if creating {
                HStack {
                    ForEach([0xef5150,0xff9200,0xf5c100,0x55bc38,0x00aa98,0x368aff,0x9154ec,0xf158a4],id:\.self) { color in
                        Button { rgb = color } label: {
                            Circle().fill(Color(rgb:color)).frame(width:24,height:24).overlay {
                                if rgb == color { Image(systemName:"checkmark").foregroundStyle(.white) }
                            }
                        }.buttonStyle(.plain)
                    }
                }
                if duplicate { Text(lang("Такой тег уже есть")).foregroundStyle(.red) }
                Spacer()
            } else {
                ScrollView {
                    LazyVStack(spacing:3) {
                        ForEach(choices) { tag in option(tag) }
                        option(nil)
                    }
                }
            }
            Button { creating.toggle() } label: {
                Label(lang(creating ? "Отмена" : "Новый проект"),systemImage:creating ? "chevron.left" : "plus")
            }.buttonStyle(.link)
            Divider()
            HStack {
                Spacer()
                Button(lang("Отмена")) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(lang(model.live == nil ? "Старт" : "Применить")) {
                    let tag = creating ? SessionTag(name:name,rgb:rgb) : model.tags.first { $0.id == selection }
                    model.pick(tag,creating:creating)
                }.keyboardShortcut(.defaultAction).disabled(creating && (duplicate || name.isEmpty))
            }
        }.padding(24).frame(width:410,height:414).tint(p.accent).background(p.surface)
        .onChange(of:model.live?.id) { _, value in if changing && value == nil { dismiss() } }
        .onAppear { changing = model.live != nil; selection = (model.live?.project ?? model.lastProject)?.id ?? "" }
        .onChange(of:query) { selection = choices.first?.id ?? "" }
    }

    private func option(_ tag:SessionTag?) -> some View {
        let chosen = (tag?.id ?? "") == selection
        return Button { selection = tag?.id ?? "" } label: {
            HStack {
                Circle().fill(tag.map { Color(rgb:$0.rgb) } ?? p.inactive).frame(width:12,height:12)
                Text(tag?.name ?? lang("Без проекта")).lineLimit(1)
                Spacer()
                if tag != nil && tag == model.lastProject { Text(lang("Последний")).foregroundStyle(p.sub).font(.caption) }
                if chosen { Image(systemName:"checkmark").foregroundStyle(p.accent) }
            }.padding(11).background(chosen ? p.accent.opacity(0.16) : .clear,in:RoundedRectangle(cornerRadius:10))
            .contentShape(Rectangle())
        }.buttonStyle(.plain)
    }
}
