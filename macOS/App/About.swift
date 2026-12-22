import SwiftUI

enum PublicLinks {
    static let github = URL(string:"https://github.com/adremzhy")!
    // Replace with the direct profile address, https://www.linkedin.com/in/…
    static let linkedin = URL(string:"https://www.linkedin.com/search/results/people/?keywords=Aider%20Dremzhy")!
    static let telegram = URL(string:"https://t.me/buildtestdeploy")!
    static let repository = github.appendingPathComponent("CodeTime")
    static let release = URL(string:"https://api.github.com/repos/adremzhy/CodeTime/releases/latest")!
    static let version = Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String ?? "0"
    // Add the owner's verified, hosted checkout links here before accepting tips.
    static let support: [String:URL] = [:]
}

struct SupportView: View {
    let language: AppLanguage
    var body: some View {
        if !PublicLinks.support.isEmpty {
            DisclosureGroup(language("Поддержать проект")) {
                HStack {
                    ForEach(["$1","$2","$5","Своя сумма"],id:\.self) { amount in
                        if let url = PublicLinks.support[amount], url.scheme == "https" {
                            Link(language(amount),destination:url).buttonStyle(.bordered)
                        }
                    }
                }
            }
        }
    }
}

struct UpdateCheck: View {
    let language: AppLanguage
    @AppStorage("hasPublicRelease") private var hasRelease = false
    @State private var checking = false
    @State private var status = ""
    @State private var newer = ""
    @State private var notes = ""
    private struct Release: Decodable { let tag_name: String; let body: String? }
    var body: some View {
        VStack(alignment:.leading,spacing:6) {
            Button(language(checking ? "Проверяю…" : "Проверить обновления")) {
                checking = true
                Task { await check() }
            }.disabled(checking)
            if !status.isEmpty { Text(language(status)).font(.callout).foregroundStyle(.secondary) }
            if !newer.isEmpty {
                Link("CodeTime "+newer,destination:PublicLinks.repository.appendingPathComponent("releases/latest"))
                ScrollView { Text(verbatim:notes).textSelection(.enabled) }.frame(maxHeight:90)
            }
        }
    }
    private func check() async {
        defer { checking = false }
        newer = ""
        status = ""
        do {
            let request = URLRequest(url:PublicLinks.release,cachePolicy:.reloadIgnoringLocalCacheData,timeoutInterval:12)
            let (data,response) = try await URLSession.shared.data(for:request)
            let code = (response as? HTTPURLResponse)?.statusCode
            if code == 404 { hasRelease = false; status = "Публичных релизов пока нет"; return }
            guard code == 200 else { throw URLError(.badServerResponse) }
            let release = try JSONDecoder().decode(Release.self,from:data)
            hasRelease = true
            if Clock.newer(release.tag_name,than:PublicLinks.version) {
                status = "Доступно обновление"
                newer = release.tag_name
                notes = String((release.body ?? "").prefix(5000))
            } else { status = "Установлена последняя версия" }
        } catch { status = "Не удалось проверить обновления" }
    }
}

struct AboutView: View {
    @ObservedObject var model: Model
    @AppStorage("hasPublicRelease") private var hasRelease = false
    @Environment(\.dismiss) var dismiss
    @Environment(\.colorScheme) var scheme
    private var lang:AppLanguage { model.language }
    var body: some View {
        let p = Palette(scheme,theme:model.preferences.theme)
        VStack(spacing:12) {
            HStack {
                Text(lang("О разработчике")).font(.title2.bold())
                Spacer()
                Button(lang("Готово")) { dismiss() }.keyboardShortcut(.defaultAction)
            }
            Image(nsImage:NSApp.applicationIconImage).resizable().frame(width:66,height:66)
            Text("CodeTime").font(.title.bold())
            Text(lang("Версия")+" "+PublicLinks.version).foregroundStyle(.secondary)
            VStack(spacing:12) {
                HStack { Label(lang("Разработчик"),systemImage:"person"); Spacer(); Text("Aider Dremzhy") }
                Divider()
                contact("GitHub","chevron.left.forwardslash.chevron.right","@adremzhy",PublicLinks.github)
                contact("LinkedIn","person.crop.rectangle","Aider Dremzhy",PublicLinks.linkedin)
                contact("Telegram","paperplane","@buildtestdeploy",PublicLinks.telegram)
                Divider()
                contact(lang("Сообщить об ошибке"),"ladybug",hasRelease ? "GitHub" : "Telegram",
                        hasRelease ? PublicLinks.repository.appendingPathComponent("issues/new/choose") : PublicLinks.telegram)
                if hasRelease { contact(lang("Проект на GitHub"),"folder","CodeTime",PublicLinks.repository) }
            }.padding(16).background(.quaternary.opacity(0.55),in:RoundedRectangle(cornerRadius:14))
            UpdateCheck(language:lang)
            SupportView(language:lang)
        }.padding(22).frame(width:450).background(p.surface).tint(p.accent)
    }

    private func contact(_ title:String,_ icon:String,_ handle:String,_ url:URL) -> some View {
        Link(destination:url) {
            HStack { Label(title,systemImage:icon); Spacer(); Text(handle); Image(systemName:"arrow.up.right").font(.caption) }
        }
    }
}
