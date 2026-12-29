using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static MaxClean.Ui;

namespace MaxClean
{
    enum Page { Smart, Why, Junk, Map, Big, Apps }

    class MainWindow : Window
    {
        // Holat
        internal Page page = Page.Smart;
        internal string drive = Dirs.SystemRoot;
        internal readonly Dictionary<string, Node> trees = new Dictionary<string, Node>();
        List<JunkItem> junk;
        List<Finding> findings;
        List<InstalledApp> apps;
        List<Finding> parts;
        List<(BigFile f, string path)> bigs;
        List<Drv> drives = new List<Drv>();
        bool appsLoading;
        internal Node mapAt;
        readonly Dictionary<string, (long size, Action removed)> picked = new Dictionary<string, (long, Action)>(StringComparer.OrdinalIgnoreCase);
        string notice;
        bool busy, critical;
        CancellationTokenSource cancel;

        readonly Grid root = new Grid();
        readonly Grid shell = new Grid();
        readonly Grid overlay = new Grid { Visibility = Visibility.Collapsed };

        Node Tree => trees.TryGetValue(drive, out var t) ? t : null;
        long Safe => junk?.Where(j => j.Selected && !j.Blocked).Sum(j => j.Size) ?? 0;

        public MainWindow()
        {
            Title = "Max Clean"; Width = 1180; Height = 780; MinWidth = 960; MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = Logo; FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"); Foreground = White;
            UseLayoutRounding = true; Resources.MergedDictionaries.Add(Styles);
            root.Background = Ui.Background(); root.Children.Add(shell); root.Children.Add(overlay); Content = root;
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle; int on = 1, color = 0x8C1A4A; // BGR
                try { Native.DwmSetWindowAttribute(h, 20, ref on, 4); Native.DwmSetWindowAttribute(h, 35, ref color, 4); } catch { }
            };
            Closing += OnClosing;
            Render();
            Loaded += async (s, e) => { await LoadDrives(); if (!busy && shell.ColumnDefinitions.Count > 0) Render(); }; // kalit yozilayotgan bo'lsa oynaga tegilmaydi
        }

        void OnClosing(object s, CancelEventArgs e)
        {
            if (critical) { e.Cancel = true; return; }  // tozalash o'rtasida Windows xizmatlari to'xtagan bo'lishi mumkin
            cancel?.Cancel();
        }

        // ---------------- Umumiy ko'rinish ----------------
        internal void Render()
        {
            shell.Children.Clear(); shell.ColumnDefinitions.Clear();
#if !SELFTEST
            if (!License.Valid) { shell.Children.Add(Activation()); return; }
#endif
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) }); shell.ColumnDefinitions.Add(new ColumnDefinition());
            shell.Children.Add(Sidebar());
            UIElement c;
            switch (page)
            {
                case Page.Why: c = WhyPage(); break;
                case Page.Junk: c = JunkPage(); break;
                case Page.Map: c = MapPage(); break;
                case Page.Big: c = BigPage(); break;
                case Page.Apps: c = AppsPage(); break;
                default: c = SmartPage(); break;
            }
            var host = new Grid { Margin = new Thickness(18, 24, 26, 24) }; host.Children.Add(c);
            Grid.SetColumn(host, 1); shell.Children.Add(host);
        }

        internal void Go(Page p) { page = p; notice = null; picked.Clear(); Render(); }

        static (Page p, string icon, string title)[] Pages => new[]
        {
            (Page.Smart, "\uE7F4", L.T("Aqlli tekşiruv", "Smart Care", "Умная проверка")),
            (Page.Why, "\uE9CE", L.T("Nega tölgan?", "Why is it full?", "Почему заполнен?")),
            (Page.Junk, "\uE74D", L.T("Tozalaş", "Cleanup", "Очистка")),
            (Page.Map, "\uE721", L.T("Disk xaritasi", "Space Lens", "Карта диска")),
            (Page.Big, "\uE8B7", L.T("Katta fayllar", "Large files", "Большие файлы")),
            (Page.Apps, "\uE71D", L.T("Ilovalar", "Applications", "Приложения")),
        };

        UIElement Sidebar()
        {
            var top = V();
            foreach (var (p, icon, title) in Pages)
            {
                var b = Btn("", "Row", () => Go(p));
                b.Content = Cols((34, Icon(icon, 18)), (-1, Text(title, 14.5, null, p == page ? FontWeights.SemiBold : FontWeights.Normal).M(8)));
                if (p == page) b.Background = C("#26FFFFFF");
                top.Children.Add(b.M(0, 0, 0, 5));
            }
            var langs = H();
            foreach (Lang l in Enum.GetValues(typeof(Lang)))
            {
                var b = Btn(l.ToString().ToUpper(), "Row", async () => { L.Current = l; Settings.Set("lang", l.ToString()); junk = null; Render(); await Refind(); Render(); });
                b.FontSize = 12.5; b.Padding = new Thickness(10, 5, 10, 5); if (l == L.Current) b.Background = C("#26FFFFFF");
                langs.Children.Add(b);
            }
            var g = new DockPanel { Margin = new Thickness(14, 24, 0, 18) };
            DockPanel.SetDock(langs, Dock.Bottom); g.Children.Add(langs); g.Children.Add(top);
            return g;
        }

        UIElement Header(string title, string sub, UIElement right = null)
        {
            var icon = Pages.First(p => p.p == page).icon;
            return Cols((0, Badge(icon, 52)), (-1, V(Text(title, 30, null, FontWeights.Light), Text(sub, 13.5, Muted, null, true)).M(16, 0, 16)), (0, right)).M(0, 0, 0, 16);
        }

        /// Sarlavha + cho'ziladigan o'rta qism + pastki qator
        static Grid Layout(UIElement head, UIElement body, UIElement foot)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(head); Grid.SetRow(body, 1); g.Children.Add(body);
            if (foot != null) { Grid.SetRow(foot, 2); g.Children.Add(foot); }
            return g;
        }

        UIElement NeedScan(string title, string sub) => Layout(Header(title, sub, DrivePicker()), new Border
        {
            Child = V(Icon("\uE9CE", 42, Muted), Text(L.T("Avval diskni tekşiriş kerak. Bir neça daqiqa, eski HDD diskda uzoqroq.", "Scan the disk first. Takes a few minutes, longer on an old hard drive.", "Сначала проверьте диск. Несколько минут, на старом HDD дольше."), 15, Muted).M(0, 14, 0, 18),
                WithAlign(Btn(L.T("Diskni tekşiriş", "Scan disk", "Проверить диск"), "Glow", () => _ = ScanDisk()))) , VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        }, null);
        static T WithAlign<T>(T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }

        internal static List<DriveInfo> Drives() => DriveInfo.GetDrives().Where(d => { try { return d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable); } catch { return false; } }).ToList();

        class Drv { public string Name, Label; public long Total, Free; }

        /// Disklar holati fonda o'qiladi: uyqudagi disk yoki kartrider oynani qotirmasin
        async Task LoadDrives()
        {
            drives = await Task.Run(() => Drives().Select(d => { try { return new Drv { Name = d.Name, Label = d.VolumeLabel, Total = d.TotalSize, Free = d.TotalFreeSpace }; } catch { return null; } }).Where(d => d != null && d.Total > 0).ToList());
        }

        UIElement DrivePicker()
        {
            var ds = drives; if (ds.Count < 2) return null;
            var p = H();
            foreach (var d in ds.Take(6))
            {
                var b = Btn(d.Name.TrimEnd('\\'), "Ghost", async () => { drive = d.Name; mapAt = Tree; picked.Clear(); notice = null; await Refind(); Render(); }).M(6);
                if (d.Name == drive) b.BorderThickness = new Thickness(0);
                b.Opacity = d.Name == drive ? 1 : .55; p.Children.Add(b);
            }
            return p;
        }

        UIElement DriveCard(Drv d)
        {
            long used = d.Total - d.Free; double f = (double)used / d.Total;
            return Card(V(Cols((-1, Text((string.IsNullOrEmpty(d.Label) ? L.T("Disk", "Disk", "Диск") : d.Label) + " (" + d.Name.TrimEnd('\\') + ")", 14, null, FontWeights.SemiBold)),
                (0, Text(Fmt.Bytes(d.Free) + L.T(" böş", " free", " свободно") + " / " + Fmt.Bytes(d.Total), 13.5, Muted))),
                Bar(f, 7, f > .9 ? Red : f > .8 ? Orange : White).M(0, 10)), 16);
        }

        // ---------------- Sahifalar ----------------
        UIElement SmartPage()
        {
            var body = V();
            if (notice != null) body.Children.Add(Card(Cols((34, Icon("\uE73E", 20, Green)), (-1, Text(notice, 15, null, null, true).M(6))), 14).M(0, 0, 0, 14));
            foreach (var d in drives.Take(4)) body.Children.Add(((FrameworkElement)DriveCard(d)).M(0, 0, 0, 10));

            if (junk == null || findings == null)
            {
                foreach (var (i, t, s) in new[]
                {
                    ("\uE9CE", L.T("Disk nega tölgan?", "Why is the disk full?", "Почему диск заполнен?"), L.T("Yaşirin va katta joy egallaganlarni topadi", "Finds hidden and heavy space users", "Находит скрытое и самое тяжёлое")),
                    ("\uE74D", L.T("Keraksiz fayllar", "Junk files", "Ненужные файлы"), L.T("Keş, yangilaniş qoldiqlari, xatolik nusxalari", "Caches, update leftovers, crash dumps", "Кэш, остатки обновлений, дампы")),
                    ("\uE8B7", L.T("Katta fayllar", "Large files", "Большие файлы"), L.T("Joy egallab yotgan unutilgan fayllar", "Forgotten files taking up space", "Забытые файлы, занимающие место")),
                }) body.Children.Add(Cols((0, Badge(i, 42)), (-1, V(Text(t, 16), Text(s, 13, Muted)).M(14))).M(4, 14));
            }
            else
            {
                body.Children.Add(Text(Fmt.Bytes(Safe), 44, null, FontWeights.Light).M(4, 8));
                body.Children.Add(Text(L.T("xavfsiz tozalaş mumkin", "safe to clean now", "можно безопасно очистить"), 14.5, Muted).M(4, 0, 0, 10));
                body.Children.Add(H(Btn(L.T("Tozalaş", "Clean", "Очистить"), "Glow", () => _ = CleanSelected()).M(0, 0, 10), Btn(L.T("Körib çiqiş", "Review", "Просмотреть"), "Ghost", () => Go(Page.Junk))).M(0, 0, 0, 20));
                body.Children.Add(Text(L.T("Eng köp joy olganlar", "Biggest space users", "Больше всего места занимают"), 16, null, FontWeights.SemiBold).M(4, 0, 0, 8));
                foreach (var f in findings.Take(5)) body.Children.Add(MiniFinding(f));
                body.Children.Add(H(Btn(L.T("Barça sabablar", "All reasons", "Все причины"), "Ghost", () => Go(Page.Why))).M(0, 8));
            }
            bool done = junk != null && findings != null;
            var round = Btn(done ? L.T("Qayta\ntekşiriş", "Scan\nagain", "Ещё раз") : L.T("Tekşiriş", "Scan", "Проверить"), "Round", () => _ = ScanAll());
            if (done) { round.Width = round.Height = 130; round.FontSize = 16; }
            round.Content = new TextBlock { Text = (string)round.Content, TextAlignment = TextAlignment.Center };
            var logo = new Image { Source = Logo, Width = done ? 120 : 190, Height = done ? 120 : 190 };
            var right = V(logo, round.M(0, 40)); right.VerticalAlignment = VerticalAlignment.Center;
            return Layout(Header(Pages[0].title, L.T("Diskni bir bosişda tekşiradi va tozalaydi", "Checks and cleans your disk in one click", "Проверяет и очищает диск одним нажатием")), Cols((-1, Scroll(body)), (260, right)), null);
        }

        UIElement MiniFinding(Finding f) => Cols((-1, Text(f.Title, 14)), (0, Text(Fmt.Bytes(f.Size), 14, Muted).M(12))).M(4, 0, 12, 8);

        UIElement WhyPage()
        {
            string title = L.T("Nega tölgan?", "Why is it full?", "Почему заполнен?");
            if (Tree == null || findings == null) return NeedScan(title, L.T("Diskni nima egallaganini sababi bilan körsatadi", "Shows what takes up space and why", "Показывает, что занимает место и почему"));
            var list = V();
            if (notice != null) list.Children.Add(Card(Text(notice, 14, null, null, true), 14).M(0, 0, 0, 10));
            if (parts != null)
            {
                long total = Math.Max(1, parts.Sum(x => x.Size)); var rows = V(Text(L.T("Band joy nimaga ketgan", "Where the used space went", "На что ушло занятое место"), 16, null, FontWeights.SemiBold).M(12, 4, 0, 6));
                foreach (var x in parts)
                {
                    var b = Btn("", "Row", () => { if (x.Node != null) { mapAt = x.Node; Go(Page.Map); } }); if (x.Node == null) b.Cursor = Cursors.Arrow;
                    var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 14 }; name.Inlines.Add(x.Title); name.Inlines.Add(new System.Windows.Documents.Run("   " + x.Why) { Foreground = Muted, FontSize = 12.5 });
                    b.Content = V(Cols((-1, name), (52, WithAlign(Text((x.Size * 100.0 / total).ToString("0") + "%", 13, Muted))), (84, new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = Text(Fmt.Bytes(x.Size), 14, null, FontWeights.SemiBold) }), (22, x.Node != null ? Icon("\uE76C", 11, Muted) : null)), Bar((double)x.Size / total, 4).M(0, 5));
                    b.Padding = new Thickness(12, 5, 8, 5); b.ToolTip = x.Why; rows.Children.Add(b);
                }
                list.Children.Add(Card(rows, 10).M(0, 0, 0, 16));
                list.Children.Add(Text(L.T("Aniq sabablar", "Specific causes", "Конкретные причины"), 16, null, FontWeights.SemiBold).M(4, 0, 0, 8));
            }
            if (findings.Count == 0) list.Children.Add(Text(L.T("Katta joy egallagan narsa topilmadi.", "Nothing unusually large was found.", "Ничего необычно большого не найдено."), 15, Muted));
            double max = Math.Max(1, findings.Select(f => f.Size).DefaultIfEmpty(1).Max());
            foreach (var f in findings)
            {
                var tags = H(Text(Fmt.Bytes(f.Size), 17, null, FontWeights.SemiBold));
                var info = V(Text(f.Title, 15.5, null, FontWeights.SemiBold), Text(f.Why, 13, Muted, null, true).M(0, 3));
                if (f.Path != null && f.Why != f.Path) info.Children.Add(Text(f.Path, 12, C("#99EDE0FF")).M(0, 3));
                if (f.Recent >= 200 << 20) info.Children.Add(Text(L.T("Oxirgi 7 kunda yangi yoki özgargan: ", "New or changed in the last 7 days: ", "Новое или изменённое за 7 дней: ") + Fmt.Bytes(f.Recent), 12.5, Orange).M(0, 4));
                info.Children.Add(Bar(f.Size / max, 4).M(0, 9));
                info.ToolTip = f.Path;
                Button b = f.Act == Act.None ? null : Btn(f.Button, "Ghost", () => _ = Do(f));
                list.Children.Add(Card(Cols((-1, info), (110, WithAlign(tags)), (0, b)), 16, 16).M(0, 0, 0, 9));
            }
            var d = drives.FirstOrDefault(x => x.Name == drive) ?? new Drv();
            string sub = L.T("Band: ", "Used: ", "Занято: ") + Fmt.Bytes(d.Total - d.Free) + " / " + Fmt.Bytes(d.Total) + "  ·  " + L.T("ölçandi: ", "measured: ", "измерено: ") + Fmt.Bytes(Tree.Size);
            return Layout(Header(title, sub, H(DrivePicker(), Btn(L.T("Qayta tekşiriş", "Rescan", "Проверить снова"), "Ghost", () => _ = ScanDisk()).M(10))), Scroll(list), null);
        }

        async Task Do(Finding f)
        {
            switch (f.Act)
            {
                case Act.Reveal: Tools.Reveal(f.Path); break;
                case Act.Protection: Tools.OpenSys("SystemPropertiesProtection.exe"); break;
                case Act.SearchOptions: Tools.OpenSys("control.exe", "srchadmin.dll"); break;
                case Act.Map: mapAt = f.Node; Go(Page.Map); break;
                case Act.Junk: if (junk == null) await ScanJunk(); Go(Page.Junk); break;
                case Act.HibernateOff:
                    if (!await Ask(f.Title, L.T("Gibernatsiya va «tez işga tuşiriş» öçadi, fayl diskdan yöqoladi. Oddiy uyqu rejimi işlayveradi. Qaytariş uçun administrator buyruq satrida: powercfg /hibernate on",
                        "Hibernation and fast startup will be turned off and the file removed. Normal sleep keeps working. To undo, run as administrator: powercfg /hibernate on",
                        "Гибернация и быстрый запуск отключатся, файл исчезнет. Обычный сон продолжит работать. Вернуть (от администратора): powercfg /hibernate on"), f.Button)) return;
                    await Tool(f, Tools.HibernateOff); break;
                case Act.ComponentStore:
                    if (!await Ask(f.Title, L.T("Windowsʼning DISM vositasi işga tuşadi. 5–30 daqiqa olişi mumkin, kompyuterni öçirmang.", "Windows' DISM tool will run. It may take 5–30 minutes; keep the PC on.", "Запустится средство Windows DISM. Может занять 5–30 минут, не выключайте ПК."), f.Button)) return;
                    await Tool(f, Tools.CleanComponentStore); break;
            }
        }

        async Task Tool(Finding f, Func<bool> work)
        {
            long before = Free(); bool ok = false;
            await Busy(f.Title, true, (p, ct) => ok = work());
            long got = Math.Max(0, Free() - before);
            if (ok) { findings.Remove(f); History.Add("VOSITA\t" + Fmt.Bytes(got) + "\t" + f.Title); }
            notice = ok ? f.Title + ": " + L.T("bajarildi, böşadi ", "done, freed ", "готово, освобождено ") + Fmt.Bytes(got)
                        : f.Title + ": " + L.T("Windows bu amalni bajara olmadi. Kompyuterni qayta yoqib, yana urinib köring.", "Windows couldn't complete this. Restart the PC and try again.", "Windows не смогла выполнить это. Перезагрузите ПК и повторите.");
            Render();
        }
        static long Free() { try { return new DriveInfo(Dirs.SystemRoot).TotalFreeSpace; } catch { return 0; } }

        UIElement JunkPage()
        {
            string title = L.T("Tozalaş", "Cleanup", "Очистка"), sub = L.T("Şaxsiy fayllaringizga tegilmaydi", "Your personal files are not touched", "Личные файлы не затрагиваются");
            var scan = Btn(junk == null ? L.T("Tekşiriş", "Scan", "Проверить") : L.T("Qayta tekşiriş", "Rescan", "Проверить снова"), junk == null ? "Glow" : "Ghost", () => _ = ScanJunk(true));
            var list = V();
            if (notice != null) list.Children.Add(Card(Cols((34, Icon("\uE73E", 20, Green)), (-1, Text(notice, 15, null, null, true).M(6))), 14).M(0, 0, 0, 10));
            if (junk == null) return Layout(Header(title, sub, scan), list, null);
            if (junk.Count == 0) list.Children.Add(Text(L.T("Hammasi toza.", "All clean.", "Всё чисто."), 16, Muted));
            var total = Text("", 14, Muted); Button go = null;
            void Sum() { total.Text = L.T("Tanlandi: ", "Selected: ", "Выбрано: ") + Fmt.Bytes(Safe); go.IsEnabled = Safe > 0; }
            go = Btn(L.T("Tozalaş", "Clean", "Очистить"), "Glow", () => _ = CleanSelected());
            foreach (var j in junk.OrderByDescending(j => j.Size))
            {
                var ck = new CheckBox { IsChecked = j.Selected && !j.Blocked, IsEnabled = !j.Blocked };
                System.Windows.Automation.AutomationProperties.SetName(ck, j.Title);
                ck.Click += (s, e) => { j.Selected = ck.IsChecked == true; Sum(); };
                Button look = j.Kind == JunkKind.RecycleBin ? Btn(L.T("Köriş", "View", "Открыть"), "Ghost", () => Tools.Open(Path.Combine(Dirs.Windows, "explorer.exe"), "shell:RecycleBinFolder"))
                    : j.Kind == JunkKind.OldWindows ? Btn(L.T("Köriş", "View", "Открыть"), "Ghost", () => Tools.Reveal(Dirs.SystemRoot + "Windows.old")) : null;
                list.Children.Add(Card(Cols((34, ck), (-1, V(Text(j.Title, 15, null, FontWeights.SemiBold), Text(j.Hint ?? j.Detail, 13, j.Hint != null || j.Irreversible ? Orange : Muted, null, true).M(0, 2))), (0, look), (100, new Border { Child = Text(Fmt.Bytes(j.Size), 15), HorizontalAlignment = HorizontalAlignment.Right })), 14, 14).M(0, 0, 0, 8));
            }
            Sum();
            return Layout(Header(title, sub, scan), Scroll(list), Cols((-1, null), (0, total), (0, go.M(16))).M(0, 14));
        }

        UIElement MapPage()
        {
            string title = L.T("Disk xaritasi", "Space Lens", "Карта диска");
            if (Tree == null) return NeedScan(title, L.T("Qaysi papka qança joy olganini körsatadi", "See what each folder takes up", "Сколько занимает каждая папка"));
            if (mapAt == null) mapAt = Tree;
            var at = mapAt;
            var foot = Footer(out var refresh);
            var list = V();
            var items = at.Dirs.Where(d => d.Size > 0).Select(d => (name: d.Name, path: d.Path, size: d.Size, dir: d, file: (BigFile)null))
                .Concat(at.Files.Select(f => (name: f.Name, path: f.Path, size: f.Size, dir: (Node)null, file: f))).OrderByDescending(x => x.size).ToList();
            foreach (var x in items.Take(150))
            {
                void Removed()
                {
                    if (x.dir != null) { at.Dirs.Remove(x.dir); at.Shrink(x.dir.Size, x.dir.Recent); } else { at.Files.Remove(x.file); at.Shrink(x.size, 0); }
                }
                var ck = Pick(x.path, x.size, Removed, refresh);
                var open = Btn("", "Row", () => { if (x.dir != null) { mapAt = x.dir; picked.Clear(); Render(); } else Tools.Reveal(x.path); });
                open.ToolTip = x.path;
                open.Content = V(Cols((28, Icon(x.dir != null ? "\uE8B7" : "\uE8A5", 16)), (-1, Text(x.name, 14).M(6)), (0, Text(Fmt.Bytes(x.size), 13.5, Muted).M(8))), Bar((double)x.size / Math.Max(1, at.Size), 3).M(34, 6));
                list.Children.Add(Cols((30, ck), (-1, open)));
            }
            long rest = at.Size - items.Take(150).Sum(x => x.size);
            if (rest > 0) list.Children.Add(Text(L.T("Mayda fayllar: ", "Small files: ", "Мелкие файлы: ") + Fmt.Bytes(rest), 13, Muted).M(42, 8));
            if (at.Denied) list.Children.Add(Text(L.T("Bu papka yopiq", "This folder is locked", "Папка закрыта"), 13, Orange).M(42, 8));

            var crumbs = new WrapPanel();
            var chain = new List<Node>(); for (var n = at; n != null; n = n.Parent) chain.Insert(0, n);
            foreach (var n in chain)
            {
                var b = Btn((n == chain[0] ? "" : "›  ") + n.Name, "Row", () => { mapAt = n; picked.Clear(); Render(); }); b.Padding = new Thickness(6, 3, 6, 3); b.FontSize = 13;
                crumbs.Children.Add(b);
            }
            var left = new DockPanel(); DockPanel.SetDock(crumbs, Dock.Top); left.Children.Add(crumbs); left.Children.Add(Scroll(list));
            var canvas = new Bubbles(items.Take(18).Select(x => (x.name, x.size, (Action)(() => { if (x.dir != null) { mapAt = x.dir; picked.Clear(); Render(); } }))).ToList());
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(Card(left, 12)); Grid.SetColumn(canvas, 1); g.Children.Add(canvas.M(18));
            return Layout(Header(title, at.Path + "  ·  " + Fmt.Bytes(at.Size), H(DrivePicker(), Btn(L.T("Qayta tekşiriş", "Rescan", "Проверить снова"), "Ghost", () => _ = ScanDisk()).M(10))), g, foot);
        }

        UIElement BigPage()
        {
            string title = L.T("Katta fayllar", "Large files", "Большие файлы");
            if (Tree == null) return NeedScan(title, L.T("100 MB dan katta fayllar", "Files over 100 MB", "Файлы больше 100 МБ"));
            var files = bigs ?? new List<(BigFile f, string path)>();
            var foot = Footer(out var refresh);
            var list = V();
            if (files.Count == 0) list.Children.Add(Text(L.T("Katta fayl topilmadi.", "No large files found.", "Больших файлов нет."), 15, Muted));
            foreach (var (f, path) in files)
            {
                var ck = Pick(path, f.Size, () => { bigs?.RemoveAll(x => x.f == f); f.Dir.Files.Remove(f); f.Dir.Shrink(f.Size, 0); }, refresh);
                var open = Btn("", "Row", () => Tools.Reveal(path)); open.ToolTip = path;
                open.Content = Cols((-1, V(Text(f.Name, 14), Text(f.Dir.Path, 12, Muted))), (100, WithAlign(Text(f.Date.ToString("dd.MM.yyyy"), 12.5, Muted))), (90, new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = Text(Fmt.Bytes(f.Size), 14) }));
                list.Children.Add(Cols((30, ck), (-1, open)));
            }
            return Layout(Header(title, L.T("Tizim fayllari körsatilmaydi. Tanlanganlar Savatga ketadi", "System files are hidden. Selected files go to the Recycle Bin", "Системные файлы скрыты. Выбранное уходит в Корзину"), DrivePicker()), Card(Scroll(list), 12), foot);
        }

        UIElement AppsPage()
        {
            var list = V();
            if (apps == null) { list.Children.Add(Text(L.T("Yuklanmoqda…", "Loading…", "Загрузка…"), 15, Muted).M(8, 8)); _ = LoadApps(); }
            foreach (var a in apps ?? new List<InstalledApp>())
                list.Children.Add(Cols((-1, V(Text(a.Name, 14.5), Text(a.Publisher + (a.Date is DateTime d ? (a.Publisher == "" ? "" : "  ·  ") + d.ToString("dd.MM.yyyy") : ""), 12.5, Muted))),
                    (90, new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = Text(a.Size > 0 ? Fmt.Bytes(a.Size) : "—", 14) }), (0, Btn(L.T("Öçiriş", "Uninstall", "Удалить"), "Ghost", () => a.StartUninstall()).M(16))).M(8, 7, 0, 7));
            var right = H(Btn(L.T("Store ilovalari", "Store apps", "Приложения Store"), "Ghost", () => Tools.Open("ms-settings:appsfeatures")), Btn(L.T("Yangilaş", "Refresh", "Обновить"), "Ghost", () => { apps = null; Render(); }).M(8));
            return Layout(Header(L.T("Ilovalar", "Applications", "Приложения"), L.T("Eng köp joy oladiganlari yuqorida", "Largest first", "Самые большие сверху"), right), Card(Scroll(list), 12), null);
        }

        async Task LoadApps()
        {
            if (appsLoading) return;
            appsLoading = true; trees.TryGetValue(Dirs.SystemRoot, out var t);
            try { apps = await Task.Run(() => InstalledApp.All(t)); } finally { appsLoading = false; }
            if (page == Page.Apps && !busy) Render();
        }

        // ---------------- Tanlash va Savatga yuborish ----------------
        CheckBox Pick(string path, long size, Action removed, Action refresh)
        {
            bool prot = Safety.IsProtected(path, false);
            var ck = new CheckBox { IsEnabled = !prot, IsChecked = picked.ContainsKey(path) };
            System.Windows.Automation.AutomationProperties.SetName(ck, path);
            ToolTipService.SetShowOnDisabled(ck, true);
            if (prot) ck.ToolTip = L.T("Himoyalangan: tizim yoki dastur papkasi", "Protected: system or program folder", "Защищено: системная папка или программа");
            ck.Click += (s, e) => { if (ck.IsChecked == true) picked[path] = (size, removed); else picked.Remove(path); refresh(); };
            return ck;
        }

        UIElement Footer(out Action refresh)
        {
            var t = Text(notice ?? "", 14, Muted);
            var b = Btn(L.T("Savatga yuboriş", "Move to Recycle Bin", "В Корзину"), "Glow", () => _ = TrashPicked()); b.IsEnabled = picked.Count > 0;
            refresh = () => { b.IsEnabled = picked.Count > 0; t.Text = picked.Count == 0 ? "" : picked.Count + L.T(" ta tanlandi · ", " selected · ", " выбрано · ") + Fmt.Bytes(picked.Values.Sum(x => x.size)); };
            return Cols((-1, t), (0, b.M(16))).M(0, 14);
        }

        async Task TrashPicked()
        {
            if (picked.Count == 0) return;
            var items = picked.ToList(); long size = items.Sum(i => i.Value.size);
            string names = string.Join("\n", items.Take(6).Select(i => i.Key)) + (items.Count > 6 ? "\n…" : "");
            if (!await Ask(L.T("Savatga yuborilsinmi?", "Move to Recycle Bin?", "Переместить в Корзину?") + " " + Fmt.Bytes(size), names, L.T("Savatga yuboriş", "Move", "Переместить"))) return;
            var owner = new WindowInteropHelper(this).Handle; var done = new List<Action>(); long moved = 0; int failed = 0;
            await Busy(L.T("Savatga yuborilmoqda", "Moving", "Перемещение"), true, (p, ct) =>
            {
                for (int i = 0; i < items.Count; i++)
                {
                    p((double)i / items.Count, items[i].Key);
                    if (Remover.ToTrash(items[i].Key, items[i].Value.size, owner)) { done.Add(items[i].Value.removed); moved += items[i].Value.size; } else failed++;
                }
            }, sta: true);
            foreach (var d in done) d();
            picked.Clear(); junk = null; await Refind();
            notice = (moved > 0 ? Fmt.Bytes(moved) + L.T(" Savatga ketdi. Joy böşaşi uçun Savatni böşating.", " moved. Empty the Recycle Bin to free the space.", " в Корзине. Очистите её, чтобы освободить место.") : "")
                + (failed > 0 ? "  " + failed + L.T(" tasi öçmadi (oçiq bölişi mumkin).", " couldn't be moved (may be open).", " не удалось (возможно, открыты).") : "");
            Render();
        }

        // ---------------- Amallar ----------------
        async Task Refind()
        {
            var t = Tree; var r = t == null ? default : await Task.Run(() => Analyze(t));
            if (t != Tree) return;   // shu orada boshqa disk tanlangan
            findings = r.f; bigs = r.b; parts = r.parts;
            if (mapAt != null && mapAt.Path.Substring(0, 3) != drive) mapAt = Tree;
        }

        static (List<Finding> f, List<(BigFile, string)> b, List<Finding> parts) Analyze(Node t) => (Diagnosis.Run(t),
            t.All().SelectMany(n => n.Files).Where(f => f.Size >= 100 << 20).OrderByDescending(f => f.Size).Select(f => (f, path: f.Path)).Where(x => !Safety.IsProtected(x.path)).Take(200).ToList(), Diagnosis.Breakdown(t, t.Size + Diagnosis.Unaccounted(t)));

        async Task ScanAll() { drive = Dirs.SystemRoot; if (await ScanDisk(false)) await ScanJunk(true, false); page = Page.Smart; Render(); }

        async Task<bool> ScanDisk(bool render = true)
        {
            Node t = null; (List<Finding> f, List<(BigFile, string)> b, List<Finding> parts) f = default; var root = drive; string title = L.T("Disk tekşirilmoqda", "Scanning disk", "Проверка диска") + " " + root;
            long used = 1; try { var d = new DriveInfo(root); used = Math.Max(1, d.TotalSize - d.TotalFreeSpace); } catch { }
            await Busy(title, false, (p, ct) =>
            {
                var s = new Scanner(ct);
                using (new Timer(_ => p(Math.Min(.99, (double)Interlocked.Read(ref s.Bytes) / used), Interlocked.Read(ref s.Count).ToString("N0") + L.T(" ta fayl", " files", " файлов") + "  ·  " + s.Current), null, 0, 200)) t = s.Scan(root);
                p(.99, L.T("Natija hisoblanmoqda", "Working out the results", "Подсчёт результатов")); f = Analyze(t);
            });
            if (t == null || f.f == null) { if (render) Render(); return false; }
            trees[root] = t; mapAt = t; findings = f.f; bigs = f.b; parts = f.parts; apps = null; picked.Clear(); notice = null;
            if (render) Render();
            return true;
        }

        async Task ScanJunk(bool force = false, bool render = true)
        {
            if (junk != null && !force) return;
            List<JunkItem> r = null;
            await Busy(L.T("Keraksiz fayllar qidirilmoqda", "Looking for junk", "Поиск ненужных файлов"), false, (p, ct) => r = Junk.Scan((x, s) => { ct.ThrowIfCancellationRequested(); p(x, s); }, ct));
            if (r != null) { junk = r; notice = null; }
            if (render) Render();
        }

        async Task CleanSelected()
        {
            var items = junk.Where(j => j.Selected && !j.Blocked && j.Size > 0).ToList();
            if (items.Count == 0) return;
            var hard = items.Where(i => i.Irreversible).ToList();
            if (hard.Count > 0 && !await Ask(L.T("Qaytarib bölmaydi", "This can't be undone", "Это нельзя отменить"), string.Join("\n", hard.Select(h => h.Title + " · " + Fmt.Bytes(h.Size) + "\n" + h.Detail)), L.T("Baribir öçiriş", "Delete anyway", "Всё равно удалить"))) return;
            long freed = 0;
            await Busy(L.T("Tozalanmoqda", "Cleaning", "Очистка"), true, (p, ct) =>
            { for (int i = 0; i < items.Count; i++) { p((double)i / items.Count, items[i].Title); freed += Junk.Clean(items[i]); } });
            await ScanJunk(true, false);
            // Xarita ham haqiqatga mos bo'lsin: eski o'lchov endi noto'g'ri
            trees.Remove(Dirs.SystemRoot); mapAt = null; findings = null; bigs = null;
            notice = L.T("Böşatildi: ", "Freed: ", "Освобождено: ") + Fmt.Bytes(freed) + L.T(". Hozir böş joy: ", ". Free space now: ", ". Сейчас свободно: ") + Fmt.Bytes(Free());
            Render();
        }

        // ---------------- Oynacha: jarayon va savol ----------------
        async Task Busy(string title, bool uncancellable, Action<Action<double, string>, CancellationToken> work, bool sta = false)
        {
            if (busy) return;
            busy = true; critical = uncancellable; cancel = new CancellationTokenSource(); var ct = cancel.Token;
            var pct = Text("", 34, null, FontWeights.Light); var what = Text("", 12.5, Muted); what.MaxWidth = 420; what.TextTrimming = TextTrimming.CharacterEllipsis;
            var time = Text("", 12.5, Muted);
            var fill = new Border { CornerRadius = new CornerRadius(3), Background = Orchid, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var bar = new Grid { Width = 420, Height = 6 }; bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = C("#1FFFFFFF") }); bar.Children.Add(fill);
            var panel = V(WithAlign(Text(title, 20, null, FontWeights.SemiBold)), WithAlign(pct).M(0, 12, 0, 12), bar, WithAlign(what).M(0, 12), WithAlign(time).M(0, 4));
            if (!uncancellable) panel.Children.Add(WithAlign(Btn(L.T("Töxtatiş", "Stop", "Остановить"), "Ghost", () => cancel.Cancel())).M(0, 18));
            Overlay(panel);
            Exception err = null;
            double lastX = 0; string lastS = ""; var sw = System.Diagnostics.Stopwatch.StartNew();
            void Report(double x, string s) { lastS = s; Volatile.Write(ref lastX, x); }
            void Tick() { pct.Text = (int)(lastX * 100) + "%"; fill.Width = 420 * Math.Max(0, Math.Min(1, lastX)); what.Text = lastS; time.Text = sw.Elapsed.ToString(@"m\:ss"); }
            var ui = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; ui.Tick += (s, e) => Tick(); ui.Start(); Tick();
            var tcs = new TaskCompletionSource<bool>();
            // Savat uchun STA oqim kerak (Windows Shell)
            var th = new Thread(() => { try { work(Report, ct); } catch (OperationCanceledException) { } catch (AggregateException a) when (ct.IsCancellationRequested) { _ = a; } catch (Exception e) { err = e; } tcs.SetResult(true); }, 16 << 20) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            if (sta) th.SetApartmentState(ApartmentState.STA);
            th.Start();
            await tcs.Task;
            ui.Stop(); await LoadDrives();
            busy = critical = false; overlay.Visibility = Visibility.Collapsed; overlay.Children.Clear(); shell.IsEnabled = true;
            if (err != null) { History.Add("XATO\t" + err);
#if SELFTEST
                throw err;
#endif
#pragma warning disable CS0162
                await Ask(L.T("Xatolik", "Error", "Ошибка"), err.Message, "OK", false); }
        }

        void Overlay(UIElement content)
        {
            overlay.Children.Clear(); overlay.Background = C("#B3120530");
            overlay.Children.Add(new Border { Child = content, Background = C("#F02E1266"), BorderBrush = C("#55FFFFFF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(24), Padding = new Thickness(36, 28, 36, 28), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 640 });
            overlay.Visibility = Visibility.Visible; shell.IsEnabled = false;
        }

        Task<bool> Ask(string title, string text, string ok, bool canCancel = true)
        {
#if SELFTEST
            throw new InvalidOperationException(title + ": " + text); // sinovda javob beradigan odam yo'q
#pragma warning disable CS0162
#endif
            var tcs = new TaskCompletionSource<bool>();
            void End(bool r) { overlay.Visibility = Visibility.Collapsed; overlay.Children.Clear(); shell.IsEnabled = true; tcs.TrySetResult(r); }
            var no = canCancel ? Btn(L.T("Bekor qiliş", "Cancel", "Отмена"), "Ghost", () => End(false)).M(0, 0, 10) : null; if (no != null) no.IsCancel = true;
            var row = H(no, Btn(ok, "Glow", () => End(true))); row.HorizontalAlignment = HorizontalAlignment.Right;
            Overlay(V(Text(title, 20, null, FontWeights.SemiBold, true), Text(text, 14, Muted, null, true).M(0, 12, 0, 22), row));
            return tcs.Task;
        }

        // ---------------- Faollashtirish ----------------
        UIElement Activation()
        {
            var box = new TextBox { FontSize = 20, FontFamily = new FontFamily("Consolas"), Foreground = White, CaretBrush = White, Background = C("#1FFFFFFF"), BorderBrush = C("#4DFFFFFF"), Padding = new Thickness(14, 12, 14, 12), CharacterCasing = CharacterCasing.Upper, Width = 400, HorizontalAlignment = HorizontalAlignment.Left };
            var err = Text(License.Error ?? "", 13.5, Red, null, true).M(0, 10);
            Button b = null;
            async void Go()
            {
                if (box.Text.Trim().Length < 10) return;
                b.IsEnabled = false; b.Content = L.T("Tekşirilmoqda…", "Checking…", "Проверка…"); err.Text = "";
                if (await License.Activate(box.Text)) { Render(); return; }
                b.IsEnabled = true; b.Content = L.T("Faollaştiriş", "Activate", "Активировать"); err.Text = License.Error;
            }
            b = Btn(L.T("Faollaştiriş", "Activate", "Активировать"), "Glow", Go); b.HorizontalAlignment = HorizontalAlignment.Left;
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) Go(); };
            var right = V(Text(L.T("Max Cleanʼni faollaştiring", "Activate Max Clean", "Активируйте Max Clean"), 34, null, FontWeights.Light),
                Text(L.T("Kalitni kiriting. U faqat şu kompyuterga boğlanadi.", "Enter your key. It will be tied to this computer.", "Введите ключ. Он привяжется к этому компьютеру."), 15, Muted, null, true).M(0, 10, 0, 22), box, err, b.M(0, 16),
                Text(L.T("Internet bir marta kerak, keyin internetsiz ham işlaydi.", "Needs internet once, then works offline.", "Интернет нужен один раз, дальше работает офлайн."), 12.5, Muted).M(0, 16));
            right.Width = 440;
            var row = H(new Image { Source = Logo, Width = 230, Height = 230 }.M(0, 0, 56), right); row.HorizontalAlignment = HorizontalAlignment.Center; row.VerticalAlignment = VerticalAlignment.Center;
            right.VerticalAlignment = VerticalAlignment.Center;
            return row;
        }

#if SELFTEST
        internal async Task ScanForTest() => await ScanAll();
#endif
    }

    /// Papkalar doiralar ko'rinishida: kattasi markazda, qolganlari atrofida
    class Bubbles : Canvas
    {
        readonly List<(string name, long size, Action click)> items;
        public Bubbles(List<(string, long, Action)> items) { this.items = items; ClipToBounds = true; SizeChanged += (s, e) => Draw(); }

        void Draw()
        {
            Children.Clear();
            if (items.Count == 0 || ActualWidth < 50 || ActualHeight < 50) return;
            double max = items[0].size;
            var placed = new List<(double x, double y, double r)>();
            foreach (var it in items)
            {
                double r = Math.Max(14, 100 * Math.Sqrt(it.size / max)), x = 0, y = 0;
                for (double a = 0; ; a += .15)
                {
                    double d = a * 4; x = Math.Cos(a) * d; y = Math.Sin(a) * d;
                    if (placed.All(p => Math.Sqrt((p.x - x) * (p.x - x) + (p.y - y) * (p.y - y)) >= p.r + r + 6)) break;
                }
                placed.Add((x, y, r));
            }
            double l = placed.Min(p => p.x - p.r), t = placed.Min(p => p.y - p.r), w = placed.Max(p => p.x + p.r) - l, h = placed.Max(p => p.y + p.r) - t;
            double k = Math.Min(1.3, Math.Min(ActualWidth / w, ActualHeight / h) * .98), ox = (ActualWidth - w * k) / 2, oy = (ActualHeight - h * k) / 2;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i]; double r = placed[i].r * k;
                var inner = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                if (r > 30)
                {
                    foreach (var tb in new[] { Text(it.name, r > 60 ? 14 : 11, null, FontWeights.SemiBold), Text(Fmt.Bytes(it.size), r > 60 ? 13 : 10.5, Muted) })
                    { tb.TextAlignment = TextAlignment.Center; tb.MaxWidth = r * 1.7; inner.Children.Add(tb); }
                }
                var b = new Border { Width = r * 2, Height = r * 2, CornerRadius = new CornerRadius(r), Child = inner, BorderBrush = C("#80FFFFFF"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = it.name + "  ·  " + Fmt.Bytes(it.size),
                    Background = new RadialGradientBrush(Color.FromArgb(90, 255, 255, 255), Color.FromArgb(110, 134, 40, 160)) { GradientOrigin = new Point(.5, .2) } };
                b.MouseLeftButtonUp += (s, e) => it.click();
                SetLeft(b, ox + (placed[i].x - placed[i].r - l) * k); SetTop(b, oy + (placed[i].y - placed[i].r - t) * k);
                Children.Add(b);
            }
        }
    }
}
