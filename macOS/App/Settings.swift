import SwiftUI

struct PreferencesView: View {
    @ObservedObject var model: Model
    @Environment(\.colorScheme) var scheme
    @Environment(\.dismiss) var dismiss
    @State private var presentingAbout = false
    @State private var managingTags = false
    @State private var resettingSessions = false
    @State private var resettingSettings = false
    var body: some View {
        VStack {
            HStack {
                Text(model.language("Настройки")).font(.title2.bold())
                Spacer()
                Button(model.language("Готово")) { dismiss() }.keyboardShortcut(.defaultAction)
            }.padding(.horizontal,22).padding(.top,18)
            Form {
                Section(model.language("Основные")) {
                    Picker(model.language("Язык"),selection:$model.language) {
                        Text(verbatim:"Русский").tag(AppLanguage.ru)
                        Text(verbatim:"English").tag(AppLanguage.en)
                        Text(verbatim:"Español").tag(AppLanguage.es)
                    }
                    Picker(model.language("Оформление"),selection:$model.preferences.theme) {
                        Text(model.language("Как в системе")).tag(AppTheme.system)
                        Text(model.language("Светлое")).tag(AppTheme.light)
                        Text(model.language("Оливковое")).tag(AppTheme.olive)
                        Text(model.language("Тёмное")).tag(AppTheme.dark)
                    }
                    Toggle(model.language("Запускать при входе в macOS"),isOn:Binding(get:{ model.login },set:{ model.loginChange($0) }))
                    Toggle(model.language("Показывать таймер в строке меню"),isOn:$model.preferences.menu)
                    Toggle(model.language("Дополнительная панель на рабочем столе"),isOn:$model.preferences.desktop)
                        .help(model.language("Отдельная панель CodeTime. Системный виджет добавляется из галереи macOS."))
                    Toggle(model.language("Показывать серию дней"),isOn:$model.preferences.streak)
                    Toggle(model.language("Старт и стоп с клавиатуры в любой программе"),isOn:$model.preferences.hotKeyEnabled)
                    if model.preferences.hotKeyEnabled {
                        LabeledContent(model.language("Сочетание клавиш")) {
                            HotKeyField(language:model.language,value:$model.preferences.hotKey)
                        }
                    }
                }
                Section(model.language("Таймер")) {
                    Picker(model.language("При старте"),selection:$model.preferences.options.mode) {
                        Text(model.language("Спрашивать каждый раз")).tag(StartMode.ask)
                        Text(model.language("Последний проект")).tag(StartMode.last)
                        Text(model.language("Без проекта")).tag(StartMode.none)
                    }
                    Toggle(model.language("Цель на день"),isOn:$model.preferences.options.goal)
                    if model.preferences.options.goal {
                        Stepper(model.language.units(Double(model.preferences.options.minutes*60)),value:$model.preferences.options.minutes,in:5...1440,step:5)
                    }
                    Toggle(model.language("Показывать проекты на большом виджете"),isOn:$model.preferences.options.showProjects)
                }
                Section(model.language("Теги")) {
                    LabeledContent(model.language("Тегов:")+" \(model.tags.count)") {
                        Button(model.language("Управление тегами…")) { managingTags = true }
                    }
                }
                Section(model.language("Автоматический запуск таймера")) {
                    Toggle(model.language("При входе в macOS"),isOn:Binding(get:{ model.preferences.options.onLogin && model.login },set:{ value in
                        if value && !model.login { model.loginChange(true) }
                        model.preferences.options.onLogin = value && model.login
                    }))
                    Toggle(model.language("После пробуждения"),isOn:$model.preferences.options.onWake)
                    Toggle(model.language("После разблокировки"),isOn:$model.preferences.options.onUnlock)
                    Picker(model.language("Проект для автозапуска"),selection:$model.preferences.options.automaticProject) {
                        Text(model.language("Последний проект")).tag("last")
                        Text(model.language("Без проекта")).tag("none")
                        ForEach(model.tags) { tag in Text(tag.name).tag(tag.id) }
                    }
                }
                Section(model.language("Защита от забытого таймера")) {
                    Toggle(model.language("Вычитать простой и ставить на паузу"),isOn:$model.preferences.idle)
                    Stepper(model.language == .ru ? "Без действий в течение \(model.preferences.minutes) мин" : model.language == .es ? "Tras \(model.preferences.minutes) min sin actividad" : "After \(model.preferences.minutes) min of inactivity",value:$model.preferences.minutes,in:1...120)
                        .disabled(!model.preferences.idle)
                    Toggle(model.language("Пауза при переходе Mac в сон"),isOn:$model.preferences.sleep)
                    Toggle(model.language("Пауза при блокировке экрана"),isOn:$model.preferences.lock)
                    Toggle(model.language("Напоминать о паузе, когда я вернусь"),isOn:$model.preferences.notify)
                }
                Section(model.language("Данные и резервные копии")) {
                    Text(model.database.path).font(.caption).textSelection(.enabled)
                    HStack {
                        Button(model.language("Показать базу")) { NSWorkspace.shared.activateFileViewerSelecting([model.database]) }
                        Spacer()
                        Button(model.language("Экспорт CSV")) { model.export(json:false) }
                        Button(model.language("Экспорт JSON")) { model.export(json:true) }
                    }
                    Button(model.language("Сохранить историю для переноса…")) { model.chooseTransfer() }
                        .disabled(model.live != nil || model.recovery != nil)
                    Text(model.language("Останови таймер и сохрани файл SQLite. На другом компьютере выбери «Восстановить…».")).font(.caption)
                    Toggle(model.language("Автоматические копии"),isOn:$model.preferences.backup)
                    Text(model.preferences.folder).font(.caption).textSelection(.enabled)
                    HStack {
                        Button(model.language("Выбрать папку…")) { model.chooseFolder() }
                        Button(model.language("Открыть папку")) {
                            do {
                                try FileManager.default.createDirectory(atPath:model.preferences.folder,withIntermediateDirectories:true)
                                NSWorkspace.shared.open(URL(fileURLWithPath:model.preferences.folder))
                            } catch { model.warning = error.localizedDescription }
                        }
                    }
                    HStack {
                        Button(model.language("Создать копию")) { model.backup(manual:true) }.disabled(model.recovery != nil)
                        Button(model.language("Восстановить…")) { model.chooseRestore() }.disabled(model.live != nil)
                    }
                    Text(model.backupStatus).foregroundStyle(.secondary).textSelection(.enabled)
                    Text(model.language("После сессии обновляется Latest.sqlite. Хранятся до 30 дневных и 12 месячных копий. У каждого Mac своя папка. Если история резко уменьшилась, прежняя копия остаётся в файле Kept. Для защиты от поломки диска выбери iCloud Drive или внешний диск.")).font(.caption).foregroundStyle(.secondary)
                }
                Section(model.language("Сброс")) {
                    LabeledContent(model.language("Вся история сессий")) {
                        Button(role:.destructive) { resettingSessions = true } label: {
                            Text(model.language("Удалить все сессии…")).foregroundStyle(.red)
                        }.disabled(model.sessions.isEmpty && model.tags.isEmpty)
                    }
                    LabeledContent(model.language("Настройки приложения")) {
                        Button(role:.destructive) { resettingSettings = true } label: {
                            Text(model.language("Сбросить настройки…")).foregroundStyle(.red)
                        }
                    }
                }
                Section {
                    Button { presentingAbout = true } label: { Label(model.language("О разработчике"),systemImage:"info.circle") }
                    UpdateCheck(language:model.language)
                    SupportView(language:model.language)
                }
                if let message = model.warning { Text(model.language(message)).foregroundStyle(.orange) }
            }.formStyle(.grouped)
            .scrollContentBackground(.hidden)
        }.frame(width:540,height:610)
        .sheet(isPresented:$presentingAbout) { AboutView(model:model) }
        .sheet(isPresented:$managingTags) { TagManager(model:model) }
        .confirmationDialog(model.language("Удалить все сессии?")+" (\(model.sessions.count))",isPresented:$resettingSessions,titleVisibility:.visible) {
            Button(model.language("Удалить сессии"),role:.destructive) { model.resetSessions(tags:false) }
            if !model.tags.isEmpty {
                Button(model.language("Удалить сессии и теги"),role:.destructive) { model.resetSessions(tags:true) }
            }
            Button(model.language("Отмена"),role:.cancel) {}
        } message: { Text(model.language("Таймер остановится. Сначала сохранится копия BeforeReset, её можно вернуть через «Восстановить…». Отменить через ⌘Z нельзя.")) }
        .confirmationDialog(model.language("Сбросить настройки?"),isPresented:$resettingSettings,titleVisibility:.visible) {
            Button(model.language("Сбросить настройки"),role:.destructive) { model.resetSettings() }
            Button(model.language("Отмена"),role:.cancel) {}
        } message: { Text(model.language("Язык, оформление, таймер, сочетание клавиш и папка копий станут как при первом запуске, запуск при входе включится. Сессии, теги и готовые копии останутся.")) }
        .background(Palette(scheme,theme:model.preferences.theme).surface)
        .tint(Palette(scheme,theme:model.preferences.theme).accent)
        .environment(\.locale,model.language.locale)
    }
}

struct EditView: View {
    @ObservedObject var model: Model
    @State private var row: Session
    @State private var catalog: [SessionTag]
    @State private var draft: SessionTag?

    init(model: Model, row: Session) {
        self.model = model
        _row = State(initialValue:row)
        _catalog = State(initialValue:model.tags)
    }
    @Environment(\.colorScheme) var scheme
    @State private var message = ""
    @State private var confirm = false
    @Environment(\.dismiss) var dismiss
    var body: some View {
        VStack(alignment:.leading,spacing:18) {
            Text(model.language("Сессия")).font(.title2.bold())
            HStack(spacing:18) {
                dateField("Начало",value:$row.start)
                dateField("Конец",value:Binding(get:{ row.end ?? row.start },set:{ row.end = $0 }))
            }
            VStack(alignment:.leading,spacing:6) {
                Text(model.language("Название"))
                TextField("",text:Binding(get:{ row.title ?? "" },set:{ row.title = $0 }))
                    .textFieldStyle(.roundedBorder)
                    .accessibilityLabel(model.language("Название"))
            }
            TagEditor(model:model,catalog:$catalog,selected:$row.tags,draft:$draft)
            VStack(alignment:.leading,spacing:6) {
                Text(model.language("Заметки"))
                TextEditor(text:Binding(get:{ row.notes ?? "" },set:{ row.notes = $0 }))
                    .font(.body).scrollContentBackground(.hidden)
                    .padding(6).frame(height:draft == nil ? 150 : 90)
                    .background(.background.opacity(0.55),in:RoundedRectangle(cornerRadius:7))
                    .overlay(RoundedRectangle(cornerRadius:7).stroke(.secondary.opacity(0.35)))
                    .accessibilityLabel(model.language("Заметки"))
            }
            if !message.isEmpty { Text(model.language(message)).foregroundStyle(.orange) }
            HStack {
                if model.sessions.contains(where:{$0.id == row.id}) {
                    Button(role:.destructive) { confirm = true } label: { Text(model.language("Удалить")).foregroundStyle(.red) }
                        .confirmationDialog(model.language("Удалить сессию?"),isPresented:$confirm) {
                            Button(model.language("Удалить"),role:.destructive) { model.remove(row.id); dismiss() }
                            Button(model.language("Отмена"),role:.cancel) {}
                        }
                }
                Spacer()
                Button(model.language("Отмена")) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(model.language("Сохранить")) {
                    do { try model.saveEdit(row,catalog:catalog); dismiss() }
                    catch { message = error.localizedDescription }
                }.keyboardShortcut(.defaultAction).disabled(draft != nil)
            }
        }.padding(24).frame(width:560)
            .background(Palette(scheme,theme:model.preferences.theme).surface)
            .tint(Palette(scheme,theme:model.preferences.theme).accent)
            .environment(\.locale,model.language.locale)
    }

    private func dateField(_ label: String, value: Binding<Date>) -> some View {
        VStack(alignment:.leading,spacing:6) {
            Text(model.language(label))
            DatePicker(model.language(label),selection:value,displayedComponents:[.date,.hourAndMinute])
                .labelsHidden()
        }.frame(maxWidth:.infinity,alignment:.leading)
    }
}

struct QuickGoal: View {
    let lang: AppLanguage
    @State var minutes: Int
    let save: (Int) -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment:.leading,spacing:14) {
            HStack {
                Text(lang("Цель на день")).font(.headline)
                Spacer()
                Stepper(value:$minutes,in:5...1440,step:5) {
                    Text(lang.units(Double(minutes * 60))).monospacedDigit().fontWeight(.semibold)
                }.fixedSize()
            }
            HStack(spacing:6) {
                ForEach([30,60,120,240],id:\.self) { value in
                    Button { minutes = value } label: {
                        Text(lang.units(Double(value * 60))).frame(maxWidth:.infinity)
                            .fontWeight(value == minutes ? .bold : .regular)
                    }.controlSize(.small)
                }
            }
            Slider(value:Binding(get:{ Double(minutes) },set:{ minutes = Int(($0 / 5).rounded()) * 5 }),in:5...1440)
                .accessibilityLabel(lang("Цель на день"))
                .accessibilityValue(lang.units(Double(minutes * 60)))
            HStack {
                Spacer()
                Button(lang("Отмена")) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(lang("Сохранить")) { save(minutes); dismiss() }.keyboardShortcut(.defaultAction)
            }
        }.padding(16).frame(width:290)
    }
}
