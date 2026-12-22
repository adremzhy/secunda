import Foundation
import UserNotifications

// One reminder after an automatic pause, delivered when activity resumes.
@MainActor
final class Notifier: NSObject, UNUserNotificationCenterDelegate {
    enum Answer { case resume, count, open }
    private let center = UNUserNotificationCenter.current()
    private let answer: (Answer) -> Void
    private var asked = false
    private var shown = false

    init(answer: @escaping (Answer) -> Void) {
        self.answer = answer
        super.init()
        center.delegate = self
    }

    // Ask while someone is at the Mac, not at the moment of the first pause.
    func prepare() {
        guard !asked else { return }
        asked = true
        center.requestAuthorization(options:[.alert,.sound]) { _, _ in }
    }

    func paused(_ session: Session, language: AppLanguage) {
        guard let end = session.end else { return }
        center.setNotificationCategories([UNNotificationCategory(identifier:"pause",actions:[
            UNNotificationAction(identifier:"resume",title:language("Продолжить")),
            UNNotificationAction(identifier:"count",title:language("Засчитать простой"))
        ],intentIdentifiers:[])])
        let content = UNMutableNotificationContent()
        content.title = language("Таймер на паузе")
        content.body = language("Пауза началась в")+" "+language.date(end,"HH:mm")+". "+language("Продолжить или засчитать это время?")
        content.categoryIdentifier = "pause"
        content.sound = .default
        center.add(UNNotificationRequest(identifier:"pause",content:content,trigger:nil))
        shown = true
    }

    func clear() {
        guard shown else { return }
        shown = false
        center.removeDeliveredNotifications(withIdentifiers:["pause"])
    }

    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse) async {
        let id = response.actionIdentifier
        await MainActor.run {
            switch id {
            case "resume": answer(.resume)
            case "count": answer(.count)
            case UNNotificationDefaultActionIdentifier: answer(.open)
            default: break
            }
        }
    }

    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter,
                                            willPresent notification: UNNotification) async -> UNNotificationPresentationOptions {
        [.banner,.sound]
    }
}
