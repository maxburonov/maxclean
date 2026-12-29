using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MaxClean
{
    /// Ed25519 imzosini tekshirish (RFC 8032). .NET Framework'da tayyori yo'q. Maxfiy ma'lumot ishlatilmaydi.
    static class Ed25519
    {
        static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
        static readonly BigInteger Q = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");
        static readonly BigInteger D = M(-121665 * Inv(121666));
        static readonly BigInteger SqrtM1 = BigInteger.ModPow(2, (P - 1) / 4, P);

        struct Pt { public BigInteger X, Y, Z, T; }
        static readonly Pt B = Decode(BaseY()).Value;

        static BigInteger M(BigInteger a) { a %= P; return a.Sign < 0 ? a + P : a; }
        static BigInteger Inv(BigInteger a) => BigInteger.ModPow(M(a), P - 2, P);
        static byte[] BaseY() { var b = Enumerable.Repeat((byte)0x66, 32).ToArray(); b[0] = 0x58; return b; }
        static BigInteger LE(byte[] b) => new BigInteger(b.Concat(new byte[] { 0 }).ToArray());

        static Pt Add(Pt a, Pt b)
        {
            var A = M((a.Y - a.X) * (b.Y - b.X)); var BB = M((a.Y + a.X) * (b.Y + b.X));
            var C = M(2 * a.T * M(b.T * D)); var DD = M(2 * a.Z * b.Z);
            var E = BB - A; var F = DD - C; var G = DD + C; var H = BB + A;
            return new Pt { X = M(E * F), Y = M(G * H), T = M(E * H), Z = M(F * G) };
        }
        static Pt Mul(Pt p, BigInteger s)
        {
            var r = new Pt { X = 0, Y = 1, Z = 1, T = 0 };
            for (; s > 0; s >>= 1) { if (!s.IsEven) r = Add(r, p); p = Add(p, p); }
            return r;
        }
        static Pt? Decode(byte[] enc)
        {
            var b = (byte[])enc.Clone(); bool sign = (b[31] & 0x80) != 0; b[31] &= 0x7f;
            var y = LE(b); if (y >= P) return null;
            var x2 = M((y * y - 1) * Inv(D * y * y + 1));
            var x = BigInteger.ModPow(x2, (P + 3) / 8, P);
            if (M(x * x - x2) != 0) x = M(x * SqrtM1);
            if (M(x * x - x2) != 0) return null;
            if (x.IsZero && sign) return null;
            if (!x.IsEven != sign) x = P - x;
            return new Pt { X = x, Y = y, Z = 1, T = M(x * y) };
        }

        public static bool Verify(byte[] sig, byte[] msg, byte[] pub)
        {
            if (sig.Length != 64 || pub.Length != 32) return false;
            var rb = sig.Take(32).ToArray(); var s = LE(sig.Skip(32).ToArray());
            if (s >= Q) return false;
            var a = Decode(pub); var r = Decode(rb);
            if (a == null || r == null) return false;
            byte[] h; using (var sha = SHA512.Create()) h = sha.ComputeHash(rb.Concat(pub).Concat(msg).ToArray());
            var l = Mul(B, s); var rr = Add(r.Value, Mul(a.Value, LE(h) % Q));
            return M(l.X * rr.Z - rr.X * l.Z) == 0 && M(l.Y * rr.Z - rr.Y * l.Z) == 0;
        }
    }

    class Payload
    {
        public string k { get; set; } public string p { get; set; } public string m { get; set; } public string n { get; set; }
        public long t { get; set; } public long? e { get; set; }
        public bool Expired => (e ?? 0) > 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() > e;
    }

    /// Mac versiyasi bilan bitta server va bitta kalit formati: kalit birinchi kompyuterga bog'lanadi
    static class License
    {
        const string Server = "https://kalit.maxsoft.workers.dev";
        const string PublicKey = "kWVgG3aJeIiGqN+WNHz2C4P9+ZbK5gIn/AqJhy5SLLY=";
        const string Product = "maxclean";
        static string FilePath => Path.Combine(Dirs.App, "license.key");
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        public static Payload Current { get; private set; }
        public static string Error;
        public static bool Valid => Current != null && !Current.Expired;

        public static readonly string MachineId = GetMachineId();
        static string GetMachineId()
        {
            string id = "";
            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography")) id = k?.GetValue("MachineGuid") as string ?? "";
            }
            catch { }
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes("max:" + id)).Select(x => x.ToString("x2")));
        }

        static byte[] B64Url(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '='));
        }

        public static Payload Verify(string license, string machine)
        {
            try
            {
                var parts = license.Trim().Split('.');
                if (parts.Length != 2) return null;
                var body = B64Url(parts[0]);
                if (!Ed25519.Verify(B64Url(parts[1]), body, Convert.FromBase64String(PublicKey))) return null;
                var p = Json.Deserialize<Payload>(Encoding.UTF8.GetString(body));
                return p.p == Product && p.m == machine ? p : null;
            }
            catch { return null; }
        }

        public static void Load()
        {
            try { if (File.Exists(FilePath)) Current = Verify(File.ReadAllText(FilePath), MachineId); } catch { }
            if (Current?.Expired == true) Error = Message("expired");
        }

        static async Task<Dictionary<string, object>> Post(string path, object body, int seconds)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(Server + path);
            req.Method = "POST"; req.ContentType = "application/json"; req.UserAgent = "MaxClean-Windows";
            var data = Encoding.UTF8.GetBytes(Json.Serialize(body));
            var work = Task.Run(async () =>
            {
                using (var s = await req.GetRequestStreamAsync()) await s.WriteAsync(data, 0, data.Length);
                WebResponse resp;
                try { resp = await req.GetResponseAsync(); }
                catch (WebException e) when (e.Response != null) { resp = e.Response; }
                using (resp) using (var r = new StreamReader(resp.GetResponseStream()))
                    return Json.Deserialize<Dictionary<string, object>>(await r.ReadToEndAsync());
            });
            if (await Task.WhenAny(work, Task.Delay(seconds * 1000)) != work)
            {
                req.Abort();
                _ = work.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException();
            }
            return await work;
        }

        static object Val(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) ? v : null;

        public static async Task<bool> Activate(string key, bool silent = false)
        {
            try
            {
                var o = await Post("/v1/activate", new { key = key.Trim(), product = Product, machine = MachineId, host = Environment.MachineName }, 20);
                if (Val(o, "license") is string lic && Verify(lic, MachineId) is Payload p && !p.Expired)
                {
                    File.WriteAllText(FilePath, lic);
                    Current = p; Error = null;
                    return true;
                }
                if (!silent) Error = Message(Val(o, "error") as string);
            }
            catch
            {
                if (!silent) Error = L.T("Internetga ulanib bölmadi. Ulanişni tekşirib, qayta urinib köring.",
                    "Couldn't reach the server. Check your internet and try again.", "Нет связи с сервером. Проверьте интернет и попробуйте снова.");
            }
            return false;
        }

        /// Har 3 kunda bir marta: kalit bekor qilinganmi? Internet bo'lmasa ishlashda davom etadi.
        public static async Task Recheck()
        {
            var p = Current; if (p == null) return;
            long.TryParse(Settings.Get("licenseChecked"), out long last);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!p.Expired && now - last < 3 * 86400) return;
            try
            {
                var o = await Post("/v1/check", new { key = p.k, machine = p.m }, 15);
                if (Val(o, "revoked") is true && !(Val(o, "missing") is true))
                {
                    File.Delete(FilePath); Current = null;
                    Error = Message(Val(o, "expired") is true ? "expired" : "revoked");
                }
                else if (Val(o, "ok") is true)
                {
                    Settings.Set("licenseChecked", now.ToString());
                    if (Convert.ToInt64(Val(o, "expires") ?? 0L) / 1000 != (p.e ?? 0)) await Activate(p.k, true);
                }
            }
            catch { }
        }

        static string Message(string code)
        {
            switch (code)
            {
                case "not-found": return L.T("Bunday kalit topilmadi. Kalitni töğri kiritganingizni tekşiring.", "Key not found. Please check it.", "Ключ не найден. Проверьте его.");
                case "used": return L.T("Bu kalit boşqa kompyuterda faollaştirilgan.", "This key is already activated on another computer.", "Этот ключ уже активирован на другом компьютере.");
                case "expired": return L.T("Bu kalitning muddati tugagan. Yangi kalit oling.", "This key has expired. Please get a new key.", "Срок действия ключа истёк. Получите новый ключ.");
                case "revoked": return L.T("Bu kalit bekor qilingan.", "This key has been revoked.", "Этот ключ отозван.");
                case "wrong-product": return L.T("Bu kalit boşqa Max dasturi uçun.", "This key is for another Max app.", "Этот ключ для другого приложения Max.");
                default: return L.T("Faollaştirib bölmadi. Keyinroq urinib köring.", "Activation failed. Try again later.", "Не удалось активировать. Попробуйте позже.");
            }
        }
    }
}
