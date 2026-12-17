import SwiftUI
import AppKit
import ServiceManagement

@main
struct MaxCleanApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    private let m = AppModels.shared
    @AppStorage("lang") private var lang = Lang.systemDefault.rawValue

    var body: some Scene {
        WindowGroup("Max Clean", id: "main") {
            RootView()
                .environmentObject(m)
                .environmentObject(m.junk)
                .environmentObject(m.memory)
                .environmentObject(m.large)
                .environmentObject(m.dups)
                .environmentObject(m.dev)
                .environmentObject(m.uninstaller)
                .environmentObject(m.startup)
                .environmentObject(m.maintenance)
                .environmentObject(m.space)
                .environmentObject(m.settings)
                .environmentObject(m.firewall)
                .environmentObject(m.smart)
                .environmentObject(m.updates)
                .environmentObject(m.protection)
                .environmentObject(m.updater)
                .environmentObject(m.disk)
                .environmentObject(m.smartScan)
                .environmentObject(m.browsers)
                .frame(minWidth: 1080, minHeight: 700)
                .preferredColorScheme(.dark)
                .id(lang) // til almashganda butun interfeys qayta chiziladi
        }
        .windowStyle(.hiddenTitleBar)
        .commands { CommandGroup(replacing: .newItem) {} }
    }
}

// MARK: - Bo'limlar

enum Panel: String, CaseIterable, Identifiable, Hashable, Sendable {
    case dashboard, junk, browsers, large, duplicates, dev, uninstaller, updates, startup, protection, firewall, memory, maintenance, analyzer, space, settings
    var id: String { rawValue }

    var title: String {
        switch self {
        case .dashboard: return T("Aqlli tekşiruv", "Smart Scan", "Умная проверка")
        case .junk: return T("Tizim keraksizlari", "System Junk", "Системный мусор")
        case .large: return T("Katta fayllar", "Large Files", "Большие файлы")
        case .duplicates: return T("Dublikatlar", "Duplicates", "Дубликаты")
        case .dev: return T("Dasturçi keraksizlari", "Developer Junk", "Мусор разработчика")
        case .uninstaller: return T("Ilovalarni öçiriş", "Uninstaller", "Деинсталлятор")
        case .startup: return T("Avto-işga tuşiş", "Launch Agents", "Автозапуск")
        case .firewall: return T("Internet blokirovkasi", "App Firewall", "Блокировка сети")
        case .memory: return T("Tezlik va xotira", "Speed & Memory", "Скорость и память")
        case .maintenance: return T("Texnik xizmat", "Maintenance", "Обслуживание")
        case .space: return T("Disk xaritasi", "Disk Map", "Карта диска")
        case .updates: return T("Yangilanişlar", "Updates", "Обновления")
        case .analyzer: return T("Disk tahlili", "Disk Analyzer", "Анализ диска")
        case .browsers: return T("Brauzerlar", "Browsers", "Браузеры")
        case .protection: return T("Himoya", "Protection", "Защита")
        case .settings: return T("Sozlamalar", "Settings", "Настройки")
        }
    }

    var icon: String {
        switch self {
        case .dashboard: return "display"
        case .junk: return "trash.circle"
        case .large: return "doc.badge.ellipsis"
        case .duplicates: return "doc.on.doc"
        case .dev: return "chevron.left.forwardslash.chevron.right"
        case .uninstaller: return "xmark.app"
        case .startup: return "power"
        case .firewall: return "network.slash"
        case .memory: return "memorychip"
        case .maintenance: return "wrench.and.screwdriver"
        case .space: return "circle.hexagongrid"
        case .updates: return "arrow.down.app"
        case .analyzer: return "chart.bar.doc.horizontal"
        case .browsers: return "globe"
        case .protection: return "checkmark.shield"
        case .settings: return "gearshape"
        }
    }
}

extension Panel {
    /// Har bir bo'limning tekis rangi (macOS Sozlamalari uslubi)
    var color: Color {
        func c(_ r: Double, _ g: Double, _ b: Double) -> Color { Color(red: r, green: g, blue: b) }
        switch self {
        case .dashboard: return Theme.accent
        case .junk: return c(1.0, 0.45, 0.13)
        case .browsers: return c(0.05, 0.65, 0.91)
        case .large: return c(0.96, 0.62, 0.04)
        case .duplicates: return c(0.93, 0.28, 0.60)
        case .dev: return c(0.42, 0.45, 0.50)
        case .uninstaller: return c(0.96, 0.25, 0.37)
        case .updates: return c(0.23, 0.51, 0.96)
        case .startup: return c(0.52, 0.80, 0.09)
        case .protection: return c(0.13, 0.77, 0.37)
        case .firewall: return c(0.94, 0.27, 0.27)
        case .memory: return c(0.19, 0.82, 0.35)
        case .maintenance: return c(0.39, 0.40, 0.95)
        case .analyzer: return c(0.08, 0.72, 0.65)
        case .space: return c(0.55, 0.36, 0.96)
        case .settings: return c(0.42, 0.45, 0.50)
        }
    }
}

struct PanelGroup: Identifiable {
    let title: String
    let items: [Panel]
    var id: String { title + items.map(\.rawValue).joined() }
    static var all: [PanelGroup] {
        [
            PanelGroup(title: "", items: [.dashboard]),
            PanelGroup(title: T("Tozalaş", "Cleanup", "Очистка"), items: [.junk, .browsers, .large, .duplicates, .dev]),
            PanelGroup(title: T("Ilovalar", "Applications", "Приложения"), items: [.uninstaller, .updates, .startup]),
            PanelGroup(title: T("Xavfsizlik", "Security", "Безопасность"), items: [.protection, .firewall]),
            PanelGroup(title: T("Tezlik", "Speed", "Скорость"), items: [.memory, .maintenance]),
            PanelGroup(title: T("Disk", "Disk", "Диск"), items: [.analyzer, .space])
        ]
    }
}

struct RootView: View {
    @ObservedObject var license = LicenseModel.shared
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        Group {
            if license.isValid {
                MainShell()
            } else {
                ActivationView()
            }
        }
        // Litsenziyasiz holatda ham «Ochish» tugmasi oyna ocha olsin (Dock belgisi oynasiz qolmasin)
        .onAppear { AppModels.shared.openMain = { openWindow(id: "main") } }
    }
}

struct MainShell: View {
    @SceneStorage("panel") private var selection: Panel = .dashboard
    @EnvironmentObject var models: AppModels
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        HStack(spacing: 0) {
            Sidebar(selection: $selection)
                .frame(width: 244)
                .padding(10)
            ZStack {
                detail
                    .id(selection)
                    .transition(.asymmetric(insertion: .opacity.combined(with: .offset(x: 24)),
                                            removal: .opacity))
            }
            .animation(.spring(response: 0.4, dampingFraction: 0.9), value: selection)
        }
        .background(AnimatedBackground())
        .ignoresSafeArea()
        .onAppear {
            models.openMain = { openWindow(id: "main") }
            DispatchQueue.main.async {
                // Oyna haqiqatan ko'rinib turgandagina Dock belgisi (yopilgan oyna belgi qaytarmasin)
                if !models.quietHiding, NSApp.windows.contains(where: { AppModels.isMainWindow($0) && $0.isVisible }) {
                    NSApp.setActivationPolicy(.regular)
                }
            }
        }
        .onReceive(models.$requestedPanel) { p in
            guard let p else { return }
            selection = p
            DispatchQueue.main.async { models.requestedPanel = nil }
        }
    }

    @ViewBuilder var detail: some View {
        switch selection {
        case .dashboard: DashboardView(go: { selection = $0 })
        case .junk: JunkView()
        case .large: LargeFilesView()
        case .duplicates: DuplicatesView()
        case .dev: DevView()
        case .uninstaller: UninstallerView()
        case .startup: StartupView()
        case .firewall: FirewallView()
        case .memory: MemoryView()
        case .maintenance: MaintenanceView()
        case .space: SpaceLensView()
        case .updates: UpdatesView()
        case .analyzer: DiskAnalyzerView(go: { selection = $0 })
        case .browsers: BrowsersView()
        case .protection: ProtectionView()
        case .settings: SettingsView()
        }
    }
}

struct Sidebar: View {
    @Binding var selection: Panel
    @EnvironmentObject var updates: UpdatesModel
    @EnvironmentObject var protection: ProtectionModel
    @Namespace private var ns
    @EnvironmentObject var junk: JunkModel
    @EnvironmentObject var firewall: FirewallModel

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 10) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 30, height: 30)
                Text("Max Clean").font(.system(size: 17, weight: .bold)).tracking(-0.3)
            }
            .padding(.horizontal, 14)
            .padding(.top, 38) // svetofor tugmalari uchun joy
            .padding(.bottom, 10)

            ScrollView(showsIndicators: false) {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(PanelGroup.all) { g in
                        if !g.title.isEmpty {
                            Text(g.title.uppercased())
                                .font(.system(size: 10.5, weight: .semibold))
                                .tracking(0.4)
                                .foregroundStyle(Theme.muted.opacity(0.75))
                                .padding(.horizontal, 16).padding(.top, 14).padding(.bottom, 4)
                        }
                        ForEach(g.items) { p in
                            SidebarItem(panel: p, selected: selection == p, badge: badge(for: p), ns: ns) { selection = p }
                        }
                    }
                }
            }
            Spacer(minLength: 0)
            SidebarItem(panel: .settings, selected: selection == .settings, badge: nil, ns: ns) { selection = .settings }
                .padding(.bottom, 14)
        }
        .frame(maxHeight: .infinity)

    }

    func badge(for p: Panel) -> String? {
        switch p {
        case .updates: return updates.updates.isEmpty ? nil : "\(updates.updates.count)"
        case .protection: return protection.dangerCount > 0 ? "\(protection.dangerCount)" : nil
        case .junk: return junk.scannedOnce && junk.total > 0 ? Format.bytes(junk.total) : nil
        case .firewall: return firewall.blocked.isEmpty ? nil : "\(firewall.blocked.count)"
        default: return nil
        }
    }
}

struct SidebarItem: View {
    let panel: Panel
    let selected: Bool
    let badge: String?
    let ns: Namespace.ID
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 10) {
                Glyph(icon: panel.icon, size: 16).frame(width: 24)
                Text(panel.title).font(.system(size: 14, weight: selected ? .semibold : .regular))
                    .foregroundColor(.white.opacity(selected ? 1 : 0.88))
                    .lineLimit(1)
                Spacer(minLength: 4)
                if let badge {
                    Text(badge).font(.system(size: 10.5, weight: .semibold))
                        .padding(.horizontal, 7).padding(.vertical, 2)
                        .foregroundColor(.white.opacity(0.85))
                        .background(Capsule().fill(Color.white.opacity(selected ? 0.18 : 0.09)))
                        .transition(.scale.combined(with: .opacity))
                }
            }
            .padding(.horizontal, 12).padding(.vertical, 8)
            .background {
                if selected {
                    // Tanlov "pilyulasi" bo'limlar orasida silliq siljiydi
                    RoundedRectangle(cornerRadius: 13, style: .continuous)
                        .fill(LinearGradient(colors: [Color.white.opacity(0.17), Color.white.opacity(0.07)], startPoint: .top, endPoint: .bottom))
                        .overlay(RoundedRectangle(cornerRadius: 13, style: .continuous).strokeBorder(Color.white.opacity(0.24), lineWidth: 0.5))
                        .shadow(color: Color(red: 0.08, green: 0, blue: 0.2).opacity(0.3), radius: 10, y: 4)
                        .matchedGeometryEffect(id: "selection", in: ns)
                } else if hover {
                    RoundedRectangle(cornerRadius: 13, style: .continuous).fill(Color.white.opacity(0.06))
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .padding(.horizontal, 6)
        .onHover { h in withAnimation(.easeOut(duration: 0.15)) { hover = h } }
        .animation(.spring(response: 0.35, dampingFraction: 0.82), value: selected)
    }
}

// MARK: - Bosh sahifa

struct DashboardView: View {
    @EnvironmentObject var scan: SmartScanModel
    @EnvironmentObject var browsers: BrowsersModel
    @EnvironmentObject var dev: DevModel
    @State private var confirmRun = false
    @EnvironmentObject var updater: AutoUpdater
    @EnvironmentObject var junk: JunkModel
    @EnvironmentObject var memory: MemoryModel
    @EnvironmentObject var smart: SmartModel
    let go: (Panel) -> Void
    @State private var fda = Permissions.hasFullDiskAccess
    @State private var trashSize: Int64?
    @State private var confirmEmpty = false
    @State private var emptyingTrash = false
    @State private var trashMeasuredAt = Date.distantPast

    private func measureTrash(force: Bool = false) {
        guard fda else { return } // ruxsatsiz Savat o'lchanmaydi
        guard force || Date().timeIntervalSince(trashMeasuredAt) > 120 else { return }
        trashMeasuredAt = Date()
        Task {
            let s = await Task.detached(priority: .utility) { TrashInfo.size() }.value
            withAnimation { trashSize = s }
        }
    }

    private func emptyTrash() {
        emptyingTrash = true
        Task {
            let freed = await Task.detached(priority: .userInitiated) { TrashInfo.empty() }.value
            emptyingTrash = false
            junk.lastFreed = freed
            if junk.scannedOnce { junk.scan() } // eskirgan ro'yxatni yangilaymiz
            withAnimation(.spring()) { junk.justCleaned = true }
            measureTrash(force: true)
            smart.analyze(memory: memory, force: true)
            try? await Task.sleep(nanoseconds: 3_500_000_000)
            withAnimation { junk.justCleaned = false }
        }
    }

    var headline: String {
        switch scan.phase {
        case .scanning: return T("Mac tekşirilmoqda…", "Checking your Mac…", "Проверяем Mac…")
        case .results:
            if scan.nothingFound && !scan.canRun { return T("Macʼingiz toza ✓", "Your Mac is clean ✓", "Ваш Mac чист ✓") }
            return T("\(Format.bytes(scan.estimate)) böşatiş mumkin", "\(Format.bytes(scan.estimate)) can be freed",
                                "Можно освободить \(Format.bytes(scan.estimate))")
        case .running: return T("Bajarilmoqda…", "Working…", "Выполняется…")
        case .done: return scan.freedReal > 0
            ? T("Diskda \(Format.bytes(scan.freedReal)) böşadi!", "\(Format.bytes(scan.freedReal)) freed on disk!",
                "На диске освобождено \(Format.bytes(scan.freedReal))!")
            : T("Tayyor!", "All done!", "Готово!")
        case .idle: return T("Macʼingizni tozalaymizmi?", "Ready to clean your Mac?", "Почистим ваш Mac?")
        }
    }

    var subline: String {
        switch scan.phase {
        case .scanning: return scan.step
        case .running: return scan.step
        case .results where scan.nothingFound && !scan.canRun:
            let rest = scan.uncheckedJunk
            if rest > 0 {
                let b = Format.bytes(rest)
                return T("Xavfsiz öçiriladigan narsa qolmadi. «Tizim keraksizlari»da yana \(b) bor: oçiq ilovalar keşi, .dmg, iOS zaxiralari kabi — ular ataylab belgilanmagan, xohlasangiz özingiz körib çiqing.",
                         "Nothing left that's safe to remove automatically. System Junk has \(b) more — open apps' caches, .dmg files, iOS backups — left unchecked on purpose. Review them yourself if you like.",
                         "Безопасно удалять больше нечего. В «Системном мусоре» ещё \(b): кэш открытых приложений, .dmg, резервные копии iOS — они не отмечены специально, проверьте их сами.")
            }
            return T("Tozalanadigan narsa topilmadi", "Nothing to clean right now", "Сейчас нечего чистить")
        case .results: return T("Keraksizlarni tanlang va «Bajariş»ni bosing — hammasi bir martada",
                                "Pick what to include and press Run — everything at once",
                                "Выберите нужное и нажмите «Выполнить» — всё за один раз")
        case .done: return T("Bu — taxmin emas, diskda ölçangan haqiqiy natija", "Measured on disk — not an estimate",
                             "Измерено на диске — не оценка")
        case .idle: return T("Bitta tugma: keraksiz fayllar, brauzerlar, Savat, snapshotlar, RAM, himoya, yangilanişlar, katta fayllar, dublikatlar va disk tahlili",
                             "One click: junk, browsers, Trash, snapshots, RAM, protection, updates, large files, duplicates and disk analysis",
                             "Одна кнопка: мусор, браузеры, Корзина, снимки, RAM, защита, обновления, большие файлы, дубликаты и анализ диска")
        }
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 20) {
                if updater.isAvailable {
                    UpdateCard(compact: true).fadeIn(0)
                }
                if !fda {
                    Card {
                        HStack {
                            Image(systemName: "lock.shield").font(.title).foregroundColor(Theme.orange)
                            VStack(alignment: .leading) {
                                Text(T("Töliq disk ruxsati kerak", "Full Disk Access needed", "Нужен полный доступ к диску")).font(.system(size: 15.5, weight: .semibold))
                                Text(T("Mail, Savat va konteynerlarni tozalaş uçun Max Cleanʼga «Full Disk Access» bering.",
                                       "Grant Max Clean Full Disk Access to clean Mail, Trash and containers.",
                                       "Дайте Max Clean полный доступ к диску, чтобы чистить Mail, Корзину и контейнеры."))
                                    .font(.system(size: 12.5)).foregroundStyle(Theme.muted)
                            }
                            Spacer()
                            Button(T("Ruxsat beriş", "Grant access", "Разрешить")) { Permissions.openFullDiskAccess() }
                                .buttonStyle(GlowButtonStyle())
                            Button { fda = Permissions.hasFullDiskAccess } label: { Image(systemName: "arrow.clockwise") }
                                .buttonStyle(.borderless)
                        }
                    }
                }

                if scan.phase == .idle && !junk.justCleaned {
                    HeroSection(memory: memory, junk: junk, lastAuto: smart.lastAuto) { scan.scan() }
                        .fadeIn(0)
                } else {
                VStack(spacing: 8) {
                    Text(headline).font(.system(size: 40, weight: .light)).tracking(-0.8)
                        .id(headline)
                        .transition(.opacity.combined(with: .scale(scale: 0.96)))
                    Text(subline).font(.system(size: 14)).foregroundStyle(Theme.muted).multilineTextAlignment(.center).numericTransition()
                }
                .padding(.top, 10)
                .animation(.spring(response: 0.45, dampingFraction: 0.85), value: headline)
                .animation(.easeInOut, value: subline)
                .fadeIn(0)

                Group {
                    switch scan.phase {
                    case .scanning:
                        ScanProgressRing(progress: scan.progress).transition(.scale.combined(with: .opacity))
                    case .done:
                        SuccessBurst().transition(.scale.combined(with: .opacity))
                    case .results:
                        if !scan.nothingFound || scan.canRun {
                            BigScanButton(title: T("Bajariş", "Run", "Выполнить"), busy: false) { confirmRun = true }
                                .disabled(!scan.canRun)
                        } else {
                            BigScanButton(title: T("Qayta tekşiriş", "Scan again", "Проверить снова"), busy: false) { scan.scan() }
                        }
                    case .running:
                        BigScanButton(title: "", busy: true) {}
                    case .idle:
                        if junk.justCleaned {
                            SuccessBurst().transition(.scale.combined(with: .opacity))
                        } else {
                            BigScanButton(title: T("Skanerlaş", "Scan", "Сканировать"), busy: false) { scan.scan() }
                        }
                    }
                }
                .frame(height: 200)
                .animation(.spring(response: 0.5, dampingFraction: 0.75), value: scan.phase)
                .confirmationDialog(T("Tanlanganlar tozalansinmi? (~\(Format.bytes(scan.estimate)))",
                                      "Clean the selected items? (~\(Format.bytes(scan.estimate)))",
                                      "Очистить выбранное? (~\(Format.bytes(scan.estimate)))"),
                                    isPresented: $confirmRun) {
                    Button(T("Bajariş", "Run", "Выполнить"), role: .destructive) { scan.run() }
                } message: {
                    Text(T("Savat, eski loyiha fayllari va (yoqilgan bölsa) snapshotlarni qaytarib bölmaydi. Qolgani Savatga yoki butunlay öçiriladi — Sozlamalarga qarab.",
                           "Trash, old project files and (if enabled) snapshots can't be restored. Other items are trashed or deleted per your Settings.",
                           "Корзину, старые файлы проектов и (если включено) снимки нельзя восстановить. Остальное — в Корзину или удаляется по настройкам."))
                }
                .fadeIn(0.05)
                }

                if scan.phase == .results {
                    SmartScanResults(go: go)
                    Button(T("Bekor qiliş", "Cancel", "Отмена")) { scan.reset() }.buttonStyle(GhostButtonStyle())
                }
                if scan.phase == .done {
                    VStack(alignment: .leading, spacing: 4) {
                        ForEach(scan.notes, id: \.self) { n in
                            Label(n, systemImage: "checkmark.circle.fill").font(.system(size: 14)).foregroundColor(Theme.green)
                        }
                    }
                    Button(T("Yana skanerlaş", "Scan again", "Сканировать снова")) { scan.reset(); scan.scan() }
                        .buttonStyle(GhostButtonStyle())
                }

                StorageCard(memory: memory, junk: scan.phase == .results ? scan.estimate : 0, purgeable: scan.purgeable)
                    .fadeIn(0.10)

                HStack(spacing: 12) {
                    StatCard(title: T("XOTIRA (RAM)", "MEMORY", "ПАМЯТЬ"),
                             value: Format.mem(memory.mem.used),
                             unit: "/ " + Format.mem(memory.mem.total),
                             fraction: memory.mem.fraction,
                             color: memory.mem.fraction > 0.85 ? Theme.orange : Theme.green,
                             note: memory.mem.fraction > 0.85 ? T("Bosim: yuqori", "Pressure: high", "Нагрузка: высокая")
                                                              : T("Bosim: past", "Pressure: low", "Нагрузка: низкая"))
                    StatCard(title: T("PROTSESSOR", "PROCESSOR", "ПРОЦЕССОР"),
                             value: String(format: "%.1f", memory.loadAvg),
                             unit: T("örtaça yuk", "load avg", "ср. нагрузка"),
                             fraction: min(1, memory.loadAvg / Double(max(1, ProcessInfo.processInfo.activeProcessorCount))),
                             color: Theme.accent,
                             note: "\(ProcessInfo.processInfo.activeProcessorCount) " + T("yadro", "cores", "ядер"))
                    // Savat — faqat ichida narsa bo'lsa tugma bilan
                    Card {
                        VStack(alignment: .leading, spacing: 8) {
                            Text(T("SAVAT", "TRASH", "КОРЗИНА")).font(.system(size: 12, weight: .semibold)).tracking(0.4).foregroundStyle(Theme.muted)
                            Text(!fda ? "—" : (trashSize.map { Format.bytes($0) } ?? "…"))
                                .font(.system(size: 24, weight: .bold)).numericTransition()
                            Spacer(minLength: 0)
                            if let t = trashSize, t > 0 {
                                Button(emptyingTrash ? T("Böşatilmoqda…", "Emptying…", "Очистка…") : T("Böşatiş", "Empty", "Очистить")) {
                                    confirmEmpty = true
                                }
                                .buttonStyle(GhostButtonStyle())
                                .disabled(emptyingTrash || junk.cleaning)
                            } else {
                                Text(!fda ? T("Full Disk Access kerak", "Needs Full Disk Access", "Нужен полный доступ")
                                     : (trashSize == nil ? T("Hisoblanmoqda…", "Measuring…", "Подсчёт…") : T("Böş", "Empty", "Пусто")))
                                    .font(.system(size: 12)).foregroundStyle(Theme.muted)
                            }
                        }
                        .frame(height: 96, alignment: .topLeading)
                        .confirmationDialog(T("Savat butunlay böşatilsinmi?", "Empty the Trash permanently?", "Очистить Корзину навсегда?"),
                                            isPresented: $confirmEmpty) {
                            Button(T("Böşatiş (\(Format.bytes(trashSize ?? 0)))", "Empty (\(Format.bytes(trashSize ?? 0)))",
                                     "Очистить (\(Format.bytes(trashSize ?? 0)))"), role: .destructive) { emptyTrash() }
                        } message: {
                            Text(T("Fayllarni qaytarib bölmaydi.", "Files can't be restored afterwards.", "Восстановить файлы будет нельзя."))
                        }
                    }
                }
                .fadeIn(0.12)

                SmartTipsCard(go: go).fadeIn(0.2)

                LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: 4), spacing: 12) {
                    ForEach(Array([Panel.analyzer, .large, .uninstaller, .updates, .protection, .dev, .space, .firewall].enumerated()), id: \.element) { i, p in
                        HoverTile(action: { go(p) }) {
                            HStack(spacing: 11) {
                                Badge(icon: p.icon, color: p.color, size: 32)
                                Text(p.title).font(.system(size: 13, weight: .semibold)).lineLimit(2).minimumScaleFactor(0.85)
                                Spacer(minLength: 0)
                            }
                            .padding(.horizontal, 14)
                        }
                        .fadeIn(0.25 + Double(i) * 0.04)
                    }
                }
            }
            .padding(.horizontal, 28)
            .padding(.top, 36)
            .padding(.bottom, 28)
        }
        .onAppear {
            smart.analyze(memory: memory)
            measureTrash()
        }
        .onChange(of: junk.cleaning) { cleaning in
            if !cleaning { smart.analyze(memory: memory, force: true); measureTrash(force: true) }
        }
    }
}

// MARK: - Sozlamalar

@MainActor
final class SettingsModel: ObservableObject {
    @Published var whitelist: [String] = UserDefaults.standard.stringArray(forKey: "whitelist") ?? [] {
        didSet { UserDefaults.standard.set(whitelist, forKey: "whitelist") }
    }
    @Published var log = ""
    @Published var launchAtLogin: Bool = SMAppService.mainApp.status == .enabled
    @Published var loginError: String?

    func add() {
        if let u = pickFolder(), !whitelist.contains(u.path) { whitelist.append(u.path) }
    }
    func reloadLog() { log = History.read() }

    func setLaunchAtLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            loginError = nil
        } catch {
            loginError = error.localizedDescription
        }
        launchAtLogin = SMAppService.mainApp.status == .enabled
    }
}

struct SettingsView: View {
    @EnvironmentObject var model: SettingsModel
    @EnvironmentObject var smart: SmartModel
    @AppStorage("junkPermanent") private var junkPermanent = true
    @AppStorage("lang") private var lang = Lang.systemDefault.rawValue
    @AppStorage("keepInDock") private var keepInDock = false
    @AppStorage("animatedBackground") private var animatedBackground = false
    @AppStorage("menuBarPercent") private var menuBarPercent = false
    @State private var undoCount = UndoStore.count
    @State private var undoMessage: String?

    var version: String {
        (Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String) ?? "dev"
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                PageHeader(icon: "gearshape", title: T("Sozlamalar", "Settings", "Настройки"),
                           subtitle: "Max Clean \(version) · Apple Silicon")
                UpdateCard()
                Card {
                    HStack {
                        Label(T("Til", "Language", "Язык"), systemImage: "globe").font(.system(size: 15.5, weight: .semibold))
                        Spacer()
                        Picker("", selection: $lang) {
                            ForEach(Lang.allCases) { l in Text(l.title).tag(l.rawValue) }
                        }
                        .pickerStyle(.segmented)
                        .frame(width: 320)
                    }
                }
                Card {
                    VStack(alignment: .leading, spacing: 10) {
                        Label(T("Aqlli rejim", "Smart mode", "Умный режим"), systemImage: "wand.and.stars").font(.system(size: 15.5, weight: .semibold))
                        Toggle(T("Har hafta keşlar va loglarni avtomatik tozalaş", "Auto-clean caches and logs every week",
                                 "Автоочистка кэша и логов раз в неделю"), isOn: $smart.autoClean).toggleStyle(.switch)
                        Toggle(T("Disk tölganda ogohlantiriş (10 GB dan kam)", "Warn me when the disk is almost full (under 10 GB)",
                                 "Предупреждать, когда диск почти заполнен (меньше 10 ГБ)"), isOn: $smart.lowDiskAlert).toggleStyle(.switch)
                        Toggle(T("Dockʼda doim körsatiş (öçiq bölsa — oyna yopilganda faqat menyu panelida qoladi)",
                                 "Always show in Dock (off — lives in the menu bar when the window is closed)",
                                 "Всегда показывать в Dock (выкл. — после закрытия окна остаётся в строке меню)"),
                               isOn: $keepInDock).toggleStyle(.switch)
                        Toggle(T("Harakatlanuvçi fon (köproq CPU/GPU işlatadi)", "Animated background (uses more CPU/GPU)",
                                 "Анимированный фон (больше нагрузка на CPU/GPU)"),
                               isOn: $animatedBackground).toggleStyle(.switch)
                        Toggle(T("Kompyuter yoqilganda Max Cleanʼni işga tuşiriş", "Open Max Clean at login",
                                 "Запускать Max Clean при входе"),
                               isOn: Binding(get: { model.launchAtLogin }, set: { model.setLaunchAtLogin($0) }))
                            .toggleStyle(.switch)
                        if let e = model.loginError { Text(e).font(.system(size: 12.5)).foregroundColor(Theme.orange) }
                        Toggle(T("Fondagi oğir jarayonlar haqida ogohlantiriş (3 daqiqadan ortiq)",
                                 "Alert me about background apps hogging the CPU (3+ minutes)",
                                 "Предупреждать о фоновых процессах, нагружающих CPU (дольше 3 минут)"),
                               isOn: $smart.cpuAlerts).toggleStyle(.switch)
                        Toggle(T("Menyu panelida RAM foizini körsatiş", "Show RAM % in the menu bar", "Показывать % RAM в строке меню"),
                               isOn: $menuBarPercent).toggleStyle(.switch)
                            .onChange(of: menuBarPercent) { _ in AppModels.shared.statusTextChanged?() }
                        HStack {
                            Text(T("Aqlli tozalaş siz qoldirgan elementlarni eslab qoladi.",
                                   "Smart Clean remembers the items you chose to keep.",
                                   "Умная очистка запоминает элементы, которые вы оставили.")).font(.system(size: 12.5)).foregroundStyle(Theme.muted)
                            Spacer()
                            Button(T("Eslab qolinganlarni tozalaş", "Forget kept items", "Сбросить исключения")) { JunkModel.resetKeep() }
                                .buttonStyle(GhostButtonStyle())
                        }
                        if let a = smart.lastAuto {
                            Text(T("Oxirgi avtomatik tozalaş: \(a)", "Last auto-clean: \(a)", "Последняя автоочистка: \(a)"))
                                .font(.system(size: 12.5)).foregroundStyle(Theme.muted)
                        }
                    }
                }
                Card {
                    VStack(alignment: .leading, spacing: 8) {
                        Toggle(T("Keşlarni darhol butunlay öçiriş (Savatga emas)", "Delete caches permanently (skip the Trash)",
                                 "Удалять кэш сразу (минуя Корзину)"), isOn: $junkPermanent)
                            .toggleStyle(.switch)
                        Text(T("Katta fayllar, dublikatlar va ilovalar har doim Savatga yuboriladi — qaytarib oliş mumkin.",
                               "Large files, duplicates and apps always go to the Trash, so you can restore them.",
                               "Большие файлы, дубликаты и приложения всегда идут в Корзину — их можно вернуть."))
                            .font(.system(size: 12.5)).foregroundStyle(Theme.muted)
                    }
                }
                Card {
                    HStack {
                        Text(T("Töliq disk ruxsati", "Full Disk Access", "Полный доступ к диску")).font(.system(size: 15.5, weight: .semibold))
                        Spacer()
                        Text(Permissions.hasFullDiskAccess ? T("Berilgan ✓", "Granted ✓", "Есть ✓") : T("Berilmagan", "Not granted", "Нет"))
                            .foregroundColor(Permissions.hasFullDiskAccess ? Theme.green : Theme.orange)
                        Button(T("Oçiş", "Open", "Открыть")) { Permissions.openFullDiskAccess() }.buttonStyle(GhostButtonStyle())
                    }
                }
                Card {
                    VStack(alignment: .leading, spacing: 8) {
                        HStack {
                            Text(T("Oq röyxat — heç qaçon tegilmaydi", "Ignore list — never touched", "Исключения — никогда не трогать"))
                                .font(.system(size: 15.5, weight: .semibold))
                            Spacer()
                            Button(T("Papka qöşiş", "Add folder", "Добавить папку")) { model.add() }.buttonStyle(GhostButtonStyle())
                        }
                        if model.whitelist.isEmpty {
                            Text(T("Böş", "Empty", "Пусто")).foregroundStyle(Theme.muted)
                        }
                        ForEach(model.whitelist, id: \.self) { p in
                            HStack {
                                Image(systemName: "lock.fill").foregroundStyle(Theme.muted)
                                Text(p).lineLimit(1).truncationMode(.middle)
                                Spacer()
                                Button { model.whitelist.removeAll { $0 == p } } label: { Image(systemName: "xmark.circle") }
                                    .buttonStyle(.borderless)
                            }
                        }
                    }
                }
                Card {
                    VStack(alignment: .leading, spacing: 8) {
                        HStack {
                            Text(T("Tarix", "History", "История")).font(.system(size: 15.5, weight: .semibold))
                            if undoCount > 0 {
                                Button(T("Oxirgisini qaytariş (\(undoCount))", "Undo last (\(undoCount))", "Вернуть последнее (\(undoCount))")) {
                                    let n = UndoStore.restore()
                                    undoCount = UndoStore.count
                                    undoMessage = T("\(n) ta element joyiga qaytarildi", "\(n) items restored", "Восстановлено: \(n)")
                                    model.reloadLog()
                                }
                                .buttonStyle(GhostButtonStyle())
                            }
                            if let u = undoMessage { Text(u).font(.system(size: 12.5)).foregroundColor(Theme.green) }
                            Spacer()
                            Button(T("Yangilaş", "Refresh", "Обновить")) { model.reloadLog() }.buttonStyle(GhostButtonStyle())
                            Button(T("Tozalaş", "Clear", "Очистить")) { History.clear(); model.reloadLog() }.buttonStyle(GhostButtonStyle())
                        }
                        ScrollView {
                            Text(model.log.isEmpty ? T("Hali heç narsa öçirilmagan", "Nothing removed yet", "Пока ничего не удалено") : model.log)
                                .font(.system(size: 11, design: .monospaced))
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .textSelection(.enabled)
                        }
                        .frame(height: 200)
                    }
                }
            }
            .padding(24)
            .padding(.top, 12)
        }
        .onAppear { model.reloadLog() }
    }
}


// MARK: - Bosh sahifa kartalari

/// Disk: rangli chiziq — band, tozalasa bo'ladigan, snapshotlar (purgeable), bo'sh
struct StorageCard: View {
    @ObservedObject var memory: MemoryModel
    let junk: Int64
    let purgeable: Int64

    var body: some View {
        let total = max(memory.diskTotal, 1)
        let free = memory.diskFree
        let purge = min(max(purgeable, 0), max(0, total - free))
        let junkPart = min(max(junk, 0), max(0, total - free - purge))
        let used = max(0, total - free - purge - junkPart)
        let segs: [(String, Int64, Color)] = [
            (T("Band", "Used", "Занято"), used, Theme.accent),
            (T("Snapshotlar", "Snapshots", "Снимки"), purge, Color(red: 0.39, green: 0.40, blue: 0.95)),
            (T("Tozalasa böladi", "Cleanable", "Можно очистить"), junkPart, Theme.orange),
        ].filter { $0.1 > 0 }
        Card(padding: 22) {
            VStack(alignment: .leading, spacing: 14) {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Text("MACINTOSH HD").font(.system(size: 12, weight: .semibold)).tracking(0.4).foregroundStyle(Theme.muted)
                    Spacer()
                    Text(Format.bytes(free)).font(.system(size: 26, weight: .bold)).tracking(-0.5).numericTransition()
                    Text(T("böş / \(Format.bytes(total))", "free of \(Format.bytes(total))", "свободно из \(Format.bytes(total))"))
                        .font(.system(size: 13)).foregroundStyle(Theme.muted)
                }
                GeometryReader { g in
                    HStack(spacing: 2) {
                        ForEach(Array(segs.enumerated()), id: \.offset) { _, s in
                            Rectangle().fill(s.2).frame(width: max(3, g.size.width * CGFloat(Double(s.1) / Double(total))))
                        }
                        Rectangle().fill(Color.white.opacity(0.08))
                    }
                    .clipShape(Capsule())
                }
                .frame(height: 12)
                .animation(.easeInOut(duration: 0.5), value: free)
                HStack(spacing: 18) {
                    ForEach(Array(segs.enumerated()), id: \.offset) { _, s in legend(s.0, s.1, s.2) }
                    legend(T("Böş", "Free", "Свободно"), free, Color.white.opacity(0.25))
                    Spacer()
                }
            }
        }
    }

    func legend(_ t: String, _ v: Int64, _ c: Color) -> some View {
        HStack(spacing: 6) {
            RoundedRectangle(cornerRadius: 2.5).fill(c).frame(width: 9, height: 9)
            Text(t).font(.system(size: 12.5))
            Text(Format.bytes(v)).font(.system(size: 12.5)).foregroundStyle(Theme.muted)
        }
    }
}

struct StatCard: View {
    let title: String
    let value: String
    let unit: String
    let fraction: Double
    let color: Color
    let note: String

    var body: some View {
        Card {
            VStack(alignment: .leading, spacing: 8) {
                Text(title).font(.system(size: 12, weight: .semibold)).tracking(0.4).foregroundStyle(Theme.muted)
                HStack(alignment: .firstTextBaseline, spacing: 6) {
                    Text(value).font(.system(size: 24, weight: .bold)).numericTransition()
                    Text(unit).font(.system(size: 12.5)).foregroundStyle(Theme.muted).lineLimit(1)
                }
                Spacer(minLength: 0)
                GeometryReader { g in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.white.opacity(0.08))
                        Capsule().fill(color).frame(width: max(4, g.size.width * min(max(fraction, 0), 1)))
                    }
                }.frame(height: 5)
                Text(note).font(.system(size: 12)).foregroundStyle(color == Theme.orange ? Theme.orange : Theme.muted)
            }
            .frame(height: 96, alignment: .topLeading)
        }
    }
}


// MARK: - Bosh sahifa: iMac sahnasi

struct HeroSection: View {
    @ObservedObject var memory: MemoryModel
    @ObservedObject var junk: JunkModel
    let lastAuto: String?
    let scan: () -> Void

    var body: some View {
        VStack(spacing: 6) {
            HStack(alignment: .center, spacing: 40) {
                ZStack {
                    // Yumshoq pushti soya
                    Ellipse().fill(RadialGradient(colors: [Theme.orchid.opacity(0.45), .clear], center: .center, startRadius: 2, endRadius: 170))
                        .frame(width: 340, height: 46).offset(y: 196).blur(radius: 6)
                    IMacArt()
                    Sparkle(size: 9).offset(x: -210, y: -150)
                    Sparkle(size: 6).offset(x: 200, y: -120)
                    Sparkle(size: 8).offset(x: -235, y: 120)
                    Sparkle(size: 11).offset(x: 215, y: 150).opacity(0.6)
                }
                .frame(width: 460, height: 420)
                .scaleEffect(0.86)
                .frame(width: 400, height: 370)

                VStack(alignment: .leading, spacing: 0) {
                    HStack(spacing: 8) {
                        chip(Theme.green, T("RAM \(Int(memory.mem.fraction * 100))%", "RAM \(Int(memory.mem.fraction * 100))%", "RAM \(Int(memory.mem.fraction * 100))%"))
                        chip(Theme.orchid, T("\(Format.bytes(memory.diskFree)) böş", "\(Format.bytes(memory.diskFree)) free", "\(Format.bytes(memory.diskFree)) свободно"))
                        if junk.scannedOnce && junk.total > 0 {
                            chip(Theme.orange, T("\(Format.bytes(junk.total)) keraksiz", "\(Format.bytes(junk.total)) junk", "\(Format.bytes(junk.total)) мусора"))
                        }
                    }
                    .padding(.bottom, 22)
                    Text(T("Aqlli tekşiruv", "Smart Scan", "Умная проверка"))
                        .font(.system(size: 48, weight: .light)).tracking(-0.6)
                        .lineLimit(1).minimumScaleFactor(0.7)
                    Text(T("Macʼni bir bosişda tozalaydi, tezlaştiradi va himoya qiladi.",
                           "Cleans, speeds up and protects your Mac in one click.",
                           "Чистит, ускоряет и защищает Mac одним нажатием."))
                        .font(.system(size: 17)).foregroundStyle(Theme.muted).lineSpacing(3)
                        .fixedSize(horizontal: false, vertical: true)
                        .padding(.top, 12)
                    VStack(alignment: .leading, spacing: 18) {
                        feature("trash", T("Keraksiz fayllar", "Junk files", "Мусор"), T("Keş, loglar, Savat", "Caches, logs, Trash", "Кэш, логи, Корзина"))
                        feature("bolt.fill", T("Tezlikni oşiriş", "Speed up", "Ускорение"), T("RAM va fon jarayonlari", "RAM and background processes", "RAM и фоновые процессы"))
                        feature("checkmark.shield.fill", T("Xavfsizlik tekşiruvi", "Security check", "Проверка безопасности"),
                                T("Şubhali agentlar", "Suspicious agents", "Подозрительные агенты"))
                    }
                    .padding(.top, 30)
                }
                .frame(maxWidth: 440, alignment: .leading)
            }
            .frame(maxWidth: .infinity)

            HStack(alignment: .center) {
                    diskCard
                    Spacer(minLength: 16)
                    BigScanButton(title: T("Tekşiriş", "Scan", "Проверить"), busy: false, action: scan)
                    Spacer(minLength: 16)
                    VStack(alignment: .trailing, spacing: 3) {
                        if let lastAuto {
                            Text(T("Oxirgi avto-tozalaş: \(lastAuto)", "Last auto-clean: \(lastAuto)", "Последняя автоочистка: \(lastAuto)"))
                        }
                        Text(T("Heç narsa söramasdan öçirilmaydi", "Nothing is removed without asking", "Ничего не удаляется без спроса"))
                    }
                    .font(.system(size: 12.5)).foregroundStyle(Theme.muted)
                    .frame(width: 220, alignment: .trailing)
            }
            .frame(height: 210)
        }
    }

    var diskCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Macintosh HD").font(.system(size: 13, weight: .semibold))
                Spacer()
                Text(T("\(Format.bytes(memory.diskFree)) böş", "\(Format.bytes(memory.diskFree)) free", "\(Format.bytes(memory.diskFree)) свободно"))
                    .font(.system(size: 12.5)).foregroundStyle(Theme.muted)
            }
            GeometryReader { g in
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.white.opacity(0.15))
                    Capsule().fill(LinearGradient(colors: [.white, Theme.orchid], startPoint: .leading, endPoint: .trailing))
                        .frame(width: max(4, g.size.width * memory.diskFraction))
                }
            }.frame(height: 6)
        }
        .padding(16)
        .frame(width: 240)
        .background(RoundedRectangle(cornerRadius: 18, style: .continuous).fill(Theme.glassFill))
        .overlay(RoundedRectangle(cornerRadius: 18, style: .continuous).strokeBorder(Theme.stroke, lineWidth: 0.5))
    }

    func chip(_ c: Color, _ t: String) -> some View {
        HStack(spacing: 7) {
            Circle().fill(c).frame(width: 7, height: 7)
            Text(t).font(.system(size: 12.5)).lineLimit(1)
        }
        .padding(.horizontal, 12).padding(.vertical, 7)
        .background(Capsule().fill(Theme.glassFill))
        .overlay(Capsule().strokeBorder(Color.white.opacity(0.25), lineWidth: 0.5))
    }

    func feature(_ icon: String, _ t: String, _ sub: String) -> some View {
        HStack(spacing: 16) {
            Badge(icon: icon, size: 42)
            VStack(alignment: .leading, spacing: 2) {
                Text(t).font(.system(size: 17, weight: .medium))
                Text(sub).font(.system(size: 13)).foregroundStyle(Theme.muted)
            }
        }
    }
}

/// Yaltiroq 3D iMac — Max Clean belgisi
struct IMacArt: View {
    func c(_ r: Double, _ g: Double, _ b: Double) -> Color { Color(red: r, green: g, blue: b) }

    var body: some View {
        VStack(spacing: 0) {
            ZStack {
                RoundedRectangle(cornerRadius: 36, style: .continuous)
                    .fill(LinearGradient(colors: [c(0.96, 0.82, 1.0), c(0.91, 0.47, 0.98), c(0.75, 0.15, 0.83), c(0.53, 0.10, 0.56)],
                                         startPoint: .topLeading, endPoint: .bottomTrailing))
                RoundedRectangle(cornerRadius: 22, style: .continuous)
                    .fill(LinearGradient(colors: [.white.opacity(0.55), .white.opacity(0.08), c(0.47, 0, 0.55).opacity(0.25)],
                                         startPoint: .top, endPoint: .bottom))
                    .padding(EdgeInsets(top: 20, leading: 20, bottom: 50, trailing: 20))
                VStack(spacing: 6) {
                    Text("MAX").font(.system(size: 52, weight: .black)).tracking(7)
                    Text("CLEAN").font(.system(size: 22, weight: .bold)).tracking(12).opacity(0.92)
                }
                .foregroundColor(.white)
                .shadow(color: c(0.35, 0, 0.45).opacity(0.5), radius: 12, y: 4)
                .offset(y: -14)
            }
            .frame(width: 430, height: 280)
            .overlay(RoundedRectangle(cornerRadius: 36, style: .continuous)
                .strokeBorder(LinearGradient(colors: [.white.opacity(0.75), .white.opacity(0.0)], startPoint: .top, endPoint: .center), lineWidth: 2))
            .shadow(color: c(0.31, 0, 0.47).opacity(0.55), radius: 40, y: 28)
            .rotation3DEffect(.degrees(9), axis: (x: 1, y: 0, z: 0), perspective: 0.5)

            Trapezoid()
                .fill(LinearGradient(colors: [c(0.91, 0.89, 0.96), c(0.73, 0.68, 0.83)], startPoint: .top, endPoint: .bottom))
                .frame(width: 110, height: 78)
            Capsule()
                .fill(LinearGradient(colors: [c(0.95, 0.94, 0.98), c(0.66, 0.61, 0.78)], startPoint: .top, endPoint: .bottom))
                .frame(width: 170, height: 12)
                .shadow(color: c(0.16, 0, 0.27).opacity(0.5), radius: 14, y: 12)
        }
    }
}

struct Trapezoid: Shape {
    func path(in r: CGRect) -> Path {
        var p = Path()
        p.move(to: CGPoint(x: r.minX + r.width * 0.12, y: r.minY))
        p.addLine(to: CGPoint(x: r.maxX - r.width * 0.12, y: r.minY))
        p.addLine(to: CGPoint(x: r.maxX, y: r.maxY))
        p.addLine(to: CGPoint(x: r.minX, y: r.maxY))
        p.closeSubpath()
        return p
    }
}

struct Sparkle: View {
    var size: CGFloat = 8
    var body: some View {
        Circle()
            .fill(RadialGradient(colors: [.white.opacity(0.95), Theme.orchid.opacity(0)], center: .center, startRadius: 0, endRadius: size))
            .frame(width: size * 2, height: size * 2)
    }
}
