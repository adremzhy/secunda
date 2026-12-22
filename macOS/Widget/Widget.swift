import WidgetKit
import SwiftUI
import Darwin

struct Entry: TimelineEntry {
    let date: Date
    let snapshot: Snapshot
}

struct Provider: TimelineProvider {
    func placeholder(in context: Context) -> Entry { Entry(date:Date(),snapshot:.empty) }
    func getSnapshot(in context: Context, completion: @escaping (Entry) -> Void) {
        completion(Entry(date:Date(),snapshot:Self.load() ?? .empty))
    }
    static func load() -> Snapshot? {
        guard let user = getpwuid(getuid()) else { return nil }
        let url = URL(fileURLWithPath:String(cString:user.pointee.pw_dir)).appendingPathComponent("Library/Application Support/CodeTime/Widget/display.json")
        guard let data = try? Data(contentsOf:url), let snapshot = try? JSONDecoder().decode(Snapshot.self,from:data) else { return nil }
        return snapshot
    }
    func getTimeline(in context: Context, completion: @escaping (Timeline<Entry>) -> Void) {
        let now = Date()
        let midnight = Clock.shift(Calendar.current.startOfDay(for:now),by:1)
        let snapshot = Self.load() ?? .empty
        var entries = [Entry(date:now,snapshot:snapshot)]
        if snapshot.running {
            for n in 1...12 {
                let t = now.addingTimeInterval(Double(n)*300)
                if t < midnight { entries.append(Entry(date:t,snapshot:snapshot)) }
            }
        }
        entries.append(Entry(date:midnight,snapshot:snapshot))
        completion(Timeline(entries:entries,policy:.after(snapshot.running ? min(midnight,now.addingTimeInterval(3600)) : midnight)))
    }
}

struct WidgetFace: View {
    @Environment(\.colorScheme) var scheme
    @Environment(\.widgetFamily) var family
    let entry: Entry
    var body: some View {
        Group {
            if family == .systemSmall { SmallFace(snapshot:entry.snapshot,now:entry.date) }
            else if family == .systemExtraLarge { ExtraLargeFace(snapshot:entry.snapshot,now:entry.date) }
            else if family == .systemLarge { LargeFace(snapshot:entry.snapshot,now:entry.date) }
            else { Face(snapshot:entry.snapshot,now:entry.date) }
        }
            .containerBackground(for:.widget) { Palette(scheme,theme:entry.snapshot.theme ?? .system).surface }
            .widgetURL(URL(string:"codetime-local://show"))
    }
}

@main
struct CodeTimeWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind:"CodeTimeWidget",provider:Provider()) { WidgetFace(entry:$0) }
            .configurationDisplayName("CodeTime")
            .description("Таймер, график активности и последние сессии.")
            .supportedFamilies([.systemSmall,.systemMedium,.systemLarge,.systemExtraLarge])
            .contentMarginsDisabled()
    }
}
