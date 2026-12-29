using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace MaxClean
{
    enum JunkKind { Files, RecycleBin, OldWindows }

    class JunkItem
    {
        public string Id, Title, Detail;
        public JunkKind Kind = JunkKind.Files;
        public List<string> Roots = new List<string>();
        public Func<string, bool> Filter = _ => true;      // faqat ildizdagi fayllar uchun nom filtri
        public bool TopFilesOnly;                          // ildizdagi fayllargina, papkalarga kirilmaydi
        public double MinAgeHours;
        public bool Units;                                 // Temp: har bir papka butun birlik, ochiq bo'lsa tegilmaydi
        public string[] Processes = new string[0];
        public string[] Services = new string[0];
        public bool Selected = true, Irreversible;
        public long Size;
        public string Hint;                                // nega tozalab bo'lmaydi / nega tanlanmagan
        public bool Blocked;
    }

    static class Junk
    {
        static string LA => Dirs.Local;
        static string RA => Dirs.Roaming;
        static string W => Dirs.Windows;

        static IEnumerable<string> SubDirs(string dir) =>
            (Native.List(dir) ?? new List<Entry>()).Where(e => e.IsDir && !e.IsLink).Select(e => Native.Join(dir, e.Name));

        /// Chromium asosidagi dastur keshlari. Cookie, parol, tarix va sayt ma'lumotlariga tegilmaydi.
        static readonly string[] ChromiumCaches = { "Cache", "Code Cache", "GPUCache", "GrShaderCache", "ShaderCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache" };
        static IEnumerable<string> Chromium(string userData)
        {
            foreach (var c in ChromiumCaches) yield return Native.Join(userData, c);
            foreach (var p in SubDirs(userData).Where(d => File.Exists(Path.Combine(d, "Preferences"))))
                foreach (var c in ChromiumCaches) yield return Native.Join(p, c);
        }

        static JunkItem Browser(string name, string proc, IEnumerable<string> roots) => new JunkItem
        {
            Id = "b:" + name, Title = name, Processes = new[] { proc }, Roots = roots.ToList(),
            Detail = L.T("Brauzer keşi. Parol, tarix va cookieʼlarga tegilmaydi", "Browser cache. Passwords, history and cookies are kept", "Кэш браузера. Пароли, история и cookie не затрагиваются"),
        };
        static JunkItem App(string name, string[] procs, IEnumerable<string> roots) => new JunkItem
        {
            Id = "a:" + name, Title = name, Processes = procs, Roots = roots.ToList(),
            Detail = L.T("Ilova keşi, kerak bölsa özi qayta yaratadi", "App cache, recreated when needed", "Кэш приложения, создаётся заново при необходимости"),
        };
        static JunkItem Dev(string name, params string[] roots) => new JunkItem
        {
            Id = "d:" + name, Title = name, Roots = roots.ToList(), Selected = false,
            Detail = L.T("Dasturçi keşi, keyin internetdan qayta yuklanadi", "Developer cache, will be downloaded again", "Кэш разработчика, скачается заново"),
        };

        public static List<JunkItem> Rules()
        {
            var l = new List<JunkItem>
            {
                new JunkItem { Id = "temp", Title = L.T("Vaqtinçalik fayllar", "Temporary files", "Временные файлы"),
                    Detail = L.T("2 kundan eski va hozir işlatilmayotganlari", "Older than 2 days and not in use", "Старше 2 дней и не используются"),
                    Roots = { LA + @"\Temp", W + @"\Temp" }, Units = true, MinAgeHours = 48 },
                new JunkItem { Id = "wu", Title = L.T("Windows yangilaniş fayllari", "Windows Update downloads", "Загрузки обновлений Windows"),
                    Detail = L.T("Örnatilib bölgan yangilanişlarning yuklab olingan nusxasi", "Downloaded copies of updates", "Скачанные копии обновлений"),
                    Roots = { W + @"\SoftwareDistribution\Download" }, Services = new[] { "wuauserv", "bits" }, MinAgeHours = 24 },
                new JunkItem { Id = "do", Title = L.T("Yetkaziş optimallaştiriş keşi", "Delivery Optimization cache", "Кэш оптимизации доставки"),
                    Detail = L.T("Yangilanişlarni boşqa kompyuterlarga uzatiş uçun saqlangan nusxa", "Kept to share updates with other PCs", "Хранится для раздачи обновлений другим ПК"),
                    Roots = { W + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache" }, Services = new[] { "DoSvc" }, MinAgeHours = 24 },
                new JunkItem { Id = "dumps", Title = L.T("Xatolik nusxalari", "Crash dumps", "Дампы сбоев"),
                    Detail = L.T("Dastur yoki Windows qulaganda yozilgan xotira nusxalari", "Memory dumps written after crashes", "Дампы памяти после сбоев"),
                    Roots = { LA + @"\CrashDumps", W + @"\Minidump", W + @"\LiveKernelReports", W + @"\ServiceProfiles\LocalService\AppData\Local\CrashDumps", W + @"\System32\config\systemprofile\AppData\Local\CrashDumps" }, MinAgeHours = 24 },
                new JunkItem { Id = "memdmp", Title = "MEMORY.DMP", Detail = L.T("Kök ekrandan qolgan töliq xotira nusxasi", "Full memory dump from a blue screen", "Полный дамп памяти после синего экрана"),
                    Roots = { W }, TopFilesOnly = true, Filter = n => n.Equals("MEMORY.DMP", StringComparison.OrdinalIgnoreCase), MinAgeHours = 24 },
                new JunkItem { Id = "wer", Title = L.T("Xatolik hisobotlari", "Error reports", "Отчёты об ошибках"),
                    Detail = L.T("Microsoftʼga yuboriladigan hisobotlar", "Reports queued for Microsoft", "Отчёты для отправки в Microsoft"),
                    Roots = { Dirs.ProgramData + @"\Microsoft\Windows\WER\ReportArchive", Dirs.ProgramData + @"\Microsoft\Windows\WER\ReportQueue", Dirs.ProgramData + @"\Microsoft\Windows\WER\Temp",
                              LA + @"\Microsoft\Windows\WER\ReportArchive", LA + @"\Microsoft\Windows\WER\ReportQueue" }, MinAgeHours = 24 },
                new JunkItem { Id = "logs", Title = L.T("Windows eski jurnallari", "Old Windows logs", "Старые журналы Windows"),
                    Detail = L.T("7 kundan eski CBS va DISM jurnallari. Bazan özi oşib ketadi", "CBS and DISM logs older than 7 days", "Журналы CBS и DISM старше 7 дней"),
                    Roots = { W + @"\Logs\CBS", W + @"\Logs\DISM" }, MinAgeHours = 24 * 7 },
                new JunkItem { Id = "shader", Title = L.T("Grafika keşi", "Graphics shader cache", "Кэш шейдеров"),
                    Detail = L.T("DirectX va videokarta keşi, özi qayta yaratiladi", "DirectX and GPU cache, recreated automatically", "Кэш DirectX и видеокарты, создаётся заново"),
                    Roots = { LA + @"\D3DSCache", LA + @"\NVIDIA\DXCache", LA + @"\NVIDIA\GLCache", LA + @"\AMD\DxCache", LA + @"\AMD\DxcCache" }, MinAgeHours = 24 },

                Browser("Google Chrome", "chrome", Chromium(LA + @"\Google\Chrome\User Data")),
                Browser("Microsoft Edge", "msedge", Chromium(LA + @"\Microsoft\Edge\User Data")),
                Browser("Yandex Browser", "browser", Chromium(LA + @"\Yandex\YandexBrowser\User Data")),
                Browser("Brave", "brave", Chromium(LA + @"\BraveSoftware\Brave-Browser\User Data")),
                Browser("Opera", "opera", Chromium(LA + @"\Opera Software\Opera Stable").Concat(Chromium(RA + @"\Opera Software\Opera Stable"))),
                Browser("Firefox", "firefox", SubDirs(LA + @"\Mozilla\Firefox\Profiles").Select(p => p + @"\cache2")),

                App("Discord", new[] { "Discord" }, Chromium(RA + @"\discord")),
                App("Slack", new[] { "slack" }, Chromium(RA + @"\Slack")),
                App("VS Code", new[] { "Code" }, Chromium(RA + @"\Code").Concat(new[] { RA + @"\Code\CachedData", RA + @"\Code\CachedExtensionVSIXs" })),
                App("Microsoft Teams", new[] { "ms-teams", "Teams" }, Chromium(RA + @"\Microsoft\Teams")
                    .Concat(Chromium(LA + @"\Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView"))),

                Dev("npm", LA + @"\npm-cache\_cacache"), Dev("Yarn", LA + @"\Yarn\Cache"), Dev("pip", LA + @"\pip\cache"),
                Dev("NuGet", LA + @"\NuGet\v3-cache"), Dev("Gradle", Dirs.Home + @"\.gradle\caches"),
                new JunkItem { Id = "gpu", Title = L.T("Videokarta drayveri qoldiqlari", "GPU driver installer leftovers", "Остатки установщика драйвера"),
                    Detail = L.T("Oçib örnatilgan drayver fayllari (C:\\NVIDIA, C:\\AMD)", "Extracted installer files (C:\\NVIDIA, C:\\AMD)", "Распакованные файлы установки (C:\\NVIDIA, C:\\AMD)"),
                    Roots = { Dirs.SystemRoot + @"NVIDIA\DisplayDriver", Dirs.SystemRoot + @"AMD" }, Selected = false, MinAgeHours = 48 },
            };
            l.Add(new JunkItem { Id = "bin", Kind = JunkKind.RecycleBin, Title = L.T("Savat", "Recycle Bin", "Корзина"), Selected = false, Irreversible = true,
                Detail = L.T("Avval içini köring: keyin qaytarib bölmaydi", "Look inside first: this can't be undone", "Сначала проверьте содержимое: отменить нельзя") });
            l.Add(new JunkItem { Id = "old", Kind = JunkKind.OldWindows, Title = L.T("Eski Windows (Windows.old)", "Previous Windows (Windows.old)", "Прежняя Windows (Windows.old)"), Selected = false, Irreversible = true,
                Detail = L.T("Öçirilgaç, oldingi Windowsʼga qaytib bölmaydi. Içida eski fayllaringiz bölişi mumkin", "You won't be able to roll back. It may hold your old files", "Откат станет невозможен. Внутри могут быть ваши старые файлы") });
            return l;
        }

        static CancellationToken ct;

        static bool OldEnough(Entry e, double hours) => hours <= 0 || e.Newest < DateTime.UtcNow.AddHours(-hours).ToFileTimeUtc();

        /// Papkadagi eng yangi vaqt va umumiy hajm
        static (long size, long newest) Measure(string dir)
        {
            long s = 0, t = 0;
            ct.ThrowIfCancellationRequested();
            foreach (var e in Native.List(dir) ?? new List<Entry>())
            {
                if (e.IsDir) { if (!e.IsLink) { var r = Measure(Native.Join(dir, e.Name)); s += r.size; t = Math.Max(t, r.newest); } }
                else { s += e.Allocated; t = Math.Max(t, e.Newest); }
            }
            return (s, t);
        }

        /// clean=false — faqat o'lchaydi, clean=true — o'chiradi. Ikkalasida qoida bitta, shuning uchun ko'rsatilgan narsa o'chadi.
        static long Process(JunkItem it, string dir, bool root, bool clean)
        {
            long sum = 0;
            ct.ThrowIfCancellationRequested();
            foreach (var e in Native.List(dir) ?? new List<Entry>())
            {
                var p = Native.Join(dir, e.Name);
                if (e.IsLink) continue;
                if (!e.IsDir)
                {
                    if (root && !it.Filter(e.Name) || !OldEnough(e, it.MinAgeHours)) continue;
                    if (!clean || Native.Delete(p)) sum += e.Allocated;
                }
                else if (it.TopFilesOnly) continue;
                else if (it.Units)
                {
                    var m = Measure(p);
                    var probe = new Entry { Newest = Math.Max(m.newest, e.Newest) };
                    if (!OldEnough(probe, it.MinAgeHours)) continue;
                    if (!clean) { sum += m.size; continue; }
                    // Ichida ochiq fayl bo'lsa Windows papka nomini o'zgartirtirmaydi — demak dastur ishlayapti, tegmaymiz
                    var tmp = Native.Join(dir, "mxc-" + Guid.NewGuid().ToString("N"));
                    if (Native.Move(p, tmp)) sum += Remover.DeleteTree(tmp);
                }
                else
                {
                    sum += Process(it, p, false, clean);
                    if (clean && OldEnough(e, it.MinAgeHours)) Native.RemoveDir(p); // bo'sh bo'lsagina o'chadi
                }
            }
            return sum;
        }

        static bool Running(string[] names) => names.Any(n => { var ps = System.Diagnostics.Process.GetProcessesByName(n); foreach (var p in ps) p.Dispose(); return ps.Length > 0; });

        static bool RebootPending()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) return k != null;
        }

        static void CheckBlocked(JunkItem it)
        {
            it.Blocked = false; it.Hint = null;
            if (it.Processes.Length > 0 && Running(it.Processes))
            { it.Blocked = true; it.Hint = L.T("Dastur oçiq. Yopib, qayta tekşiring", "App is open. Close it and rescan", "Программа открыта. Закройте и повторите"); }
            else if (it.Id == "wu" && RebootPending())
            { it.Blocked = true; it.Hint = L.T("Avval kompyuterni qayta yoqing: yangilaniş kutmoqda", "Restart first: an update is pending", "Сначала перезагрузите ПК: ожидается обновление"); }
        }

        public static List<JunkItem> Scan(Action<double, string> progress, CancellationToken token = default)
        {
            ct = token;
            var rules = Rules(); int i = 0;
            foreach (var it in rules)
            {
                progress?.Invoke((double)i++ / rules.Count, it.Title);
                CheckBlocked(it);
                it.Size = MeasureItem(it);
            }
            return rules.Where(r => r.Size >= 1 << 20).ToList();
        }

        static readonly string[] OldDirs = { "Windows.old", "$WINDOWS.~BT", "$WINDOWS.~WS" };
        static long MeasureItem(JunkItem it)
        {
            if (it.Kind == JunkKind.RecycleBin) return Native.BinSize();
            if (it.Kind == JunkKind.OldWindows) return OldDirs.Sum(d => Measure(Dirs.SystemRoot + d).size);
            return SafeRoots(it).Sum(r => Process(it, r, true, false));
        }
        /// Ildiz papkasi junction orqali boshqa joyga olib ketsa — tegilmaydi
        static IEnumerable<string> SafeRoots(JunkItem it) => it.Roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(r => Native.IsDir(r) && !Native.HasReparse(r));

        public static long Clean(JunkItem it)
        {
            ct = default; // boshlangan tozalash yarmida uzilmaydi
            CheckBlocked(it);
            if (it.Blocked) return 0;
            long freed = 0;
            if (it.Kind == JunkKind.RecycleBin) { var before = Native.BinSize(); Native.EmptyBin(); freed = before - Native.BinSize(); }
            else if (it.Kind == JunkKind.OldWindows) { long before = MeasureItem(it); Tools.RemoveOldWindows(); freed = before - MeasureItem(it); }
            else
            {
                var stopped = Stop(it.Services, out bool ok);
                try { if (ok) foreach (var r in SafeRoots(it)) freed += Process(it, r, true, true); }
                finally { foreach (var s in stopped) try { s.Start(); } catch { } }
            }
            freed = Math.Max(0, freed);
            if (freed > 0) History.Add("OʻCHIRILDI\t" + Fmt.Bytes(freed) + "\t" + it.Title);
            return freed;
        }

        static List<ServiceController> Stop(string[] names, out bool ok)
        {
            var l = new List<ServiceController>(); ok = true;
            foreach (var n in names)
            {
                try
                {
                    var s = new ServiceController(n);
                    if (s.Status == ServiceControllerStatus.Stopped) continue;
                    s.Stop(); l.Add(s);
                    s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                }
                catch (InvalidOperationException e) when (e.InnerException is System.ComponentModel.Win32Exception w && w.NativeErrorCode == 1060) { } // bunday xizmat yo'q
                catch { ok = false; }
            }
            return l;
        }
    }

    /// Windows'ning o'z vositalari orqali bajariladigan amallar
    static class Tools
    {
        static string Sys(string exe) => Path.Combine(Environment.SystemDirectory, exe);

        public static int Run(string exe, string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(Sys(exe), args) { UseShellExecute = false, CreateNoWindow = true }))
            { p.WaitForExit(); return p.ExitCode; }
        }

        public static void Open(string file, string args = "")
        {
            try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true })?.Dispose(); } catch { }
        }
        public static void OpenSys(string exe, string args = "") => Open(Sys(exe), args);
        public static void Reveal(string path) => Open(Path.Combine(Dirs.Windows, "explorer.exe"), Directory.Exists(path) ? "\"" + path + "\"" : "/select,\"" + path + "\"");

        /// Windows.old huquqlari murakkab — Disk Cleanup'ning o'zi to'g'ri o'chiradi
        public static void RemoveOldWindows()
        {
            const string caches = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";
            using (var k = Registry.LocalMachine.OpenSubKey(caches))
            {
                if (k == null) return;
                foreach (var name in k.GetSubKeyNames())
                    using (var s = k.OpenSubKey(name, true))
                    {
                        if (name == "Previous Installations" || name == "Temporary Setup Files") s?.SetValue("StateFlags0077", 2, RegistryValueKind.DWord);
                        else s?.DeleteValue("StateFlags0077", false);
                    }
            }
            Run("cleanmgr.exe", "/sagerun:77");
        }

        public static bool CleanComponentStore()
        {
            int c = Run("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup /NoRestart /Quiet");
            return c == 0 || c == 3010;
        }
        public static bool HibernateOff() => Run("powercfg.exe", "/hibernate off") == 0;
    }
}
