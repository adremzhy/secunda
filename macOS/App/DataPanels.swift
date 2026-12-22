import AppKit
import UniformTypeIdentifiers

// File dialogs for the data section of Settings.
extension Model {
    func chooseTransfer() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "CodeTime-"+Clock.date(Date(),"yyyyMMdd-HHmmss")+".sqlite"
        if panel.runModal() == .OK, let url = panel.url {
            do { try transfer(to:url) } catch { warning = error.localizedDescription }
        }
    }

    func chooseFolder() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.prompt = language("Выбрать")
        if panel.runModal() == .OK, let url = panel.url {
            preferences.folder = url.appendingPathComponent("CodeTime Backups").path
        }
    }

    func chooseRestore() {
        let panel = NSOpenPanel()
        panel.prompt = language("Восстановить")
        panel.directoryURL = URL(fileURLWithPath:preferences.folder,isDirectory:true)
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let count = try Store(url,readOnly:true).count()
            let alert = NSAlert()
            alert.messageText = language("Заменить текущую историю?")
            alert.informativeText = language == .ru
                ? "Сессий в копии — \(count). Старая база сохранится в папке приложения."
                : language == .es ? "Sesiones en la copia: \(count). Se guardará la base actual en la carpeta de la aplicación."
                : "This backup contains \(count) \(count == 1 ? "session" : "sessions"). The current database will be saved in the app’s data folder."
            alert.addButton(withTitle:language("Отмена"))
            alert.addButton(withTitle:language("Восстановить"))
            if alert.runModal() == .alertSecondButtonReturn { try restore(url) }
        } catch { warning = error.localizedDescription }
    }

    func export(json: Bool) {
        let panel = NSSavePanel()
        panel.prompt = language("Сохранить")
        panel.nameFieldStringValue = json ? "CodeTime.json" : "CodeTime.csv"
        panel.allowedContentTypes = [json ? .json : .commaSeparatedText]
        if panel.runModal() == .OK, let url = panel.url {
            do { try Archive.export(sessions,json:json).write(to:url,options:.atomic) }
            catch { warning = error.localizedDescription }
        }
    }
}
