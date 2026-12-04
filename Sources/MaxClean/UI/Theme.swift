import SwiftUI
import AppKit

enum Theme {
    // Premium grafit fon — rang faqat urg'u uchun
    static let bgTop = Color(red: 0.090, green: 0.090, blue: 0.112)
    static let bgMid = Color(red: 0.066, green: 0.066, blue: 0.084)
    static let bgBottom = Color(red: 0.047, green: 0.047, blue: 0.060)
    static let sidebar = Color.white.opacity(0.045)
    static let accent = Color(red: 0.24, green: 0.55, blue: 1.0)      // Max Clean ko'k
    static let accent2 = Color(red: 0.22, green: 0.84, blue: 0.91)    // firuza
    static let green = Color(red: 0.19, green: 0.82, blue: 0.35)      // macOS yashil
    static let orange = Color(red: 1.0, green: 0.62, blue: 0.04)
    static let red = Color(red: 1.0, green: 0.27, blue: 0.23)
    static let ink = Color(red: 0.07, green: 0.07, blue: 0.08)
    static let card = Color.white.opacity(0.055)
    static let cardHover = Color.white.opacity(0.085)
    static let stroke = Color.white.opacity(0.09)
    static let muted = Color.white.opacity(0.56)

    static var background: some View {
        ZStack {
            LinearGradient(colors: [bgTop, bgMid, bgBottom], startPoint: .top, endPoint: .bottom)
            RadialGradient(colors: [accent.opacity(0.10), .clear], center: .topTrailing, startRadius: 10, endRadius: 700)
        }
    }

    static var accentGradient: LinearGradient {
        LinearGradient(colors: [accent, accent2], startPoint: .topLeading, endPoint: .bottomTrailing)
    }
}

/// macOS 26 uslubidagi tekis rangli belgi
struct Badge: View {
    let icon: String
    let color: Color
    var size: CGFloat = 24
    var body: some View {
        RoundedRectangle(cornerRadius: size * 0.27, style: .continuous)
            .fill(color)
            .frame(width: size, height: size)
            .overlay(Image(systemName: icon)
                .font(.system(size: size * 0.5, weight: .semibold))
                .foregroundStyle(.white))
    }
}

struct Card<Content: View>: View {
    let content: Content
    var padding: CGFloat = 18
    init(padding: CGFloat = 18, @ViewBuilder _ content: () -> Content) {
        self.padding = padding
        self.content = content()
    }
    var body: some View {
        content
            .padding(padding)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 20, style: .continuous).fill(Theme.card))
            .overlay(RoundedRectangle(cornerRadius: 20, style: .continuous).strokeBorder(Theme.stroke, lineWidth: 0.5))
    }
}

/// Asosiy tugma: oq kapsula, to'q matn (macOS 26)
struct GlowButtonStyle: ButtonStyle {
    @Environment(\.isEnabled) private var enabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 13.5, weight: .semibold))
            .foregroundColor(Theme.ink)
            .lineLimit(1)
            .padding(.horizontal, 20)
            .padding(.vertical, 9)
            .background(Capsule().fill(Color.white.opacity(configuration.isPressed ? 0.82 : 0.96)))
            .shadow(color: .black.opacity(0.25), radius: 8, y: 3)
            .opacity(enabled ? 1 : 0.4)
            .scaleEffect(configuration.isPressed ? 0.97 : 1)
            .animation(.easeOut(duration: 0.12), value: configuration.isPressed)
    }
}

struct GhostButtonStyle: ButtonStyle {
    @Environment(\.isEnabled) private var enabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12.5, weight: .medium))
            .foregroundColor(.white.opacity(0.92))
            .lineLimit(1)
            .padding(.horizontal, 14)
            .padding(.vertical, 7)
            .background(Capsule().fill(Color.white.opacity(configuration.isPressed ? 0.16 : 0.09)))
            .overlay(Capsule().strokeBorder(Color.white.opacity(0.14), lineWidth: 0.5))
            .opacity(enabled ? 1 : 0.4)
    }
}

struct PageHeader<Trailing: View>: View {
    let icon: String
    let title: String
    let subtitle: String
    let trailing: Trailing

    init(icon: String, title: String, subtitle: String, @ViewBuilder trailing: () -> Trailing) {
        self.icon = icon; self.title = title; self.subtitle = subtitle; self.trailing = trailing()
    }

    var color: Color { Panel.allCases.first { $0.icon == icon }?.color ?? Theme.accent }

    var body: some View {
        HStack(alignment: .center, spacing: 16) {
            Badge(icon: icon, color: color, size: 52)
            VStack(alignment: .leading, spacing: 3) {
                Text(title).font(.system(size: 28, weight: .bold)).tracking(-0.6)
                Text(subtitle).font(.system(size: 13.5)).foregroundStyle(Theme.muted).lineLimit(2)
            }
            Spacer()
            trailing
        }
        .padding(.bottom, 8)
    }
}

extension PageHeader where Trailing == EmptyView {
    init(icon: String, title: String, subtitle: String) {
        self.init(icon: icon, title: title, subtitle: subtitle) { EmptyView() }
    }
}

struct Ring: View {
    var progress: Double
    var title: String
    var value: String
    var size: CGFloat = 140
    var lineWidth: CGFloat = 12
    var warn: Bool = false

    var body: some View {
        VStack(spacing: 8) {
            ZStack {
                Circle().stroke(Color.white.opacity(0.08), lineWidth: lineWidth)
                Circle()
                    .trim(from: 0, to: max(0.001, min(progress, 1)))
                    .stroke(warn ? Theme.orange : Theme.accent, style: StrokeStyle(lineWidth: lineWidth, lineCap: .round))
                    .rotationEffect(.degrees(-90))
                    .animation(.easeInOut(duration: 0.6), value: progress)
                VStack(spacing: 2) {
                    Text(value).font(.system(size: size * 0.13, weight: .bold))
                        .lineLimit(1).minimumScaleFactor(0.6)
                    Text("\(Int((progress * 100).rounded()))%").font(.caption).foregroundStyle(.secondary)
                }
                .padding(.horizontal, lineWidth + 6)
            }
            .frame(width: size, height: size)
            Text(title).font(.subheadline).foregroundStyle(.secondary)
        }
    }
}

/// CleanMyMac uslubidagi katta dumaloq tugma.
struct BigScanButton: View {
    let title: String
    let busy: Bool
    let action: () -> Void
    @State private var pulse = false
    @State private var hover = false
    @State private var spin = false

    var body: some View {
        Button(action: action) {
            ZStack {
                Circle()
                    .trim(from: 0, to: 0.22)
                    .stroke(Color.white.opacity(0.55), style: StrokeStyle(lineWidth: 2, lineCap: .round))
                    .frame(width: 190, height: 190)
                    .rotationEffect(.degrees(spin ? 360 : 0))
                    .opacity(hover ? 1 : 0)
                Circle()
                    .stroke(Theme.accent.opacity(0.5), lineWidth: 1.5)
                    .frame(width: 196, height: 196)
                    .scaleEffect(pulse ? 1.12 : 0.96)
                    .opacity(pulse ? 0 : 0.7)
                Circle()
                    .strokeBorder(Color.white.opacity(0.10), lineWidth: 1)
                    .frame(width: 178, height: 178)
                Circle()
                    .fill(RadialGradient(colors: [Color(red: 0.45, green: 0.70, blue: 1.0), Theme.accent, Color(red: 0.13, green: 0.36, blue: 0.86)],
                                         center: UnitPoint(x: 0.5, y: 0.28), startRadius: 4, endRadius: 110))
                    .frame(width: 156, height: 156)
                    .overlay(Circle().strokeBorder(LinearGradient(colors: [.white.opacity(0.55), .white.opacity(0.05)],
                                                                  startPoint: .top, endPoint: .bottom), lineWidth: 1))
                    .shadow(color: Theme.accent.opacity(hover ? 0.55 : 0.35), radius: hover ? 34 : 24, y: 10)
                if busy {
                    ProgressView().controlSize(.large).tint(.white)
                } else {
                    Text(title).font(.system(size: 19, weight: .semibold)).foregroundColor(.white)
                }
            }
            .scaleEffect(hover ? 1.03 : 1)
            .animation(.spring(response: 0.3, dampingFraction: 0.7), value: hover)
        }
        .buttonStyle(.plain)
        .disabled(busy)
        .onHover { h in
            hover = h
            // Halqa va "puls" faqat sichqoncha ustida turganda aylanadi — bo'sh turganda CPU 0%
            if h {
                withAnimation(.easeOut(duration: 1.8).repeatForever(autoreverses: false)) { pulse = true }
                withAnimation(.linear(duration: 6).repeatForever(autoreverses: false)) { spin = true }
            } else {
                var t = Transaction()
                t.disablesAnimations = true
                withTransaction(t) { spin = false }
                withAnimation(.easeOut(duration: 0.4)) { pulse = false }
            }
        }
    }
}

/// Skanerlash jarayoni — foizli halqa.
struct ScanProgressRing: View {
    let progress: Double
    @State private var spin = false
    var body: some View {
        ZStack {
            Circle().stroke(Color.white.opacity(0.08), lineWidth: 10)
            Circle()
                .trim(from: 0, to: max(0.02, progress))
                .stroke(Theme.accent, style: StrokeStyle(lineWidth: 10, lineCap: .round))
                .rotationEffect(.degrees(-90))
                .animation(.easeInOut(duration: 0.3), value: progress)
            Circle()
                .trim(from: 0, to: 0.12)
                .stroke(Color.white.opacity(0.5), style: StrokeStyle(lineWidth: 2, lineCap: .round))
                .frame(width: 196, height: 196)
                .rotationEffect(.degrees(spin ? 360 : 0))
            Text("\(Int(progress * 100))%")
                .font(.system(size: 34, weight: .bold))
        }
        .frame(width: 170, height: 170)
        .onAppear { withAnimation(.linear(duration: 1.2).repeatForever(autoreverses: false)) { spin = true } }
    }
}

struct SizeBar: View {
    let fraction: Double
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(Color.white.opacity(0.07))
                Capsule().fill(Theme.accent).frame(width: max(4, g.size.width * min(max(fraction, 0), 1)))
            }
        }
        .frame(height: 6)
    }
}

struct EmptyState: View {
    let icon: String
    let text: String
    var body: some View {
        VStack(spacing: 12) {
            ZStack {
                Circle().fill(Color.white.opacity(0.06)).frame(width: 96, height: 96)
                Image(systemName: icon).font(.system(size: 38, weight: .light)).foregroundStyle(Theme.muted)
            }
            Text(text).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(40)
    }
}

/// Fayl qatori: belgi, nom, yo'l, hajm, "Finder'da ko'rsatish".
struct FileRow: View {
    let entry: FileEntry
    let toggle: () -> Void
    var showDate = true
    @State private var hover = false

    var body: some View {
        HStack(spacing: 10) {
            Toggle("", isOn: Binding(get: { entry.selected }, set: { _ in toggle() }))
                .toggleStyle(.checkbox).labelsHidden()
            Image(nsImage: IconCache.icon(entry.url.path))
                .resizable().frame(width: 22, height: 22)
            VStack(alignment: .leading, spacing: 1) {
                Text(entry.name).lineLimit(1).truncationMode(.middle)
                Text(entry.note ?? entry.url.deletingLastPathComponent().path)
                    .font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
            }
            Spacer()
            if let hint = entry.hint {
                Label(hint, systemImage: "lightbulb")
                    .font(.caption2)
                    .lineLimit(1)
                    .padding(.horizontal, 8).padding(.vertical, 3)
                    .background(Capsule().fill(Theme.accent.opacity(0.15)))
                    .foregroundColor(Theme.accent)
                    .help(hint)
            }
            if showDate, entry.modified != nil {
                Text(Format.relative(entry.modified)).font(.caption).foregroundStyle(.secondary)
            }
            Text(Format.bytes(entry.size)).font(.system(.body).weight(.medium))
                .monospacedDigit().frame(width: 90, alignment: .trailing)
            Button { QuickLook.preview(entry.url) } label: { Image(systemName: "eye") }
                .buttonStyle(.borderless)
                .opacity(hover ? 1 : 0.35)
                .help(T("Ko'rib chiqish (Quick Look)", "Preview (Quick Look)", "Просмотр (Quick Look)"))
            Button { FS.reveal(entry.url) } label: { Image(systemName: "magnifyingglass") }
                .buttonStyle(.borderless)
                .opacity(hover ? 1 : 0.35)
                .help(T("Finder'da ko'rsatish", "Show in Finder", "Показать в Finder"))
        }
        .padding(.vertical, 4)
        .padding(.horizontal, 6)
        .background(RoundedRectangle(cornerRadius: 8).fill(hover ? Color.white.opacity(0.05) : .clear))
        .onHover { hover = $0 }
    }
}

/// Belgilar keshi — NSWorkspace.icon har safar diskka murojaat qilmasligi uchun.
enum IconCache {
    private static let cache = NSCache<NSString, NSImage>()
    static func icon(_ path: String) -> NSImage {
        if let i = cache.object(forKey: path as NSString) { return i }
        let i = NSWorkspace.shared.icon(forFile: path)
        i.size = NSSize(width: 32, height: 32)
        cache.setObject(i, forKey: path as NSString)
        return i
    }
}

struct BottomBar<Content: View>: View {
    let content: Content
    init(@ViewBuilder _ content: () -> Content) { self.content = content() }
    var body: some View {
        HStack { content }
            .padding(.horizontal, 18).padding(.vertical, 12)
            .background(.ultraThinMaterial)
            .clipShape(Capsule())
            .overlay(Capsule().strokeBorder(Color.white.opacity(0.14), lineWidth: 0.5))
            .shadow(color: .black.opacity(0.3), radius: 16, y: 6)
    }
}

/// Hover'da ko'tariladigan karta-tugma (bosh sahifa plitkalari).
struct HoverTile<Content: View>: View {
    let action: () -> Void
    let content: Content
    @State private var hover = false
    init(action: @escaping () -> Void, @ViewBuilder _ content: () -> Content) {
        self.action = action; self.content = content()
    }
    var body: some View {
        Button(action: action) {
            content
                .frame(maxWidth: .infinity, minHeight: 64, alignment: .leading)
                .background(RoundedRectangle(cornerRadius: 18, style: .continuous).fill(hover ? Theme.cardHover : Theme.card))
                .overlay(RoundedRectangle(cornerRadius: 18, style: .continuous)
                    .strokeBorder(hover ? Color.white.opacity(0.22) : Theme.stroke, lineWidth: 0.5))
                .scaleEffect(hover ? 1.015 : 1)
                .animation(.easeOut(duration: 0.15), value: hover)
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}


// MARK: - Animatsiyalar

/// Sekin suzib yuradigan rangli "nur" fon (CleanMyMac uslubida). Blur bir marta chiziladi,
/// faqat siljish animatsiya qilinadi — GPU uchun yengil.
struct AnimatedBackground: View {
    var compact = false
    @State private var move = false
    @AppStorage("animatedBackground") private var animated = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private func glow(_ c: Color, _ d: CGFloat) -> some View {
        let k: CGFloat = compact ? 0.5 : 1
        return Circle()
            .fill(RadialGradient(colors: [c, c.opacity(0)], center: .center, startRadius: 0, endRadius: d * k / 2))
            .frame(width: d * k, height: d * k)
    }

    var body: some View {
        let k: CGFloat = compact ? 0.5 : 1
        let o1 = CGSize(width: (move ? 170 : 300) * k, height: (move ? -200 : -60) * k)
        let o2 = CGSize(width: (move ? -260 : -110) * k, height: (move ? 240 : 110) * k)
        let o3 = CGSize(width: (move ? 60 : -90) * k, height: (move ? 80 : 220) * k)
        return ZStack {
            LinearGradient(colors: [Theme.bgTop, Theme.bgMid, Theme.bgBottom], startPoint: .topLeading, endPoint: .bottomTrailing)
            // Blur o'rniga radial gradient — ko'rinishi bir xil, chizish deyarli bepul
            glow(Theme.accent.opacity(0.11), 820).offset(o1)
            glow(Theme.accent2.opacity(0.05), 700).offset(o2)
            glow(Color(red: 0.42, green: 0.36, blue: 1.0).opacity(0.04), 560).offset(o3)
        }
        .clipped()
        .ignoresSafeArea()
        .onAppear { updateMotion() }
        .onChange(of: animated) { _ in updateMotion() }
    }

    private func updateMotion() {
        // To'xtovsiz animatsiya faqat sozlamada yoqilsa (standart: o'chiq — CPU tejaladi)
        if animated && !reduceMotion {
            withAnimation(.easeInOut(duration: 14).repeatForever(autoreverses: true)) { move = true }
        } else {
            withAnimation(.easeInOut(duration: 0.6)) { move = false }
        }
    }
}

/// Paydo bo'lish: pastdan yengil ko'tarilib, ko'rinadi.
struct FadeIn: ViewModifier {
    let delay: Double
    @State private var shown = false
    func body(content: Content) -> some View {
        content
            .opacity(shown ? 1 : 0)
            .offset(y: shown ? 0 : 14)
            .scaleEffect(shown ? 1 : 0.98)
            .onAppear {
                withAnimation(.spring(response: 0.5, dampingFraction: 0.85).delay(delay)) { shown = true }
            }
    }
}

extension View {
    func fadeIn(_ delay: Double = 0) -> some View { modifier(FadeIn(delay: delay)) }

    /// Raqamlar o'zgarganda silliq aylanish (macOS 14+).
    @ViewBuilder func numericTransition() -> some View {
        if #available(macOS 14.0, *) {
            self.contentTransition(.numericText())
        } else {
            self
        }
    }
}

/// Tozalashdan keyingi "muvaffaqiyat" portlashi.
struct SuccessBurst: View {
    @State private var go = false
    var body: some View {
        ZStack {
            ForEach(0..<16, id: \.self) { i in
                Circle()
                    .fill(i % 2 == 0 ? Theme.accent : Theme.accent2)
                    .frame(width: i % 3 == 0 ? 10 : 7, height: i % 3 == 0 ? 10 : 7)
                    .offset(y: go ? -(100 + CGFloat(i % 4) * 14) : 0)
                    .rotationEffect(.degrees(Double(i) / 16 * 360))
                    .opacity(go ? 0 : 1)
            }
            Circle().fill(Theme.green.opacity(0.16)).frame(width: 152, height: 152)
                .scaleEffect(go ? 1 : 0.3)
            Circle().stroke(Theme.green.opacity(0.6), lineWidth: 3).frame(width: 152, height: 152)
                .scaleEffect(go ? 1 : 0.3)
            Image(systemName: "checkmark")
                .font(.system(size: 60, weight: .bold))
                .foregroundColor(Theme.green)
                .scaleEffect(go ? 1 : 0.2)
                .rotationEffect(.degrees(go ? 0 : -30))
        }
        .frame(width: 200, height: 200)
        .onAppear {
            withAnimation(.spring(response: 0.7, dampingFraction: 0.55)) { go = true }
        }
    }
}


/// Quick Look oynasida ko'rsatish (o'chirishdan oldin faylni ko'rib olish uchun).
enum QuickLook {
    static func preview(_ url: URL) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/qlmanage")
        p.arguments = ["-p", url.path]
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        try? p.run()
    }
}
