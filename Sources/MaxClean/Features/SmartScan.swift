import SwiftUI
import AppKit

// MARK: - Aqlli skanerlash: hamma modul bitta tugmada
//
// Skanerlash: keraksiz fayllar, eski dasturchi fayllari, Savat, snapshotlar, RAM,
// himoya, yangilanishlar va disk tahlili — parallel.
// Bajarish: tanlangan hamma narsa birdaniga; admin talab qiladiganlari bitta parol bilan.
// Natija: diskda HAQIQATAN qancha joy bo'shagani (oldin/keyin o'lchanadi).

@MainActor
final class SmartScanModel: ObservableObject {
    enum Phase: Equatable { case idle, scanning, results, running, done }

    @Published var phase: Phase = .idle
    @Published var progress: Double = 0
    @Published var step = ""

    // Natijalar
    @Published var trashEntries: [FileEntry] = []
    @Published var trashSize: Int64 = 0
    @Published var snapshots = 0
    @Published var purgeable: Int64 = 0
    @Published var threats = 0
    @Published var updates = 0
    @Published var unusedApps: [UnusedApp] = []
    @Published var largeCount = 0
    @Published var largeSize: Int64 = 0
    @Published var dupGroups = 0
    @Published var dupWasted: Int64 = 0

    // Nimalar bajariladi
    @Published var doJunk = true
    @Published var doBrowsers = true
    @Published var doDev = true
    @Published var doTrash = true
    @Published var doSnapshots = false   // snapshot — oxirgi "qutqaruv" nusxasi, shuning uchun o'zingiz yoqasiz
    @Published var doRAM = true
    /// Oçiq brauzerlarni yopib, keşini ham tozalaş (bitta galochka — «Brauzerlar» bo'limiga kirmasdan)
    @Published var doQuitBrowsers = false

    // Yakun
    @Published var freedReal: Int64 = 0
    @Published var notes: [String] = []

    private var m: AppModels { AppModels.shared }

    var junkSize: Int64 { m.junk.selectedSize }
    /// Dasturchi fayllari — "Ko'rib chiqish"da siz belgilagan ro'yxatning o'zi
    var devItems: [FileEntry] { m.dev.items.filter(\.selected) }
    var devSize: Int64 { devItems.reduce(0) { $0 + $1.size } }

    /// Taxminan qancha bo'shaydi (snapshotlar kirmaydi — ular aniq o'lchanmaydi)
    var browserSize: Int64 { m.browsers.safeCacheSize }

    /// Hozir oçiq brauzerlar (keşi o'tkazib yuboriladi)
    var runningBrowsers: [BrowserScan] {
        m.browsers.browsers.filter { m.browsers.running.contains($0.id) && $0.size(.cache) > 0 }
    }
    var runningBrowserSize: Int64 { runningBrowsers.reduce(0) { $0 + $1.size(.cache) } }

    var estimate: Int64 {
        (doJunk ? junkSize : 0) + (doBrowsers ? browserSize + (doQuitBrowsers ? runningBrowserSize : 0) : 0) + (doDev ? devSize : 0) + (doTrash ? trashSize : 0)
    }

    /// Avtomatik tozalanadigan hech narsa topilmadi (snapshot va RAM — ixtiyoriy, hisobga kirmaydi)
    var nothingFound: Bool { junkSize == 0 && browserSize == 0 && devSize == 0 && trashSize == 0 && !(doQuitBrowsers && runningBrowserSize > 0) }

    /// Ataylab belgilanmagan keraksizlar (Savatlar bundan mustasno)
    var uncheckedJunk: Int64 {
        let trashLocs = TrashInfo.locations().map { $0.path + "/" }
        return m.junk.categories.flatMap(\.items)
            .filter { !$0.selected && !trashLocs.contains(where: $0.url.path.hasPrefix) }
            .reduce(Int64(0)) { $0 + $1.size }
    }

    var canRun: Bool {
        (doJunk && junkSize > 0) || (doBrowsers && (browserSize > 0 || (doQuitBrowsers && runningBrowserSize > 0))) || (doDev && devSize > 0) || (doTrash && trashSize > 0)
            || (doSnapshots && snapshots > 0) || doRAM
    }

    private var doneSteps = 0.0
    private let totalSteps = 8.0

    private func tick(_ s: String) {
        doneSteps += 1
        withAnimation { progress = doneSteps / totalSteps }
        step = s
    }

    /// Boshqa ekrandan boshlangan ish tugashini kutish (eskirgan natija bo'lmasin)
    private func settle(limit: TimeInterval? = nil, _ busy: () -> Bool) async {
        let start = Date()
        while busy() {
            if let limit, Date().timeIntervalSince(start) > limit { return }
            try? await Task.sleep(nanoseconds: 250_000_000)
        }
    }

    private func readLargeAndDups() {
        largeCount = m.large.files.count
        largeSize = m.large.total
        dupGroups = m.dups.groups.count
        dupWasted = m.dups.wasted
    }

    func scan() {
        guard phase != .scanning, phase != .running else { return }
        withAnimation(.spring()) { phase = .scanning }
        progress = 0
        notes = []
        Task {
            doneSteps = 0

            // Tarmoq va og'ir disk tahlili parallel boshlanadi
            await settle { m.updates.checking || m.disk.analyzing }
            let upd = m.updates.check()
            let diskTask = m.disk.analyze()

            // Katta fayllar va dublikatlar — og'ir, shuning uchun boshidan parallel boshlanadi (faqat ko'rib chiqish uchun)
            await settle { m.large.scanning || m.dups.scanning }
            m.large.scan()
            m.dups.scan()

            step = T("Keraksiz fayllar…", "System junk…", "Системный мусор…")
            await settle { m.junk.scanning || m.junk.cleaning }
            await m.junk.scan()?.value
            await settle { m.junk.scanning }
            // Savatni faqat "Savat" kartasi boshqaradi
            let trashPrefixes = TrashInfo.locations().map { $0.path + "/" }
            for c in m.junk.categories.indices {
                for i in m.junk.categories[c].items.indices
                    where trashPrefixes.contains(where: { m.junk.categories[c].items[i].url.path.hasPrefix($0) }) {
                    m.junk.categories[c].items[i].selected = false
                }
            }
            tick(T("Brauzerlar…", "Browsers…", "Браузеры…"))
            await settle { m.browsers.scanning }
            await m.browsers.scan()?.value
            tick(T("Dasturçi fayllari…", "Developer junk…", "Мусор разработчика…"))

            async let dev = Task.detached(priority: .userInitiated) { DevScanner.scan(root: FS.home) }.value
            async let trash = Task.detached(priority: .utility) { () -> [FileEntry] in
                // Faqat ichki disk savati (T9 kabi tashqi disklar — Tizim keraksizlari'da, o'zingiz tanlaysiz)
                let t = FS.home.appendingPathComponent(".Trash")
                return FS.children(t).filter { $0.lastPathComponent != ".DS_Store" }
                    .map { FileEntry(url: $0, size: FS.allocatedSize(of: $0), modified: nil, selected: true) }
            }.value
            async let snaps = Task.detached(priority: .utility) { DiskAnalyzer.snapshotCount() }.value

            await settle { m.dev.scanning }
            let devAll = await dev
            m.dev.items = devAll.map { e in
                var e = e
                // Bir tugmali rejimda: Python venv (qo'lda o'rnatilgan paketlar bo'lishi mumkin) — tanlanmaydi
                if (e.note ?? "").hasPrefix("Python venv") { e.selected = false }
                return e
            }
            m.dev.scanned = true
            tick(T("Savat…", "Trash…", "Корзина…"))
            trashEntries = Permissions.hasFullDiskAccess ? await trash : []
            trashSize = trashEntries.reduce(0) { $0 + $1.size }
            tick(T("Snapshotlar…", "Snapshots…", "Снимки…"))
            snapshots = await snaps
            purgeable = SystemStats.diskDetailed().purgeable
            tick(T("Himoya…", "Protection…", "Защита…"))

            await settle { m.protection.scanning }
            await m.protection.scan()?.value
            threats = m.protection.dangerCount
            tick(T("Yangilanişlar va disk tahlili…", "Updates and disk analysis…", "Обновления и анализ диска…"))

            await upd?.value
            await settle { m.updates.checking }
            updates = m.updates.updates.count
            await diskTask?.value
            await settle { m.disk.analyzing }
            unusedApps = m.disk.report?.unusedApps ?? []
            tick(T("Katta fayllar va dublikatlar…", "Large files and duplicates…", "Большие файлы и дубликаты…"))

            // Og'ir skaner uzoq cho'zilsa natijani kutib o'tirmaymiz — tugagach kartalar o'zi yangilanadi
            await settle(limit: 90) { m.large.scanning || m.dups.scanning }
            readLargeAndDups()
            if m.large.scanning || m.dups.scanning {
                Task { await settle { m.large.scanning || m.dups.scanning }; readLargeAndDups() }
            }
            tick("")

            doRAM = m.memory.mem.fraction > 0.75
            doSnapshots = false
            doQuitBrowsers = false
            withAnimation(.spring()) { phase = .results }
        }
    }

    func run() {
        guard phase == .results, maxLicensed() else { return }
        withAnimation(.spring()) { phase = .running }
        notes = []
        Task {
            let before = SystemStats.diskDetailed().free

            // 1) Savat — faqat skanerlashda ko'rsatilgan narsalar (keyin tushganlariga tegmaymiz)
            if doTrash, !trashEntries.isEmpty {
                step = T("Savat böşatilmoqda…", "Emptying Trash…", "Очистка Корзины…")
                let entries = trashEntries
                let r = await Task.detached { Remover.remove(entries, permanently: true) }.value
                notes.append(T("Savat: \(Format.bytes(r.freed))", "Trash: \(Format.bytes(r.freed))", "Корзина: \(Format.bytes(r.freed))"))
                trashEntries = []
            }
            // 2) Keraksiz fayllar (qaytarib olinadiganlari Savatga ketadi va u yerda qoladi)
            if doJunk, junkSize > 0 {
                step = T("Keraksiz fayllar tozalanmoqda…", "Cleaning system junk…", "Очистка мусора…")
                await settle { m.junk.scanning || m.junk.cleaning }
                await m.junk.clean(rescan: false)?.value
                if let msg = m.junk.message { notes.append(msg) }
            }
            // 2b) Brauzer keshi (faqat kesh, faqat yopiq brauzerlar)
            if doBrowsers, doQuitBrowsers {
                let toQuit = runningBrowsers
                if !toQuit.isEmpty {
                    step = T("Brauzerlar yopilmoqda…", "Closing browsers…", "Закрываем браузеры…")
                    toQuit.forEach { m.browsers.quit($0) }
                    // Odatiy yopilish — foydalanuvchi so'rovlariga (saqlanmagan ma'lumot) ham vaqt beramiz
                    for _ in 0..<24 {
                        try? await Task.sleep(nanoseconds: 250_000_000)
                        m.browsers.refreshRunning()
                        if toQuit.allSatisfy({ !m.browsers.running.contains($0.id) }) { break }
                    }
                }
            }
            if doBrowsers, !m.browsers.browsers.isEmpty {
                step = T("Brauzer keşi tozalanmoqda…", "Cleaning browser caches…", "Очистка кэша браузеров…")
                _ = await m.browsers.clean(onlyCache: true).value
                if let msg = m.browsers.message { notes.append(msg) }
            }
            // 3) Eski loyiha fayllari — siz ko'rib chiqqan ro'yxat
            let dev = devItems
            if doDev, !dev.isEmpty {
                step = T("Dasturçi fayllari…", "Developer junk…", "Мусор разработчика…")
                let r = await Task.detached { Remover.remove(dev, permanently: true) }.value
                notes.append(T("Eski loyiha fayllari: \(Format.bytes(r.freed))", "Old project junk: \(Format.bytes(r.freed))",
                               "Старые файлы проектов: \(Format.bytes(r.freed))"))
                let removed = Set(dev.map(\.url)).subtracting(r.failed)
                m.dev.items.removeAll { removed.contains($0.url) }
            }
            // 4) Admin talab qiladiganlar — bitta parol
            var admin: [String] = []
            if doSnapshots, snapshots > 0 { admin.append("tmutil deletelocalsnapshots / ; tmutil thinlocalsnapshots / 999999999999 4") }
            if doRAM { admin.append("/usr/sbin/purge") }
            if !admin.isEmpty {
                step = T("Parol söralmoqda…", "Asking for your password…", "Запрос пароля…")
                try? await Task.sleep(nanoseconds: 150_000_000) // matn ekranda ko'rinsin
                let r = await Admin.runAsync(admin.joined(separator: " ; ") + " ; true")
                if r.ok {
                    if doSnapshots, snapshots > 0 {
                        let left = await Task.detached { DiskAnalyzer.snapshotCount() }.value
                        notes.append(left == 0
                            ? T("Time Machine snapshotlari öçirildi", "Time Machine snapshots deleted", "Снимки Time Machine удалены")
                            : T("\(left) ta snapshot qoldi (macOS ruxsat bermadi)", "\(left) snapshots remain (macOS refused)",
                                "Осталось снимков: \(left) (macOS не разрешила)"))
                    }
                    if doRAM { notes.append(T("RAM böşatildi", "RAM freed", "RAM освобождена")) }
                } else {
                    notes.append(T("Parol kiritilmadi — snapshot/RAM ötkazib yuborildi", "No password — snapshots/RAM skipped",
                                   "Пароль не введён — снимки/RAM пропущены"))
                }
            }

            // 5) Haqiqiy natija: APFS joyni biroz kechikib qaytaradi — 10 s gacha kutamiz
            step = T("Natija ölçanmoqda…", "Measuring the result…", "Измеряем результат…")
            var after = SystemStats.diskDetailed().free
            var calm = 0
            for _ in 0..<14 {
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                let n = SystemStats.diskDetailed().free
                // APFS joyni kechikib qaytaradi — joy 3 soniya ketma-ket o'smay qolsa, natija tayyor
                if n > after { after = n; calm = 0 } else { calm += 1; if calm >= 3 { break } }
            }
            freedReal = max(after - before, 0)
            step = ""
            withAnimation(.spring(response: 0.6, dampingFraction: 0.7)) { phase = .done }
            m.junk.scan()
            m.smart.analyze(memory: m.memory, force: true)
        }
    }

    func reset() { withAnimation(.spring()) { phase = .idle } }
}

// MARK: - Natijalar ekrani

struct SmartModuleCard: View {
    let icon: String
    let title: String
    let value: String
    let detail: String
    let color: Color
    var isOn: Binding<Bool>? = nil
    var review: (() -> Void)? = nil
    var extraTitle: String? = nil
    var extraOn: Binding<Bool>? = nil
    @State private var hover = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Badge(icon: icon, color: color, size: 34)
                Spacer()
                if let isOn {
                    Toggle("", isOn: isOn).toggleStyle(.switch).labelsHidden().controlSize(.small)
                }
            }
            Text(title).font(.system(size: 13.5, weight: .semibold))
            Text(value).font(.system(size: 22, weight: .bold)).tracking(-0.4).numericTransition()
            Text(detail).font(.system(size: 11.5)).foregroundStyle(Theme.muted).lineLimit(2, reservesSpace: true)
            if let extraTitle, let extraOn {
                Toggle(extraTitle, isOn: extraOn).toggleStyle(.checkbox).font(.system(size: 11.5)).foregroundStyle(Theme.muted)
            }
            if let review {
                Button(T("Körib çiqiş", "Review", "Подробнее"), action: review)
                    .buttonStyle(.borderless).font(.system(size: 12, weight: .semibold)).foregroundColor(.white.opacity(0.75))
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 20, style: .continuous).fill(hover ? Theme.cardHover : Theme.card))
        .overlay(RoundedRectangle(cornerRadius: 20, style: .continuous)
            .strokeBorder((isOn?.wrappedValue ?? false) ? Color.white.opacity(0.30) : Theme.stroke, lineWidth: (isOn?.wrappedValue ?? false) ? 1 : 0.5))
        .onHover { h in withAnimation(.easeOut(duration: 0.15)) { hover = h } }
    }
}

struct SmartScanResults: View {
    @EnvironmentObject var scan: SmartScanModel
    @EnvironmentObject var browsers: BrowsersModel
    @EnvironmentObject var dev: DevModel
    @EnvironmentObject var junk: JunkModel
    @EnvironmentObject var memory: MemoryModel
    let go: (Panel) -> Void

    var body: some View {
        let cols = [GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12)]
        VStack(spacing: 14) {
            LazyVGrid(columns: cols, spacing: 12) {
                SmartModuleCard(icon: "trash.circle", title: T("Keraksiz fayllar", "System junk", "Мусор"),
                                value: Format.bytes(scan.junkSize),
                                detail: T("Keş, log, Claude/Electron, Xcode…", "Caches, logs, Claude/Electron, Xcode…", "Кэш, логи, Claude/Electron, Xcode…"),
                                color: Theme.accent, isOn: $scan.doJunk, review: { go(.junk) }).fadeIn(0)
                SmartModuleCard(icon: "globe", title: T("Brauzer keşi", "Browser cache", "Кэш браузеров"),
                                value: Format.bytes(scan.browserSize),
                                detail: T("Safari, Chrome, Edge… faqat keş — parol, tarix va cookieʼga tegilmaydi",
                                          "Safari, Chrome, Edge… cache only — passwords, history and cookies are untouched",
                                          "Safari, Chrome, Edge… только кэш — пароли, история и cookie не трогаются"),
                                color: Color(red: 0.62, green: 0.52, blue: 1.0), isOn: $scan.doBrowsers, review: { go(.browsers) },
                                extraTitle: scan.runningBrowserSize > 0
                                    ? T("Oçiqlarini yopib tozalaş (+\(Format.bytes(scan.runningBrowserSize)))",
                                        "Close open ones and clean (+\(Format.bytes(scan.runningBrowserSize)))",
                                        "Закрыть открытые и очистить (+\(Format.bytes(scan.runningBrowserSize)))")
                                    : nil,
                                extraOn: $scan.doQuitBrowsers).fadeIn(0.02)
                SmartModuleCard(icon: "chevron.left.forwardslash.chevron.right", title: T("Eski loyiha fayllari", "Old project junk", "Старые файлы проектов"),
                                value: Format.bytes(scan.devSize),
                                detail: T("\(scan.devItems.count) ta — 30+ kun tegilmagan node_modules, venv…",
                                          "\(scan.devItems.count) items — node_modules, venv… untouched for 30+ days",
                                          "\(scan.devItems.count) шт. — node_modules, venv… не трогали 30+ дней"),
                                color: Color(red: 1.0, green: 0.50, blue: 0.72), isOn: $scan.doDev, review: { go(.dev) }).fadeIn(0.04)
                SmartModuleCard(icon: "trash", title: T("Savat", "Trash", "Корзина"),
                                value: Permissions.hasFullDiskAccess ? Format.bytes(scan.trashSize) : "—",
                                detail: Permissions.hasFullDiskAccess
                                    ? T("Böşatilmagunça joy egallaydi", "Takes space until emptied", "Занимает место, пока не очищена")
                                    : T("Full Disk Access kerak", "Needs Full Disk Access", "Нужен полный доступ"),
                                color: Theme.orange, isOn: $scan.doTrash).fadeIn(0.08)
                SmartModuleCard(icon: "clock.arrow.circlepath", title: T("Time Machine snapshotlari", "Time Machine snapshots", "Снимки Time Machine"),
                                value: "\(scan.snapshots)",
                                detail: T("Öçirilgan fayllarni uşlab turadi (\(Format.bytes(scan.purgeable)) gaça). Oxirgi zaxira — özingiz yoqing.",
                                          "Hold deleted files (up to \(Format.bytes(scan.purgeable))). Your last safety net — opt in.",
                                          "Держат удалённые файлы (до \(Format.bytes(scan.purgeable))). Последняя страховка — включите сами."),
                                color: Theme.red, isOn: $scan.doSnapshots).fadeIn(0.12)
                SmartModuleCard(icon: "memorychip", title: T("Tezlik (RAM)", "Speed (RAM)", "Скорость (RAM)"),
                                value: "\(Int(memory.mem.fraction * 100))%",
                                detail: T("Faol bölmagan xotirani böşatiş", "Free inactive memory", "Освободить неактивную память"),
                                color: Theme.green, isOn: $scan.doRAM, review: { go(.memory) }).fadeIn(0.16)
                SmartModuleCard(icon: "checkmark.shield", title: T("Himoya", "Protection", "Защита"),
                                value: scan.threats == 0 ? T("Toza", "Clean", "Чисто") : "\(scan.threats)",
                                detail: scan.threats == 0
                                    ? T("Xavfli narsa topilmadi", "No threats found", "Угроз нет")
                                    : T("Körib çiqib olib taşlang", "Review and remove", "Проверьте и удалите"),
                                color: scan.threats == 0 ? Theme.green : Theme.red, review: { go(.protection) }).fadeIn(0.2)
                SmartModuleCard(icon: "arrow.down.app", title: T("Yangilanişlar", "Updates", "Обновления"),
                                value: "\(scan.updates)",
                                detail: T("Ilovalarning yangi versiyalari", "Newer app versions", "Новые версии приложений"),
                                color: Theme.accent2, review: { go(.updates) }).fadeIn(0.24)
                SmartModuleCard(icon: "moon.zzz", title: T("Işlatilmayotgan ilovalar", "Unused apps", "Неиспользуемые"),
                                value: Format.bytes(scan.unusedApps.reduce(0) { $0 + $1.size }),
                                detail: T("\(scan.unusedApps.count) ta ilova 3 oydan beri oçilmagan",
                                          "\(scan.unusedApps.count) apps not opened for 3+ months",
                                          "\(scan.unusedApps.count) приложений не открывались 3+ месяца"),
                                color: Color.gray, review: { go(.uninstaller) }).fadeIn(0.28)
                SmartModuleCard(icon: "doc.badge.ellipsis", title: T("Katta fayllar", "Large files", "Большие файлы"),
                                value: Format.bytes(scan.largeSize),
                                detail: T("\(scan.largeCount) ta fayl, \(AppModels.shared.large.minMB) MB dan katta — özingiz tanlaysiz, avtomatik öçirilmaydi",
                                          "\(scan.largeCount) files over \(AppModels.shared.large.minMB) MB — you choose, nothing is deleted automatically",
                                          "\(scan.largeCount) файлов больше \(AppModels.shared.large.minMB) МБ — выбираете вы, автоматически не удаляются"),
                                color: Theme.orange, review: { go(.large) }).fadeIn(0.30)
                SmartModuleCard(icon: "doc.on.doc", title: T("Dublikatlar", "Duplicates", "Дубликаты"),
                                value: Format.bytes(scan.dupWasted),
                                detail: T("\(scan.dupGroups) guruh — eng eski nusxa saqlanadi, siz tasdiqlaysiz",
                                          "\(scan.dupGroups) groups — oldest copy is kept, you confirm",
                                          "\(scan.dupGroups) групп — старейшая копия сохраняется, вы подтверждаете"),
                                color: Color(red: 0.93, green: 0.28, blue: 0.60), review: { go(.duplicates) }).fadeIn(0.31)
                SmartModuleCard(icon: "chart.bar.doc.horizontal", title: T("Disk tahlili", "Disk analysis", "Анализ диска"),
                                value: Format.bytes(AppModels.shared.disk.report?.used ?? 0),
                                detail: T("Joy qayerga ketganini köring", "See where your space went", "Куда ушло место"),
                                color: Theme.accent, review: { go(.analyzer) }).fadeIn(0.32)
            }
        }
    }
}
