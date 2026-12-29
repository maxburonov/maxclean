using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using Microsoft.Win32;

namespace MaxClean
{
    enum Act { None, Reveal, Junk, HibernateOff, ComponentStore, Protection, SearchOptions, Map }

    class Finding
    {
        public string Title, Why, Path;
        public long Size, Recent;
        public Act Act;
        public string Button;
        public Node Node;
    }

    /// "Disk nega to'lgan?" — o'lchangan daraxtdan sabablarni topadi
    static class Diagnosis
    {
        const long MB = 1 << 20, GB = 1L << 30;

        static long ShadowUsed(string drive)
        {
            try
            {
                using (var vs = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Volume WHERE DriveLetter='" + drive.Substring(0, 2) + "'"))
                {
                    var id = vs.Get().Cast<ManagementObject>().Select(o => (string)o["DeviceID"]).FirstOrDefault()?.Replace("\\", "");
                    if (id == null) return 0;
                    using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_ShadowStorage"))
                        return s.Get().Cast<ManagementObject>().Where(o => ((string)o["DiffVolume"] ?? "").Replace("\\", "").Contains(id))
                            .Sum(o => Convert.ToInt64(o["AllocatedSpace"]));
                }
            }
            catch { return 0; }
        }

        public static List<Finding> Run(Node root)
        {
            var drive = root.Path;
            bool sys = drive.Equals(Dirs.SystemRoot, StringComparison.OrdinalIgnoreCase);
            var res = new List<Finding>();
            var known = new HashSet<Node>();

            void Dir(string path, long min, string title, string why, Act act, string button)
            {
                var n = root.Find(path);
                if (n == null) return;
                if (known.Add(n) && n.Size >= min) res.Add(new Finding { Title = title, Why = why, Path = path, Size = n.Size, Recent = n.Recent, Act = act, Button = button, Node = n });
            }
            void File(string name, long min, string title, string why, Act act, string button)
            {
                var f = root.Files.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (f != null && f.Size >= min) res.Add(new Finding { Title = title, Why = why, Path = f.Path, Size = f.Size, Act = act, Button = button });
            }

            string open = L.T("Papkani oçiş", "Open folder", "Открыть папку"), clean = L.T("Tozalaş", "Clean", "Очистить"),
                   settings = L.T("Sozlamani oçiş", "Open settings", "Открыть настройки");

            // Nusxa nuqtalari: papka ko'rinmaydi, shuning uchun ko'pincha "sababsiz" to'lgandek tuyuladi
            var svi = root.Find(drive + "System Volume Information"); if (svi != null) known.Add(svi);
            long shadow = Math.Max(svi?.Size ?? 0, ShadowUsed(drive));
            long shadowMissing = Math.Max(0, shadow - (svi?.Size ?? 0));
            if (shadow >= 300 * MB) res.Add(new Finding { Title = L.T("Tiklaş nuqtalari", "Restore points", "Точки восстановления"), Size = shadow, Path = drive + "System Volume Information", Act = Act.Protection, Button = settings,
                Why = L.T("Windows tizimning eski holatlarini yaşirin papkada saqlaydi. Sozlamada «Configure» orqali çegarani kamaytirsangiz, joy böşaydi.",
                    "Windows keeps older system states in a hidden folder. Lower the limit under “Configure” to free space.", "Windows хранит прежние состояния системы в скрытой папке. Уменьшите лимит кнопкой «Настроить».") });

            var bin = root.Find(drive + "$Recycle.Bin");
            if (bin != null) { known.Add(bin); if (bin.Size >= 100 * MB) res.Add(new Finding { Title = L.T("Savat", "Recycle Bin", "Корзина"), Size = bin.Size, Recent = bin.Recent, Path = bin.Path, Act = sys ? Act.Junk : Act.None, Button = clean,
                Why = L.T("Öçirilgan fayllar Savat böşatilmaguniça diskda turaveradi.", "Deleted files keep using space until the bin is emptied.", "Удалённые файлы занимают место, пока корзина не очищена.") }); }

            if (sys)
            {
                string w = Dirs.Windows, la = Dirs.Local, ra = Dirs.Roaming, h = Dirs.Home;
                File("hiberfil.sys", 100 * MB, L.T("Uyqu (gibernatsiya) fayli", "Hibernation file", "Файл гибернации"),
                    L.T("RAM hajmiga qarab bir neça GB joy oladi. Gibernatsiya va «tez işga tuşiriş»dan foydalanmasangiz, öçirib qöyiş mumkin.",
                        "Takes several GB depending on RAM. Turn it off if you don't use hibernation and fast startup.", "Занимает несколько ГБ в зависимости от ОЗУ. Можно отключить, если не нужны гибернация и быстрый запуск."), Act.HibernateOff, L.T("Öçirib qöyiş", "Turn off", "Отключить"));
                File("pagefile.sys", 2 * GB, L.T("Virtual xotira fayli", "Page file", "Файл подкачки"),
                    L.T("RAM yetmaganda işlatiladi, Windows hajmini özi boşqaradi. Tegmagan maʼqul.", "Used when RAM runs out, sized by Windows. Best left alone.", "Используется при нехватке ОЗУ, размер выбирает Windows. Лучше не трогать."), Act.None, null);
                foreach (var d in new[] { "Windows.old", "$WINDOWS.~BT", "$WINDOWS.~WS" })
                    Dir(drive + d, 200 * MB, L.T("Eski Windows: ", "Previous Windows: ", "Прежняя Windows: ") + d,
                        L.T("Katta yangilanişdan keyin qolgan eski tizim.", "Left behind by a major update.", "Осталась после крупного обновления."), Act.Junk, clean);
                Dir(w + @"\SoftwareDistribution", 500 * MB, L.T("Windows yangilanişlari", "Windows Update files", "Файлы обновлений Windows"),
                    L.T("Yuklab olingan yangilaniş fayllari. Odatda jimgina yiğilib boradi.", "Downloaded update files that pile up quietly.", "Скачанные файлы обновлений, копятся незаметно."), Act.Junk, clean);
                Dir(w + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization", 200 * MB, L.T("Yetkaziş optimallaştiriş keşi", "Delivery Optimization cache", "Кэш оптимизации доставки"),
                    L.T("Yangilanişlarni boşqa kompyuterlarga uzatiş uçun saqlanadi.", "Kept to share updates with other PCs.", "Хранится для раздачи обновлений другим ПК."), Act.Junk, clean);
                Dir(w + @"\WinSxS", 5 * GB, L.T("Windows komponentlari (WinSxS)", "Component store (WinSxS)", "Хранилище компонентов (WinSxS)"),
                    L.T("Tizim fayllarining eski versiyalari. Qölda öçirib bölmaydi, Windows vositasi (DISM) xavfsiz tozalaydi. 5–30 daqiqa olişi mumkin.",
                        "Older versions of system files. Never delete by hand; Windows' own tool (DISM) cleans it safely. May take 5–30 minutes.", "Старые версии системных файлов. Вручную удалять нельзя, средство Windows (DISM) очистит безопасно. Может занять 5–30 минут."), Act.ComponentStore, clean);
                Dir(w + @"\Installer", 2 * GB, L.T("Örnatuvçilar bazasi", "Installer cache", "Кэш установщиков"),
                    L.T("Dasturlarni yangilaş va öçiriş uçun kerak. Qölda öçirmang: dasturlar buziladi. Kerakmas dasturlarni öçirsangiz kamayadi.",
                        "Needed to update and uninstall programs. Don't delete by hand. Uninstall unused programs to shrink it.", "Нужен для обновления и удаления программ. Не удаляйте вручную. Уменьшится, если удалить ненужные программы."), Act.None, null);
                Dir(w + @"\System32\DriverStore", 5 * GB, L.T("Drayverlar ombori", "Driver store", "Хранилище драйверов"),
                    L.T("Eski videokarta drayverlari yiğilgan bölişi mumkin. Windowsʼning «Disk Cleanup» vositasidagi drayver paketlari bandi tozalaydi.",
                        "Old GPU drivers may pile up here. Windows Disk Cleanup can remove old driver packages.", "Могли накопиться старые драйверы видеокарты. Их удаляет «Очистка диска» Windows."), Act.None, null);
                Dir(w + @"\Logs", 500 * MB, L.T("Windows jurnallari", "Windows logs", "Журналы Windows"),
                    L.T("Yangilaniş xato bersa, jurnal töxtovsiz oşib ketişi mumkin.", "Logs can grow endlessly when an update keeps failing.", "Журнал может расти бесконечно, если обновление не ставится."), Act.Junk, clean);
                Dir(w + @"\LiveKernelReports", 200 * MB, L.T("Drayver qulaş nusxalari", "Driver crash dumps", "Дампы сбоев драйверов"),
                    L.T("Videokarta yoki drayver qotganda yoziladi.", "Written when a driver hangs.", "Пишутся при зависании драйвера."), Act.Junk, clean);
                var md = root.Find(w)?.Files.FirstOrDefault(f => f.Name.Equals("MEMORY.DMP", StringComparison.OrdinalIgnoreCase));
                if (md != null && md.Size > 200 * MB) res.Add(new Finding { Title = "MEMORY.DMP", Size = md.Size, Path = md.Path, Act = Act.Junk, Button = clean,
                    Why = L.T("Kök ekrandan qolgan xotira nusxasi.", "Memory dump from a blue screen.", "Дамп памяти после синего экрана.") });
                Dir(Dirs.ProgramData + @"\Microsoft\Windows\WER", 200 * MB, L.T("Xatolik hisobotlari", "Error reports", "Отчёты об ошибках"),
                    L.T("Qulagan dasturlar haqidagi hisobotlar.", "Reports about crashed programs.", "Отчёты о сбоях программ."), Act.Junk, clean);
                Dir(Dirs.ProgramData + @"\Microsoft\Search", 2 * GB, L.T("Qidiruv indeksi", "Search index", "Индекс поиска"),
                    L.T("Windows qidiruv bazasi. Juda kattalaşsa, sozlamada «Advanced → Rebuild» orqali qayta tuzing.", "Windows search database. If it is huge, rebuild it under Advanced → Rebuild.", "База поиска Windows. Если разрослась, перестройте: «Дополнительно → Перестроить»."), Act.SearchOptions, settings);
                Dir(Dirs.ProgramData + @"\Microsoft\Windows\CapabilityAccessManager", 500 * MB, L.T("Ruxsatlar jurnali", "App permission log", "Журнал разрешений приложений"),
                    L.T("Kamera va mikrofon ruxsatlari bazasi. Odatda bir neça MB böladi, bunday katta böliş nosozlik. Windowsʼni yangilab, qayta yoqing.",
                        "Camera and microphone permission database. Normally a few MB, so this size is a fault. Update Windows and restart.", "База разрешений камеры и микрофона. Обычно несколько МБ, такой размер — сбой. Обновите Windows и перезагрузитесь."), Act.None, null);
                Dir(la + @"\Temp", 300 * MB, L.T("Vaqtinçalik fayllar", "Temporary files", "Временные файлы"),
                    L.T("Dasturlar özidan keyin tozalamagan fayllar.", "Files programs left behind.", "Файлы, которые программы не убрали за собой."), Act.Junk, clean);
                Dir(w + @"\Temp", 300 * MB, L.T("Tizim vaqtinçalik fayllari", "System temporary files", "Временные файлы системы"),
                    L.T("Xizmatlar özidan keyin tozalamagan fayllar.", "Files services left behind.", "Файлы, которые службы не убрали за собой."), Act.Junk, clean);
                foreach (var p in new[] { ra + @"\Apple Computer\MobileSync\Backup", h + @"\Apple\MobileSync\Backup" })
                    Dir(p, 500 * MB, L.T("iPhone zaxira nusxalari", "iPhone backups", "Резервные копии iPhone"),
                        L.T("Eskilarini iTunes yoki Apple Devices ilovasidan öçiring.", "Delete old ones in iTunes or Apple Devices.", "Удалите старые в iTunes или «Устройства Apple»."), Act.Reveal, open);
                Dir(ra + @"\Telegram Desktop", GB, "Telegram", L.T("Köp qismi media keş. Telegram → Settings → Advanced → Manage local storage orqali tozalang.",
                    "Mostly media cache. Clear it in Telegram → Settings → Advanced → Manage local storage.", "В основном кэш медиа. Очистите: Настройки → Продвинутые → Управление локальным хранилищем."), Act.None, null);
                Dir(h + @"\Downloads", GB, L.T("Yuklanmalar", "Downloads", "Загрузки"),
                    L.T("Eski örnatuvçi va arxivlarni körib çiqing.", "Look for old installers and archives.", "Проверьте старые установщики и архивы."), Act.Map, L.T("Içini köriş", "Look inside", "Посмотреть"));
                var od = Environment.GetEnvironmentVariable("OneDrive");
                if (!string.IsNullOrEmpty(od)) Dir(od, GB, "OneDrive", L.T("Bulutdagi fayllarning kompyuterdagi nusxasi. Papkada öng tugma → «Free up space» joyni böşatadi, fayllar bulutda qoladi.",
                    "Local copies of cloud files. Right-click → “Free up space” keeps them in the cloud only.", "Локальные копии облачных файлов. Правый клик → «Освободить место», файлы останутся в облаке."), Act.Reveal, open);
            }

            // Virtual disklar (WSL, Docker, Hyper-V): ichidan o'chirilsa ham o'zi kichraymaydi
            foreach (var f in root.All().Where(n => !known.Contains(n)).SelectMany(n => n.Files).Where(f => f.Size >= GB &&
                (f.Name.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".vhd", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".vmdk", StringComparison.OrdinalIgnoreCase))).OrderByDescending(f => f.Size).Take(5))
            {
                known.Add(f.Dir);
                res.Add(new Finding { Title = L.T("Virtual disk: ", "Virtual disk: ", "Виртуальный диск: ") + f.Name, Size = f.Size, Path = f.Path, Act = Act.Reveal, Button = open,
                    Why = L.T("WSL, Docker yoki virtual maşina diski. Içidagi fayllar öçirilsa ham özi kiçraymaydi.", "A WSL, Docker or VM disk. It doesn't shrink when files inside are deleted.", "Диск WSL, Docker или виртуальной машины. Не уменьшается при удалении файлов внутри.") });
            }

            // Qolgan eng katta papka va fayllar
            var win = sys ? root.Find(Dirs.Windows) : null;
            long thr = Math.Max(300 * MB, root.Size / 250);   // 128 GB diskda ~0.5 GB
            var culprits = new List<Finding>();
            void Dig(Node n)
            {
                var big = n.Dirs.Where(d => d.Size >= thr && !known.Contains(d) && d != win).ToList();
                foreach (var f in n.Files.Where(f => f.Size >= thr && n != root)) if (!known.Contains(n))
                    culprits.Add(new Finding { Title = f.Name, Path = f.Path, Size = f.Size, Act = Act.Reveal, Button = open, Why = f.Path });
                foreach (var d in big)
                {
                    long inside = d.Dirs.Where(x => x.Size >= thr).Sum(x => x.Size) + d.Files.Where(x => x.Size >= thr).Sum(x => x.Size);
                    if (inside >= d.Size / 2) Dig(d);
                    else culprits.Add(new Finding { Title = Label(d), Path = d.Path, Size = d.Size, Recent = d.Recent, Node = d, Act = Act.Map, Button = L.T("Içini köriş", "Look inside", "Посмотреть"), Why = d.Path });
                }
            }
            Dig(root);
            res.AddRange(culprits.OrderByDescending(c => c.Size).Take(30));

            // O'lchab bo'lmagan joy
            long gap = Unaccounted(root) - shadowMissing;
            if (gap >= GB) res.Add(new Finding { Title = L.T("Körinmaydigan joy", "Unaccounted space", "Неучтённое место"), Size = gap, Act = Act.None,
                Why = L.T("Windows «band» deb körsatadi, lekin heç bir faylda yöq: fayl tizimi jadvallari yoki yopiq papkalar. Köp bölsa, chkdsk bilan diskni tekşiriş kerak.",
                    "Windows reports it as used but no file holds it: file-system tables or locked folders. If large, check the disk with chkdsk.", "Windows считает место занятым, но файлов нет: таблицы файловой системы или закрытые папки. Если много, проверьте диск через chkdsk.") });
            return res.OrderByDescending(r => r.Size).ToList();
        }

        /// "lib", "Cache", "User Data" kabi umumiy nomga qaysi dasturniki ekanini qo'shadi
        static string Label(Node d)
        {
            var parts = d.Path.Split('\\');
            foreach (var mark in new[] { "Local", "Roaming", "LocalLow", "Packages", "Program Files", "Program Files (x86)", "ProgramData", "WindowsApps" })
            {
                int i = Array.FindLastIndex(parts, x => x.Equals(mark, StringComparison.OrdinalIgnoreCase));
                if (i < 0 || i + 1 >= parts.Length - 1) continue;
                var owner = parts[i + 1];
                if (owner.Equals("Packages", StringComparison.OrdinalIgnoreCase)) continue;
                if (owner.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) && i + 2 < parts.Length - 1) owner = parts[i + 2];
                return owner.Split('_')[0] + " · " + d.Name;
            }
            return d.Name;
        }

        /// Band joyning to'liq taqsimoti: qatorlar yig'indisi Windows ko'rsatgan "band" hajmga teng
        public static List<Finding> Breakdown(Node root, long used)
        {
            var res = new List<Finding>(); long left = Math.Max(used, 0);
            void Add(string title, string why, long size, Node node) { left -= size; if (size > 0) res.Add(new Finding { Title = title, Why = why, Size = size, Node = node, Path = node?.Path }); }
            Node D(string p) => root.Find(p);
            long S(string p) => D(p)?.Size ?? 0;
            long F(string n) => root.Files.Where(f => f.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).Sum(f => f.Size);
            string r = root.Path; long bin = S(r + "$Recycle.Bin"), svi = S(r + "System Volume Information"), rest = root.Size;
            void Take(string title, string why, long size, Node node) { rest -= size; Add(title, why, size, node); }

            if (r.Equals(Dirs.SystemRoot, StringComparison.OrdinalIgnoreCase))
            {
                string h = Dirs.Home, usersDir = r + "Users"; var home = D(h);
                long upd = S(Dirs.Windows + @"\SoftwareDistribution");
                Take(L.T("Windows tizimi", "Windows system", "Система Windows"), L.T("Tizimning özi. 20–35 GB odatiy hol", "Windows itself. 20–35 GB is normal", "Сама система. 20–35 ГБ — нормально"), S(Dirs.Windows) - upd, D(Dirs.Windows));
                Take(L.T("Yangilaniş fayllari va eski Windows", "Update files and previous Windows", "Обновления и прежняя Windows"), L.T("Tozalaş mumkin", "Can be cleaned", "Можно очистить"), upd + S(r + "Windows.old") + S(r + "$WINDOWS.~BT") + S(r + "$WINDOWS.~WS") + S(r + "$WinREAgent"), D(Dirs.Windows + @"\SoftwareDistribution"));
                Take(L.T("Gibernatsiya va virtual xotira", "Hibernation and page file", "Гибернация и подкачка"), "hiberfil.sys, pagefile.sys, swapfile.sys", F("hiberfil.sys") + F("pagefile.sys") + F("swapfile.sys"), null);
                long store = S(r + @"Program Files\WindowsApps");
                Take(L.T("Dasturlar", "Programs", "Программы"), "Program Files", S(r + "Program Files") + S(r + "Program Files (x86)") - store, D(r + "Program Files"));
                Take(L.T("Store ilovalari", "Store apps", "Приложения Store"), "WindowsApps", store, D(r + @"Program Files\WindowsApps"));
                Take(L.T("Umumiy dastur maʼlumotlari", "Shared program data", "Общие данные программ"), "ProgramData", S(Dirs.ProgramData), D(Dirs.ProgramData));
                if (home != null)
                {
                    var app = D(h + @"\AppData"); long personal = home.Size - (app?.Size ?? 0);
                    Take(L.T("Ilovalar maʼlumotlari va keşi", "App data and caches", "Данные и кэш приложений"), L.T("AppData: brauzer, Telegram, öyinlar… Odatda eng köp yaşirin joy şu yerda", "AppData: browsers, Telegram, games… Usually the biggest hidden user", "AppData: браузеры, Telegram, игры… Обычно здесь больше всего скрытого"), app?.Size ?? 0, app);
                    Take(L.T("Şaxsiy fayllaringiz", "Your files", "Ваши файлы"), L.T("Yuklanmalar, Hujjatlar, Rasmlar, Videolar va boşqalar", "Downloads, Documents, Pictures, Videos and more", "Загрузки, документы, фото, видео и прочее"), personal, home);
                    Take(L.T("Boşqa foydalanuvçilar", "Other users", "Другие пользователи"), "Users", S(usersDir) - home.Size, D(usersDir));
                }
                else Take(L.T("Foydalanuvçilar", "Users", "Пользователи"), "Users", S(usersDir), D(usersDir));
            }
            long shadow = Math.Max(svi, ShadowUsed(r));
            Take(L.T("Savat", "Recycle Bin", "Корзина"), "", bin, null);
            rest -= svi;
            Add(L.T("Tiklaş nuqtalari", "Restore points", "Точки восстановления"), L.T("Yaşirin papka", "Hidden folder", "Скрытая папка"), shadow, null);
            Add(L.T("Diskdagi boşqa papkalar", "Other folders on the disk", "Другие папки на диске"), root.Path, Math.Max(0, rest), root);
            int denied = root.All().Count(n => n.Denied);
            if (left > 0) Add(L.T("Ölçab bölmagan joy", "Couldn't be measured", "Не удалось измерить"), L.T("Fayl tizimi jadvallari va yopiq papkalar", "File-system tables and locked folders", "Таблицы файловой системы и закрытые папки") + (denied > 0 ? ": " + denied : ""), left, null);
            return res.OrderByDescending(x => x.Size).ToList();
        }

        public static long Unaccounted(Node root)
        {
            try { var d = new DriveInfo(root.Path); return d.TotalSize - d.TotalFreeSpace - root.Size; } catch { return 0; }
        }
    }

    class InstalledApp
    {
        public string Name, Publisher, Uninstall; public long Size; public DateTime? Date; public bool PerUser;

        public static List<InstalledApp> All(Node tree)
        {
            var res = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
            void Read(RegistryHive hive, RegistryView view)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(hive, view))
                    using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                        foreach (var id in k?.GetSubKeyNames() ?? new string[0])
                            using (var s = k.OpenSubKey(id))
                            {
                                var name = (s?.GetValue("DisplayName") as string)?.Trim();
                                var un = s?.GetValue("UninstallString") as string;
                                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(un) || s.GetValue("SystemComponent") is int c && c == 1 || s.GetValue("ParentKeyName") != null) continue;
                                long size = s.GetValue("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : 0;
                                var loc = (s.GetValue("InstallLocation") as string)?.Trim('"', ' ').TrimEnd('\\');
                                var node = string.IsNullOrEmpty(loc) || loc.Length < 4 ? null : tree?.Find(loc);
                                if (node != null) size = Math.Max(size, node.Size);
                                DateTime? date = DateTime.TryParseExact(s.GetValue("InstallDate") as string ?? "", "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d) ? d : (DateTime?)null;
                                res[name] = new InstalledApp { Name = name, Publisher = s.GetValue("Publisher") as string ?? "", Uninstall = un, Size = size, Date = date, PerUser = hive == RegistryHive.CurrentUser };
                            }
                }
                catch { }
            }
            Read(RegistryHive.LocalMachine, RegistryView.Registry32); Read(RegistryHive.LocalMachine, RegistryView.Registry64); Read(RegistryHive.CurrentUser, RegistryView.Default);
            return res.Values.OrderByDescending(a => a.Size).ToList();
        }

        /// (fayl, argumentlar). MSI uchun /I (o'zgartirish) o'rniga /X (o'chirish)
        public static (string file, string args) Parse(string cmd)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            string f, a;
            if (cmd.StartsWith("\"")) { int i = cmd.IndexOf('"', 1); if (i < 0) i = cmd.Length; f = cmd.Substring(1, i - 1); a = i < cmd.Length ? cmd.Substring(i + 1) : ""; }
            else { int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); i = i < 0 ? cmd.Length : i + 4; f = cmd.Substring(0, i); a = cmd.Substring(i); }
            a = a.Trim();
            if (f.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase)) { f = Path.Combine(Environment.SystemDirectory, "msiexec.exe"); a = a.Replace("/I{", "/X{").Replace("/i{", "/X{"); }
            return (f, a);
        }

        public void StartUninstall()
        {
            // Foydalanuvchi reestridagi buyruqni administrator huquqi bilan ishga tushirmaymiz — Windows'ning o'z oynasi
            if (PerUser) { Tools.Open("ms-settings:appsfeatures"); return; }
            var (f, a) = Parse(Uninstall);
            Tools.Open(f, a);
        }
    }
}
