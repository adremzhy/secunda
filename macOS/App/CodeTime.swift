import AppKit
import SwiftUI
import Carbon.HIToolbox

struct Desktop: View {
    @ObservedObject var model: Model
    @Environment(\.colorScheme) var scheme
    var body: some View {
        TimelineView(.periodic(from:Date(),by:model.live == nil ? 3600 : 60)) { context in
            Face(snapshot:model.snapshot,now:max(model.today,Date()),action:{ play in
                if play { model.start() } else { model.stop() }
            })
        }
        .background(Palette(scheme,theme:model.preferences.theme).surface)
        .clipShape(RoundedRectangle(cornerRadius:23,style:.continuous))
        .overlay(RoundedRectangle(cornerRadius:23,style:.continuous).strokeBorder(.white.opacity(0.23)))
        .frame(width:404,height:188)
    }
}

final class DesktopHost: NSHostingView<Desktop> {
    override var mouseDownCanMoveWindow: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) {
        let pt = convert(event.locationInWindow,from:nil)
        let y = isFlipped ? pt.y : bounds.height - pt.y
        if pt.x >= 196 && y >= 28 && y < 72 {
            super.mouseDown(with:event)
        } else if event.clickCount == 2 {
            (NSApp.delegate as? AppDelegate)?.show()
        } else {
            window?.performDrag(with:event)
        }
    }
}

@main @MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate, NSMenuDelegate {
    static func main() {
        let app = NSApplication.shared
        let delegate = AppDelegate()
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }

    private let model = Model()
    private var window: NSWindow!
    private var desktop: NSPanel!
    private var status: NSStatusItem?
    private var midnight: Timer?
    private var poweringOff: Date?
    private lazy var hotKey = GlobalHotKey { [weak self] in self?.toggle() }
    private lazy var notifier = Notifier { [weak self] answer in
        guard let self else { return }
        switch answer {
        case .resume: self.model.resume()
        case .count: self.model.countPause()
        case .open: self.show()
        }
    }
    private var widgetLaunch = CommandLine.arguments.contains("--widget-command")

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        rebuildMenu()

        window = NSWindow(contentRect:NSRect(x:0,y:0,width:832,height:610),styleMask:[.titled,.closable,.miniaturizable,.fullSizeContentView,.resizable],backing:.buffered,defer:false)
        window.title = "CodeTime"
        window.titleVisibility = .hidden
        window.titlebarAppearsTransparent = true
        window.titlebarSeparatorStyle = .none
        window.isOpaque = false
        window.backgroundColor = .clear
        window.isMovableByWindowBackground = true
        window.isReleasedWhenClosed = false
        let host = NSHostingView(rootView:Dashboard(model:model))
        host.safeAreaRegions = []
        window.contentView = host
        window.minSize = NSSize(width:832,height:610)
        window.center()
        window.setFrameAutosaveName("CodeTimeWindow")
        window.delegate = self
        desktop = NSPanel(contentRect:NSRect(x:0,y:0,width:404,height:188),styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
        desktop.isFloatingPanel = false
        desktop.level = NSWindow.Level(rawValue:Int(CGWindowLevelForKey(.desktopIconWindow))+1)
        desktop.collectionBehavior = [.canJoinAllSpaces,.stationary,.ignoresCycle]
        desktop.hidesOnDeactivate = false
        desktop.canHide = false
        desktop.backgroundColor = .clear
        desktop.isOpaque = false
        desktop.hasShadow = true
        desktop.isMovableByWindowBackground = true
        if let frame = NSScreen.main?.visibleFrame {
            desktop.setFrameTopLeftPoint(NSPoint(x:frame.minX+24,y:frame.maxY-24))
        }
        desktop.setFrameAutosaveName("CodeTimePanel")
        let center = NSWorkspace.shared.notificationCenter
        center.addObserver(self,selector:#selector(sleep),name:NSWorkspace.willSleepNotification,object:nil)
        center.addObserver(self,selector:#selector(awakened),name:NSWorkspace.didWakeNotification,object:nil)
        for name in [NSNotification.Name.NSCalendarDayChanged,.NSSystemTimeZoneDidChange,.NSSystemClockDidChange] {
            NotificationCenter.default.addObserver(self,selector:#selector(receivedClockChange),name:name,object:nil)
        }
        model.refreshStatus = { [weak self] in self?.updateStatus() }
        model.changed = { [weak self] in self?.sync() }
        model.reveal = { [weak self] in self?.show() }
        model.returned = { [weak self] session in
            guard let self else { return }
            self.notifier.paused(session,language:self.model.language)
        }
        center.addObserver(self,selector:#selector(powerOff),name:NSWorkspace.willPowerOffNotification,object:nil)
        let system = DistributedNotificationCenter.default()
        system.addObserver(self,selector:#selector(locked),name:.init("com.apple.screenIsLocked"),object:nil)
        system.addObserver(self,selector:#selector(unlocked),name:.init("com.apple.screenIsUnlocked"),object:nil)
        NSEvent.addLocalMonitorForEvents(matching:.keyDown) { [weak self] event in
            guard let self, event.modifierFlags.intersection(.deviceIndependentFlagsMask).subtracting([.capsLock,.numericPad]) == .command,
                  !(NSApp.keyWindow?.firstResponder is NSTextView) else { return event }
            if self.model.managingTags {
                guard event.charactersIgnoringModifiers == "z", self.model.canUndoTag else { return event }
                self.model.undo()
                return nil
            }
            guard NSApp.keyWindow === self.window || NSApp.keyWindow?.sheetParent === self.window else { return event }
            if event.charactersIgnoringModifiers == "z", self.model.canUndo,
               NSApp.keyWindow === self.window || self.model.showingReport {
                self.model.undo()
                return nil
            }
            if event.charactersIgnoringModifiers == "a", NSApp.keyWindow === self.window || self.model.showingReport {
                NotificationCenter.default.post(name:.init("CodeTimeSelectAll"),object:nil)
                return nil
            }
            return event
        }
        model.launch()
        sync()
        midnightTimer()
        let login = NSAppleEventManager.shared().currentAppleEvent?.paramDescriptor(forKeyword:AEKeyword(keyAEPropData))?.enumCodeValue == OSType(keyAELaunchedAsLogInItem)
        if login && !widgetLaunch { model.automatic(.login) }
        if model.choosing || model.about || model.reportRequest != nil || (!widgetLaunch && !login) || model.recovery != nil || model.warning != nil { show() }
    }

    private var menuLanguage: AppLanguage?
    private func rebuildMenu() {
        let lang = model.language
        guard menuLanguage != lang else { return }
        menuLanguage = lang
        let menu = NSMenu()
        let main = NSMenu()
        main.addItem(withTitle:lang("Настройки…"),action:#selector(settings),keyEquivalent:",")
        main.addItem(.separator())
        main.addItem(withTitle:lang("Скрыть CodeTime"),action:#selector(NSApplication.hide(_:)),keyEquivalent:"h")
        main.addItem(withTitle:lang("Завершить CodeTime"),action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q")
        menu.addItem(withTitle:"",action:nil,keyEquivalent:"").submenu = main
        let edit = NSMenu(title:lang("Правка"))
        edit.addItem(withTitle:lang("Отменить"),action:#selector(undo(_:)),keyEquivalent:"z")
        edit.addItem(withTitle:lang("Вырезать"),action:#selector(NSText.cut(_:)),keyEquivalent:"x")
        edit.addItem(withTitle:lang("Копировать"),action:#selector(NSText.copy(_:)),keyEquivalent:"c")
        edit.addItem(withTitle:lang("Вставить"),action:#selector(NSText.paste(_:)),keyEquivalent:"v")
        edit.addItem(withTitle:lang("Выделить всё"),action:#selector(NSText.selectAll(_:)),keyEquivalent:"a")
        menu.addItem(withTitle:"",action:nil,keyEquivalent:"").submenu = edit
        let win = NSMenu(title:lang("Окно"))
        win.addItem(withTitle:lang("Открыть CodeTime"),action:#selector(show),keyEquivalent:"0")
        win.addItem(withTitle:lang("Закрыть окно"),action:#selector(NSWindow.performClose(_:)),keyEquivalent:"w")
        menu.addItem(withTitle:"",action:nil,keyEquivalent:"").submenu = win
        NSApp.mainMenu = menu
    }

    private func midnightTimer() {
        midnight?.invalidate()
        let next = Clock.shift(Calendar.current.startOfDay(for:Date()),by:1)
        midnight = Timer.scheduledTimer(withTimeInterval:max(1,next.timeIntervalSinceNow+0.1),repeats:false) { [weak self] _ in
            MainActor.assumeIsolated { self?.wake() }
        }
    }

    @objc func undo(_ sender: Any?) { if !model.managingTags || model.canUndoTag { model.undo() } }

    @objc nonisolated func unlocked() {
        Task { @MainActor [weak self] in
            self?.model.locked = false
            self?.model.automatic(.unlock)
        }
    }

    @objc nonisolated func locked() {
        Task { @MainActor [weak self] in
            self?.model.locked = true
            self?.model.check(locking:true)
        }
    }

    @objc func powerOff() { poweringOff = Date() }

    @objc nonisolated func awakened() {
        Task { @MainActor [weak self] in
            self?.wake()
            self?.model.automatic(.wake)
        }
    }

    @objc func sleep() { model.check(sleeping:true) }
    // Calendar day changes can arrive on a background notification queue.
    @objc nonisolated func receivedClockChange() {
        Task { @MainActor [weak self] in self?.wake() }
    }

    private func wake() { model.refreshDay(); model.check(); midnightTimer() }
    // Quitting ends the session, and ⌘Q is easy to press instead of ⌘W.
    // Never hold up a logout, restart or shutdown.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        let reason = AEKeyword(kAEQuitReason)
        let event = NSAppleEventManager.shared().currentAppleEvent
        let system = event?.attributeDescriptor(forKeyword:reason) != nil || event?.paramDescriptor(forKeyword:reason) != nil
        guard model.live != nil, !system, poweringOff.map({ Date().timeIntervalSince($0) > 120 }) ?? true else { return .terminateNow }
        let lang = model.language
        let alert = NSAlert()
        alert.messageText = lang("Таймер идёт. Завершить CodeTime?")
        alert.informativeText = lang("При выходе сессия остановится. Можно закрыть окно, и время продолжит считаться.")
        alert.addButton(withTitle:lang("Закрыть окно"))
        alert.addButton(withTitle:lang("Остановить и выйти"))
        NSApp.activate(ignoringOtherApps:true)
        if alert.runModal() == .alertSecondButtonReturn { return .terminateNow }
        if window.attachedSheet == nil { window.orderOut(nil) }
        return .terminateCancel
    }

    func applicationWillTerminate(_ notification: Notification) {
        model.check()
        model.stop(reason:"quit")
        model.flush()
    }

    func handleTimer(start: Bool) {
        widgetLaunch = true
        if start { model.start() } else { model.stop() }
        if model.recovery != nil || model.warning != nil { show() }
    }
    func application(_ application: NSApplication,open urls:[URL]) {
        for url in urls where url.scheme == "codetime-local" {
            switch url.host {
            case "start": handleTimer(start:true)
            case "stop": handleTimer(start:false)
            case "about": model.about = true; show()
            case "choose": if model.recovery == nil { model.choosing = true }; show()
            case "untagged": model.reportRequest = SessionTag(id:"",name:"",rgb:0); show()
            case "project":
                if let tag = model.tags.first(where:{ $0.id == url.lastPathComponent }) { model.reportRequest = tag }
                show()
            default: if window != nil { show() }
            }
        }
    }
    func applicationShouldHandleReopen(_ sender: NSApplication,hasVisibleWindows flag:Bool) -> Bool { show(); return false }
    @objc func show() {
        NSApp.activate(ignoringOtherApps:true)
        window?.makeKeyAndOrderFront(nil)
    }
    @objc func settings() {
        show()
        NotificationCenter.default.post(name:.init("CodeTimeSettings"),object:nil)
    }
    @objc func toggle() {
        if model.live != nil { model.stop() } else { model.start() }
        if model.recovery != nil || model.warning != nil { show() }
    }
    @objc func countPause() { model.countPause() }
    func menuNeedsUpdate(_ menu:NSMenu) {
        let lang = model.language
        menu.removeAllItems()
        menu.addItem(withTitle:model.live == nil ? lang("Старт") : lang("Стоп"),action:#selector(toggle),keyEquivalent:"").target = self
        if model.pausedSession() != nil {
            menu.addItem(withTitle:lang("Засчитать простой"),action:#selector(countPause),keyEquivalent:"").target = self
        }
        menu.addItem(withTitle:lang("Открыть CodeTime"),action:#selector(show),keyEquivalent:"").target = self
        menu.addItem(withTitle:lang("Настройки…"),action:#selector(settings),keyEquivalent:"").target = self
        menu.addItem(.separator())
        menu.addItem(withTitle:lang("Завершить CodeTime"),action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q")
    }

    private func updateStatus() {
        guard let button = status?.button else { return }
        let text = Clock.duration(model.todaySeconds(at:Date()))
        let title = (model.live == nil ? "Ⅱ " : "▶ ") + (text.count == 4 ? "0"+text : text)
        if button.title != title { button.title = title }
    }

    private func sync() {
        guard window != nil else { return }
        rebuildMenu()
        if !hotKey.set(model.preferences.hotKeyEnabled ? model.preferences.hotKey : nil) {
            // Leave the current update before publishing a new value.
            Task { model.warning = "Сочетание клавиш уже занято другой программой. Выбери другое в настройках." }
        }
        if model.live != nil {
            notifier.clear()
            if model.preferences.notify { notifier.prepare() }
        }
        let appearance: NSAppearance? = switch model.preferences.theme.colorScheme {
        case .light: NSAppearance(named:.aqua)
        case .dark: NSAppearance(named:.darkAqua)
        default: nil
        }
        window.appearance = appearance
        desktop.appearance = appearance
        if model.preferences.desktop {
            if desktop.contentView as? DesktopHost == nil { desktop.contentView = DesktopHost(rootView:Desktop(model:model)) }
            if !desktop.isVisible { desktop.orderFrontRegardless() }
        } else if desktop.isVisible {
            desktop.orderOut(nil)
            desktop.contentView = nil
        }
        if model.preferences.menu {
            if status == nil {
                let item = NSStatusBar.system.statusItem(withLength:NSStatusItem.variableLength)
                let menu = NSMenu()
                menu.delegate = self
                item.menu = menu
                status = item
            }
            status?.button?.font = .monospacedDigitSystemFont(ofSize:13,weight:.medium)
            updateStatus()
            status?.button?.toolTip = model.language("CodeTime · сегодня")
        } else if let item = status {
            NSStatusBar.system.removeStatusItem(item)
            status = nil
        }
    }
}
