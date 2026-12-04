import Foundation
import Security
import CryptoKit

// MARK: - Dastur butunligi: fayl o'zgartirilgan yoki boshqa imzo bilan qayta imzolangan bo'lsa — ishlamaydi

enum Shield {
    /// build.sh "Max Clean Dev" sertifikatining SHA-256 xeshini shu yerga yozadi.
    /// O'zgartirilmagan bo'lsa (mahalliy sinov build'i) — tekshiruv o'tkazib yuboriladi.
    static let certHash = "__MAX_CERT_SHA256__"

    static let intact: Bool = check()

    private static func check() -> Bool {
        if certHash.hasPrefix("__") { return true }
        // Apple Silicon imzosi buzilgan kodni umuman ishga tushirmaydi — demak dasturni o'zgartirgan odam
        // uni qayta imzolashi shart. Bizning sertifikatimizning maxfiy kaliti unda yo'q, shuning uchun
        // ishlayotgan kodni qaysi sertifikat imzolaganini tekshirish yetarli.
        // (Sertifikat muddati va paket resurslari tekshirilmaydi — muddat tugashi yoki tashqi diskdagi
        //  xizmat fayllari qonuniy foydalanuvchini qulflab qo'ymasligi uchun.)
        var me: SecCode?
        guard SecCodeCopySelf(SecCSFlags(rawValue: 0), &me) == errSecSuccess, let me else { return false }
        var code: SecStaticCode?
        guard SecCodeCopyStaticCode(me, SecCSFlags(rawValue: 0), &code) == errSecSuccess, let code else { return false }
        var info: CFDictionary?
        // 1<<1 — imzo ma'lumotlari (sertifikatlar)
        guard SecCodeCopySigningInformation(code, SecCSFlags(rawValue: 1 << 1), &info) == errSecSuccess,
              let dict = info as? [String: Any],
              let certs = dict[kSecCodeInfoCertificates as String] as? [SecCertificate],
              let leaf = certs.first else { return false }
        let der = SecCertificateCopyData(leaf) as Data
        let hash = SHA256.hash(data: der).map { String(format: "%02x", $0) }.joined()
        return hash == certHash.lowercased()
    }

    /// Release build'da dasturga debugger ulanishini taqiqlaydi
    static func denyDebugger() {
        #if !DEBUG
        typealias PtraceFn = @convention(c) (CInt, pid_t, UnsafeMutableRawPointer?, CInt) -> CInt
        guard let h = dlopen(nil, RTLD_NOW), let sym = dlsym(h, "ptrace") else { return }
        let ptrace = unsafeBitCast(sym, to: PtraceFn.self)
        _ = ptrace(31 /* PT_DENY_ATTACH */, 0, nil, 0)
        #endif
    }
}

/// Har bir tozalash/o'chirish amali oldidan mustaqil tekshiruv:
/// litsenziya faylining imzosi qaytadan tekshiriladi va dastur butunligi ko'riladi.
func maxLicensed() -> Bool {
    guard LicenseConfig.enabled else { return true }
    guard Shield.intact, let s = LicenseCore.load(), let p = LicenseCore.verify(s) else { return false }
    return !p.isExpired
}
