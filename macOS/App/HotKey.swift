import AppKit
import Carbon.HIToolbox
import SwiftUI

// Carbon still provides the only system-wide shortcut that needs no accessibility permission.
@MainActor
final class GlobalHotKey {
    private var reference: EventHotKeyRef?
    private var handler: EventHandlerRef?
    private var current: HotKey?
    private let action: () -> Void

    init(action: @escaping () -> Void) { self.action = action }

    // Returns false when another app already owns the combination.
    func set(_ key: HotKey?) -> Bool {
        guard key != current else { return true }
        if let reference { UnregisterEventHotKey(reference) }
        reference = nil
        current = key
        guard let key else { return true }
        if handler == nil {
            var type = EventTypeSpec(eventClass:OSType(kEventClassKeyboard),eventKind:UInt32(kEventHotKeyPressed))
            InstallEventHandler(GetApplicationEventTarget(),{ _, _, context in
                guard let context else { return OSStatus(eventNotHandledErr) }
                let owner = Unmanaged<GlobalHotKey>.fromOpaque(context).takeUnretainedValue()
                MainActor.assumeIsolated { owner.action() }
                return noErr
            },1,&type,Unmanaged.passUnretained(self).toOpaque(),&handler)
        }
        var modifiers = 0
        if key.flags.contains(.command) { modifiers |= cmdKey }
        if key.flags.contains(.option) { modifiers |= optionKey }
        if key.flags.contains(.control) { modifiers |= controlKey }
        if key.flags.contains(.shift) { modifiers |= shiftKey }
        let id = EventHotKeyID(signature:0x43545431,id:1)
        return RegisterEventHotKey(key.code,UInt32(modifiers),id,GetApplicationEventTarget(),0,&reference) == noErr
    }
}

// Click, then press the new combination. Escape keeps the old one.
struct HotKeyField: View {
    let language: AppLanguage
    @Binding var value: HotKey
    @State private var monitor: Any?

    var body: some View {
        Button { monitor == nil ? listen() : stop() } label: {
            Text(monitor == nil ? value.label : language("Нажми сочетание…")).monospacedDigit().frame(minWidth:110)
        }
        .accessibilityLabel(language("Сочетание клавиш"))
        .accessibilityValue(value.label)
        .onDisappear(perform:stop)
    }

    private func listen() {
        monitor = NSEvent.addLocalMonitorForEvents(matching:.keyDown) { event in
            let flags = event.modifierFlags.intersection([.control,.option,.shift,.command])
            if event.keyCode == 53 { stop(); return nil }
            // Shift or Option alone would swallow ordinary typing in every app.
            guard flags.contains(.command) || flags.contains(.control),
                  let key = Self.name(event) else { NSSound.beep(); return nil }
            value = HotKey(code:UInt32(event.keyCode),modifiers:flags.rawValue,key:key)
            stop()
            return nil
        }
    }

    private func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
    }

    private static func name(_ event: NSEvent) -> String? {
        let special: [UInt16:String] = [49:"Space",36:"↩",48:"⇥",123:"←",124:"→",125:"↓",126:"↑"]
        if let name = special[event.keyCode] { return name }
        guard let text = event.charactersIgnoringModifiers?.uppercased(), text.count == 1,
              let scalar = text.unicodeScalars.first, scalar.value > 32, !(0xF700...0xF8FF).contains(scalar.value) else { return nil }
        return text
    }
}
