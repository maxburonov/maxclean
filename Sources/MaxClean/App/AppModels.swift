import SwiftUI
import AppKit
import Combine

/// Barcha modellar bitta joyda — asosiy oyna ham, menyu paneli ham bir xil holatni ko'radi.
@MainActor
final class AppModels: ObservableObject {
    static let shared = AppModels()

    let junk = JunkModel()
    let memory = MemoryModel()
    let large = LargeFilesModel()
    let dups = DuplicatesModel()
    let dev = DevModel()
    let uninstaller = UninstallerModel()
    let startup = StartupModel()
    let maintenance = MaintenanceModel()
    let space = SpaceModel()
    let settings = SettingsModel()
    let firewall = FirewallModel()
    let smart = SmartModel()
    let updates = UpdatesModel()
    let protection = ProtectionModel()
    let updater = AutoUpdater()
    let disk = DiskAnalyzerModel()
    let smartScan = SmartScanModel()
    let browsers = BrowsersModel()
    /// Menyu panelidagi matnni yangilash (sozlama o'zgarganda)
    var statusTextChanged: (() -> Void)?

    /// Menyu panelidan asosiy oynadagi bo'limni ochish uchun.
    @Published var requestedPanel: Panel?
    /// SwiftUI'ning openWindow amali (asosiy oyna yopilgandan keyin qayta ochish uchun).
    var openMain: (() -> Void)?

    static func isMainWindow(_ w: NSWindow) -> Bool {
        w.identifier?.rawValue.hasPrefix("main") == true
    }

    var keepInDock: Bool { UserDefaults.standard.bool(forKey: "keepInDock") }

    /// Kompyuter yoqilganda avtomatik ochilganmi (Dock'da turib olmasin uchun)
    static func launchedAtLogin() -> Bool {
        guard let ev = NSAppleEventManager.shared().currentAppleEvent,
              let d = ev.paramDescriptor(forKeyword: AEKeyword(0x70726474)) else { return false }   // 'prdt'
        return d.enumCodeValue == OSType(0x6C676974)                                               // 'lgit'
    }

    /// Login yoki jim-jit avto-yangilanishdan keyin ochilganda oyna va Dock belgisi ko'rinmasligi kerak
    static func quietLaunch() -> Bool {
        if launchedAtLogin() { return true }
        if let d = UserDefaults.standard.object(forKey: "silentRelaunch") as? Date {
            UserDefaults.standard.removeObject(forKey: "silentRelaunch")
            return Date().timeIntervalSince(d) < 300
        }
        return false
    }

    /// Yashirish tugaguncha oyna "key" bo'lsa ham Dock belgisi qaytib chiqmasin
    var quietHiding = false

    /// SwiftUI oynani biroz kechroq yaratadi — 10 soniyagacha urinib ko'ramiz
    func hideMainAtLogin(attempt: Int = 0) {
        guard !keepInDock, quietHiding else { quietHiding = false; return }
        let wins = NSApp.windows.filter { AppModels.isMainWindow($0) }
        if wins.isEmpty {
            if attempt < 40 { DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { self.hideMainAtLogin(attempt: attempt + 1) } }
            else { quietHiding = false }
            return
        }
        wins.forEach { $0.close() }
        NSApp.setActivationPolicy(.accessory)
        quietHiding = false
    }

    /// Oyna yig'ilganda (minimize) yoki ilova yashirilganda — oyna yopiladi, belgi Dock'dan yo'qoladi
    func dismissToMenuBar() {
        guard !keepInDock else { return }
        let wins = NSApp.windows.filter { AppModels.isMainWindow($0) }
        for w in wins { if w.isMiniaturized { w.deminiaturize(nil) }; w.close() }
        NSApp.setActivationPolicy(.accessory)
    }

    private var servicesStarted = false
    /// Fondagi ishlar (avto-tozalash, ogohlantirishlar) — faqat litsenziya bo'lsa
    func startLicensedServices() {
        guard !servicesStarted else { return }
        servicesStarted = true
        smart.startBackground()
    }

    func showMain(panel: Panel? = nil) {
        quietHiding = false
        NSApp.setActivationPolicy(.regular)
        if let w = NSApp.windows.first(where: { AppModels.isMainWindow($0) && ($0.isVisible || $0.isMiniaturized) }) {
            if w.isMiniaturized { w.deminiaturize(nil) }
            w.makeKeyAndOrderFront(nil)
        } else if let o = openMain {
            o()
        } else {
            // Oyna hali yaratilmagan (login'da yopilgan) — tizimdan «qayta ochish» so'raymiz, SwiftUI oynani yaratadi
            NSWorkspace.shared.openApplication(at: Bundle.main.bundleURL, configuration: NSWorkspace.OpenConfiguration())
        }
        NSApp.unhide(nil)
        NSApp.activate(ignoringOtherApps: true)
        if let panel { requestedPanel = panel }
    }

    /// Asosiy oyna yopilganda — Dock'dan yo'qolib, faqat menyu panelida qoladi.
    func mainWindowClosed() {
        guard !keepInDock else { return }
        // Boshqa ko'rinib turgan asosiy oyna bo'lmasa
        let others = NSApp.windows.filter { AppModels.isMainWindow($0) && $0.isVisible }
        if others.count <= 1 { NSApp.setActivationPolicy(.accessory) }
    }
}

// MARK: - App delegate: menyu paneli belgisi + Dock xatti-harakati

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSPopoverDelegate {
    private var statusItem: NSStatusItem?
    private let popover = NSPopover()
    private var lastClose = Date.distantPast
    private var observers: [NSObjectProtocol] = []
    private var cancellables: Set<AnyCancellable> = []

    func applicationDidFinishLaunching(_ notification: Notification) {
        Shield.denyDebugger()
        let m = AppModels.shared
        m.updater.startBackground()
        if LicenseModel.shared.isValid { m.startLicensedServices() }
        LicenseModel.shared.recheckIfNeeded()
        // Info.plist'da LSUIElement — Dock belgisi faqat oyna ochiq bo'lganda. Login'da oyna ham ochilmaydi.
        if AppModels.quietLaunch(), LicenseModel.shared.isValid, !m.keepInDock {
            m.quietHiding = true
            m.hideMainAtLogin()
        } else {
            NSApp.setActivationPolicy(.regular)
            NSApp.activate(ignoringOtherApps: true)
        }

        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let b = item.button {
            let img = NSImage(systemSymbolName: "display", accessibilityDescription: "Max Clean")
            img?.isTemplate = true
            b.image = img
            b.target = self
            b.action = #selector(togglePopover(_:))
            // Chap va o'ng tugma — ikkalasi ham panelni ochadi
            b.sendAction(on: [.leftMouseUp, .rightMouseUp])
        }
        statusItem = item

        // Ixtiyoriy: belgi yonida RAM foizi
        m.statusTextChanged = { [weak self] in self?.updateStatusText() }
        m.memory.$mem
            .receive(on: DispatchQueue.main)
            .sink { [weak self] mem in self?.updateStatusText(mem.fraction) }
            .store(in: &cancellables)

        popover.behavior = .transient
        popover.animates = true
        popover.appearance = NSAppearance(named: .darkAqua)
        popover.delegate = self
        let hc = NSHostingController(rootView: MenuBarRoot(close: { [weak self] in
            self?.popover.performClose(nil)
        }))
        hc.sizingOptions = .preferredContentSize
        popover.contentViewController = hc

        let nc = NotificationCenter.default
        observers.append(nc.addObserver(forName: NSWindow.willCloseNotification, object: nil, queue: .main) { note in
            let obj = note.object
            Task { @MainActor in
                guard let w = obj as? NSWindow, AppModels.isMainWindow(w) else { return }
                AppModels.shared.mainWindowClosed()
            }
        })
        observers.append(nc.addObserver(forName: NSWindow.didBecomeKeyNotification, object: nil, queue: .main) { note in
            let obj = note.object
            Task { @MainActor in
                guard let w = obj as? NSWindow, AppModels.isMainWindow(w), w.isVisible else { return }
                if AppModels.shared.quietHiding { return }
                if NSApp.activationPolicy() != .regular { NSApp.setActivationPolicy(.regular) }
            }
        })
        observers.append(nc.addObserver(forName: NSWindow.didMiniaturizeNotification, object: nil, queue: .main) { note in
            let obj = note.object
            Task { @MainActor in
                guard let w = obj as? NSWindow, AppModels.isMainWindow(w) else { return }
                try? await Task.sleep(nanoseconds: 350_000_000)   // yig'ilish animatsiyasi tugasin
                guard w.isMiniaturized else { return }            // bu orada Dock'dan qaytarilgan bo'lsa — tegmaymiz
                AppModels.shared.dismissToMenuBar()
            }
        })
        observers.append(nc.addObserver(forName: NSApplication.didHideNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in AppModels.shared.dismissToMenuBar() }
        })
    }

    func popoverDidClose(_ notification: Notification) { lastClose = Date() }

    private func updateStatusText(_ fraction: Double? = nil) {
        guard let item = statusItem, let b = item.button else { return }
        if UserDefaults.standard.bool(forKey: "menuBarPercent") {
            let pct = Int(((fraction ?? AppModels.shared.memory.mem.fraction) * 100).rounded())
            item.length = NSStatusItem.variableLength
            b.imagePosition = .imageLeading
            b.attributedTitle = NSAttributedString(
                string: " \(pct)%",
                attributes: [.font: NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .medium)])
        } else {
            if item.length == NSStatusItem.squareLength && b.title.isEmpty { return }
            b.title = ""
            b.imagePosition = .imageOnly
            item.length = NSStatusItem.squareLength
        }
    }

    @objc private func togglePopover(_ sender: NSStatusBarButton) {
        if popover.isShown { popover.performClose(sender); return }
        // Belgini bosib yopganda darhol qayta ochilib ketmasligi uchun
        guard Date().timeIntervalSince(lastClose) > 0.3 else { return }
        popover.show(relativeTo: sender.bounds, of: sender, preferredEdge: .minY)
        popover.contentViewController?.view.window?.makeKey()
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        guard !flag else { return true }
        let m = AppModels.shared
        if m.openMain != nil { m.showMain(); return false } // o'zimiz ochdik
        NSApp.setActivationPolicy(.regular)
        return true // SwiftUI oynani yaratsin
    }
}

// MARK: - Menyu paneli (popover)

struct MenuBarRoot: View {
    let close: () -> Void
    @AppStorage("lang") private var lang = Lang.systemDefault.rawValue

    @ObservedObject var license = LicenseModel.shared

    var body: some View {
        Group {
            if license.isValid {
                licensedPanel
            } else {
                VStack(spacing: 14) {
                    IMacArt().scaleEffect(0.32).frame(width: 150, height: 130)
                    Text(T("Max Clean faollaştirilmagan", "Max Clean is not activated", "Max Clean не активирован"))
                        .font(.system(size: 15, weight: .semibold))
                    Button(T("Faollaştiriş", "Activate", "Активировать")) { close(); AppModels.shared.showMain() }
                        .buttonStyle(GlowButtonStyle())
                }
                .padding(24)
                .frame(width: 320)
                .background(Theme.background)
                .preferredColorScheme(.dark)
            }
        }
    }

    var licensedPanel: some View {
        MenuBarPanel(close: close)
            .environmentObject(AppModels.shared.memory)
            .environmentObject(AppModels.shared.junk)
            .environmentObject(AppModels.shared.smart)
            .environmentObject(AppModels.shared.updater)
            .id(lang)
            .preferredColorScheme(.dark)
    }
}

struct MenuBarPanel: View {
    @EnvironmentObject var updater: AutoUpdater
    @EnvironmentObject var memory: MemoryModel
    @EnvironmentObject var junk: JunkModel
    @EnvironmentObject var smart: SmartModel
    let close: () -> Void

    private func open(_ p: Panel?) {
        close()
        AppModels.shared.showMain(panel: p)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
                // Sarlavha
                HStack(spacing: 10) {
                    Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 30, height: 30)
                    VStack(alignment: .leading, spacing: 0) {
                        Text("Max Clean").font(.system(size: 17, weight: .bold))
                        Text(T("Mac holati", "Mac status", "Состояние Mac")).font(.system(size: 12.5)).foregroundStyle(Theme.muted)
                    }
                    Spacer()
                    HealthBadge(score: smart.score, busy: smart.analyzing)
                }
                .fadeIn(0)

                // Halqalar
                HStack(spacing: 10) {
                    MiniStat {
                        Ring(progress: memory.diskFraction, title: T("Böş disk", "Free disk", "Свободно"),
                             value: Format.bytes(memory.diskFree), size: 92, lineWidth: 8,
                             warn: memory.diskFraction > 0.9)
                    }
                    MiniStat {
                        Ring(progress: memory.mem.fraction, title: "RAM",
                             value: Format.mem(memory.mem.used), size: 92, lineWidth: 8,
                             warn: memory.mem.fraction > 0.85)
                    }
                }
                .fadeIn(0.05)

                // CPU
                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        HStack(spacing: 6) { Glyph(icon: "cpu", size: 12); Text(T("CPU yuklama", "CPU load", "Нагрузка CPU")) }.font(.system(size: 12.5))
                        Spacer()
                        Text(String(format: "%.1f", memory.loadAvg)).font(.system(size: 12.5, weight: .semibold)).numericTransition()
                    }
                    SizeBar(fraction: memory.cpuFraction).animation(.easeInOut(duration: 0.6), value: memory.cpuFraction)
                }
                .padding(12)
                .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Theme.glassFill))
                .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Theme.stroke, lineWidth: 0.5))
                .fadeIn(0.1)

                // Tozalash
                HStack(spacing: 12) {
                    ZStack {
                        Circle().fill(Theme.accentGradient).frame(width: 40, height: 40)
                            .shadow(color: Theme.accent2.opacity(0.45), radius: 10)
                        if junk.scanning || junk.cleaning {
                            ProgressView().controlSize(.small).tint(.white)
                        } else {
                            Image(systemName: junk.scannedOnce ? "trash" : "sparkle.magnifyingglass")
                                .foregroundColor(.white)
                        }
                    }
                    VStack(alignment: .leading, spacing: 2) {
                        Text(junkTitle).font(.system(size: 14.5, weight: .semibold)).lineLimit(1).minimumScaleFactor(0.8).numericTransition()
                        Text(junkSubtitle).font(.system(size: 12.5)).foregroundStyle(Theme.muted).lineLimit(1).minimumScaleFactor(0.8)
                    }
                    Spacer()
                    Button(junk.scannedOnce && junk.selectedSize > 0 ? T("Tozalaş", "Clean", "Очистить") : T("Skanerlaş", "Scan", "Сканировать")) {
                        if junk.scannedOnce && junk.selectedSize > 0 { junk.clean() } else { junk.scan() }
                    }
                    .buttonStyle(GlowButtonStyle())
                    .disabled(junk.scanning || junk.cleaning)
                }
                .padding(12)
                .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Theme.glassFill))
                .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Theme.stroke, lineWidth: 0.5))
                .fadeIn(0.15)

                // Yangi versiya chiqqan bo'lsa
                if case .available(let v) = updater.state {
                    Button { open(.settings) } label: {
                        HStack(spacing: 10) {
                            Image(systemName: "arrow.down.circle.fill").foregroundColor(Theme.green)
                            Text(T("Max Clean \(v) çiqdi — yangilaş", "Max Clean \(v) is out — update",
                                   "Вышел Max Clean \(v) — обновить")).font(.system(size: 12.5, weight: .semibold))
                            Spacer()
                            Image(systemName: "chevron.right").font(.system(size: 12.5)).foregroundStyle(Theme.muted)
                        }
                        .padding(10)
                        .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Theme.green.opacity(0.12)))
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }

                // Eng muhim maslahat
                if let tip = smart.tips.first {
                    Button { open(tip.panel) } label: {
                        HStack(spacing: 10) {
                            Badge(icon: tip.icon, size: 30)
                                .overlay(alignment: .topTrailing) {
                                    if tip.level != .info {
                                        Circle().fill(tip.level == .critical ? Theme.red : Theme.orange).frame(width: 7, height: 7)
                                    }
                                }
                            VStack(alignment: .leading, spacing: 1) {
                                Text(tip.title).font(.system(size: 12.5, weight: .semibold))
                                Text(tip.detail).font(.system(size: 11.5)).foregroundStyle(Theme.muted).lineLimit(2)
                            }
                            Spacer()
                            Image(systemName: "chevron.right").font(.system(size: 12.5)).foregroundStyle(Theme.muted)
                        }
                        .padding(10)
                        .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Theme.glassFill))
                .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Theme.stroke, lineWidth: 0.5))
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .fadeIn(0.2)
                }

                // Tezkor amallar
                LazyVGrid(columns: [GridItem(.flexible(), spacing: 8), GridItem(.flexible(), spacing: 8)], spacing: 8) {
                    QuickAction(icon: "memorychip", title: T("RAM böşatiş", "Free RAM", "Освободить RAM")) {
                        close(); memory.freeRAM()
                    }
                    QuickAction(icon: "xmark.app", title: T("Ilovalar", "Uninstaller", "Приложения")) { open(.uninstaller) }
                    QuickAction(icon: "network.slash", title: T("Firewall", "Firewall", "Firewall")) { open(.firewall) }
                    QuickAction(icon: "circle.hexagongrid", title: T("Disk xaritasi", "Disk Map", "Карта диска")) { open(.space) }
                }
                .fadeIn(0.25)

                HStack {
                    Button { open(.dashboard) } label: {
                        Label(T("Max Cleanʼni oçiş", "Open Max Clean", "Открыть Max Clean"), systemImage: "macwindow")
                    }
                    .buttonStyle(GhostButtonStyle())
                    Spacer()
                    Button { open(.settings) } label: { Image(systemName: "gearshape") }
                        .buttonStyle(GhostButtonStyle())
                    Button { NSApp.terminate(nil) } label: { Image(systemName: "power") }
                        .buttonStyle(GhostButtonStyle())
                        .help(T("Çiqiş", "Quit", "Выход"))
                }
                .fadeIn(0.3)
            }
            .padding(16)
        .frame(width: 360)
        .background(Theme.background)   // fon o'lchamga ta'sir qilmaydi — kontent qirqilmaydi
        .onAppear { smart.analyze(memory: memory) }
    }

    var junkTitle: String {
        if junk.scanning { return T("Skanerlanmoqda… \(Int(junk.progress * 100))%", "Scanning… \(Int(junk.progress * 100))%", "Сканирование… \(Int(junk.progress * 100))%") }
        if junk.cleaning { return T("Tozalanmoqda…", "Cleaning…", "Очистка…") }
        if junk.scannedOnce { return T("\(Format.bytes(junk.total)) keraksiz", "\(Format.bytes(junk.total)) of junk", "\(Format.bytes(junk.total)) мусора") }
        return T("Tezkor tozalaş", "Quick clean", "Быстрая очистка")
    }

    var junkSubtitle: String {
        if junk.lastFreed > 0 {
            return T("Oxirgi: \(Format.bytes(junk.lastFreed)) böşatildi", "Last: \(Format.bytes(junk.lastFreed)) freed",
                     "Последняя: освобождено \(Format.bytes(junk.lastFreed))")
        }
        return T("Keş, log, Claude va Xcode", "Caches, logs, Claude & Xcode", "Кэш, логи, Claude и Xcode")
    }
}

struct MiniStat<Content: View>: View {
    let content: Content
    init(@ViewBuilder _ content: () -> Content) { self.content = content() }
    var body: some View {
        HStack { Spacer(); content; Spacer() }
            .padding(.vertical, 10)
            .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Theme.glassFill))
                .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Theme.stroke, lineWidth: 0.5))
    }
}

struct QuickAction: View {
    let icon: String
    let title: String
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                Glyph(icon: icon, size: 14).frame(width: 18)
                Text(title).font(.system(size: 12.5, weight: .medium)).lineLimit(1).minimumScaleFactor(0.8)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 10).padding(.vertical, 9)
            .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(hover ? AnyShapeStyle(Theme.cardHover) : AnyShapeStyle(Theme.glassFill)))
            .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous)
                .strokeBorder(Color.white.opacity(hover ? 0.4 : 0.2), lineWidth: 0.5))
            .scaleEffect(hover ? 1.02 : 1)
            .animation(.easeOut(duration: 0.15), value: hover)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}

struct HealthBadge: View {
    let score: Int
    let busy: Bool
    var color: Color { score >= 80 ? Theme.green : score >= 50 ? Theme.orange : Theme.red }
    var body: some View {
        HStack(spacing: 5) {
            if busy {
                ProgressView().controlSize(.mini)
            } else {
                Circle().fill(color).frame(width: 7, height: 7)
                Text("\(score)").font(.system(size: 12.5, weight: .bold)).numericTransition()
            }
        }
        .padding(.horizontal, 10).padding(.vertical, 4)
        .background(Capsule().fill(color.opacity(0.18)))
        .foregroundColor(color)
        .animation(.spring(), value: score)
    }
}
