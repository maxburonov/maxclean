using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MaxClean
{
    /// Haqiqiy Windows'da ishlaydigan sinovlar. DIQQAT: --clean kompyuterni chinakam tozalaydi (faqat CI uchun).
    static class SelfTest
    {
        static int failed;
        static string logFile;
        static void Say(string s) { File.AppendAllText(logFile, s + "\r\n", Encoding.UTF8); }
        static void Check(string name, bool ok, string extra = "") { Say((ok ? "OK    " : "FAIL  ") + name + (extra == "" ? "" : "  [" + extra + "]")); if (!ok) failed++; }

        public static int Run(string[] args)
        {
            var outDir = args[0]; Directory.CreateDirectory(outDir); logFile = Path.Combine(outDir, "result.txt");
            try
            {
                if (args.Contains("--core")) { Signatures(); SafetyRules(); Uninstall(); Files(outDir); }
                if (args.Contains("--clean")) RealClean();
                if (args.Contains("--ui")) Shots(outDir);
            }
            catch (Exception e) { Say("FAIL  " + e); failed++; }
            Say(failed == 0 ? "ALL OK" : failed + " FAILED");
            return failed;
        }

        static byte[] Hex(string h) => Enumerable.Range(0, h.Length / 2).Select(i => Convert.ToByte(h.Substring(i * 2, 2), 16)).ToArray();

        static void Signatures()
        {
            // RFC 8032, 7.1
            var v = new[]
            {
                ("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a", "", "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b"),
                ("3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c", "72", "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00"),
                ("fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025", "af82", "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a"),
            };
            foreach (var (pk, m, s) in v)
            {
                Check("ed25519 valid", Ed25519.Verify(Hex(s), Hex(m), Hex(pk)));
                var bad = Hex(s); bad[5] ^= 1; Check("ed25519 bad sig", !Ed25519.Verify(bad, Hex(m), Hex(pk)));
                Check("ed25519 bad msg", !Ed25519.Verify(Hex(s), Hex(m + "00"), Hex(pk)));
            }
            Check("license garbage", License.Verify("abc.def", License.MachineId) == null && License.Verify("", "") == null);
            Check("machine id", License.MachineId.Length == 64);
        }

        static void SafetyRules()
        {
            string h = Dirs.Home;
            foreach (var p in new[] { @"C:\", "C:", "", @"C:\Windows", @"C:\Windows\System32\x.dll", @"c:\windows\Temp\a", @"C:\Program Files\App", @"C:\Program Files (x86)", @"C:\Users", h, h + @"\Documents", h + @"\Desktop\", h + @"\AppData", h + @"\AppData\Local", h + @"\AppData\Roaming\Microsoft", h + @"\AppData\Local\Packages",
                @"C:\Users\SomeoneElse\file.zip", @"C:\pagefile.sys", @"C:\hiberfil.sys", @"D:\System Volume Information\x", @"D:\$RECYCLE.BIN", h + @"\Documents\..\..\..\Windows", @"\\server\share\x", @"C:\Windows.", @"C:\ProgramData", @"C:\ProgramData\Microsoft\x" })
                Check("protected " + p, Safety.IsProtected(p));
            foreach (var p in new[] { h + @"\Downloads\movie.mkv", h + @"\Documents\old", h + @"\AppData\Local\SomeApp", @"C:\Games\x", @"D:\Backup", @"C:\ProgramData\SomeApp" })
                Check("allowed " + p, !Safety.IsProtected(p));
        }

        static void Sh(string cmd) { using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + cmd) { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(); }
        static string Put(string p, int size, bool old)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, new byte[size]);
            if (old) Age(p); return p;
        }
        static void Age(string p)
        {
            var t = DateTime.Now.AddDays(-10);
            if (Directory.Exists(p)) { Directory.SetCreationTime(p, t); Directory.SetLastWriteTime(p, t); } else { File.SetCreationTime(p, t); File.SetLastWriteTime(p, t); }
        }

        static void Files(string outDir)
        {
            string b = Path.Combine(Dirs.Home, "mxtest"), outside = Path.Combine(Dirs.Home, "mxoutside");
            foreach (var d in new[] { b, outside }) if (Directory.Exists(d)) Remover.DeleteTree(d);
            Put(outside + @"\precious.bin", 3 << 20, true); Age(outside);

            // O'lchash
            Put(b + @"\scan\a.bin", 2 << 20, false); Put(b + @"\scan\sub\b.bin", 5 << 20, true);
            Sh($"mklink /J \"{b}\\scan\\link\" \"{outside}\"");
            Put(b + @"\scan\sparse.bin", 0, true); Sh($"fsutil sparse setflag \"{b}\\scan\\sparse.bin\""); using (var f = File.OpenWrite(b + @"\scan\sparse.bin")) f.SetLength(500L << 20);
            Say("scan"); var n = new Scanner().Scan(b + @"\scan");
            Check("junction created", Directory.Exists(b + @"\scan\link"));
            Check("scan size, junction skipped, sparse = 0", n.Size == 7 << 20, n.Size.ToString());
            Check("recent", n.Recent == 2 << 20, n.Recent.ToString());
            Check("find", n.Find(b + @"\SCAN\Sub")?.Size == 5 << 20 && n.Find(b + @"\scan\nope") == null);
            Put(b + @"\wof\c.txt", 0, true); File.WriteAllText(b + @"\wof\c.txt", string.Concat(Enumerable.Range(0, 900000).Select(i => i + " "))); long full = new Scanner().Scan(b + @"\wof").Size;
            Sh($"compact /c /exe:lzx \"{b}\\wof\\c.txt\""); long lzx = new Scanner().Scan(b + @"\wof").Size; Check("wof size", lzx > 0 && lzx < full, full + " -> " + lzx);
            Put(b + @"\hl\a.bin", 2 << 20, true); Sh($"mklink /H \"{b}\\hl\\b.bin\" \"{b}\\hl\\a.bin\"");
            Check("hardlink once", File.Exists(b + @"\hl\b.bin") && new Scanner().Scan(b + @"\hl").Size == 2 << 20);
            var deep = @"\\?\" + b + @"\deep\" + string.Join("\\", Enumerable.Repeat(new string('x', 60), 8)); Directory.CreateDirectory(deep); File.WriteAllBytes(deep + @"\f.bin", new byte[1 << 20]);
            Check("long path scan", new Scanner().Scan(b + @"\deep").Size == 1 << 20);
            Remover.DeleteTree(b + @"\deep"); Check("long path delete", !Directory.Exists(b + @"\deep"));

            // Junction ortidagi fayl o'chmasin
            Remover.DeleteTree(b + @"\scan");
            Check("DeleteTree", !Directory.Exists(b + @"\scan")); Check("junction target survives DeleteTree", File.Exists(outside + @"\precious.bin"));

            // Temp qoidasi
            string t = b + @"\temp";
            Put(t + @"\old\in\x.bin", 1 << 20, true); Put(t + @"\new\y.bin", 1 << 20, false); Put(t + @"\mixed\old.bin", 1 << 20, true); Put(t + @"\mixed\new.bin", 1 << 20, false);
            Put(t + @"\open\z.bin", 1 << 20, true); Put(t + @"\oldfile.tmp", 1 << 20, true); Put(t + @"\newfile.tmp", 1 << 20, false); var ro = Put(t + @"\ro.tmp", 1 << 20, true); File.SetAttributes(ro, FileAttributes.ReadOnly);
            Sh($"mklink /J \"{t}\\jl\" \"{outside}\"");
            foreach (var d in new[] { t + @"\old\in", t + @"\old", t + @"\mixed", t + @"\open" }) Age(d);
            var item = new JunkItem { Id = "t", Title = "test", Roots = { t }, Units = true, MinAgeHours = 48 };
            using (File.Open(t + @"\open\z.bin", FileMode.Open, FileAccess.Read, FileShare.Read)) Check("temp freed", Junk.Clean(item) == 3 << 20);
            Check("temp old gone", !Directory.Exists(t + @"\old") && !File.Exists(t + @"\oldfile.tmp") && !File.Exists(ro));
            Check("temp new, mixed, open kept", File.Exists(t + @"\new\y.bin") && File.Exists(t + @"\mixed\old.bin") && File.Exists(t + @"\open\z.bin") && File.Exists(t + @"\newfile.tmp"));
            Check("temp junction target kept", File.Exists(outside + @"\precious.bin"));
            Sh($"mklink /J \"{b}\\rootlink\" \"{outside}\"");
            Junk.Clean(new JunkItem { Id = "t", Title = "test", Roots = { b + @"\rootlink" } }); Check("junction root refused", File.Exists(outside + @"\precious.bin"));

            // Nom filtri: faqat MEMORY.DMP
            Put(b + @"\w\MEMORY.DMP", 1 << 20, true); Put(b + @"\w\explorer.exe", 1 << 20, true); Put(b + @"\w\sub\MEMORY.DMP", 1 << 20, true);
            var dump = Junk.Rules().First(r => r.Id == "memdmp"); dump.Roots = new List<string> { b + @"\w" }; Junk.Clean(dump);
            Check("filter", !File.Exists(b + @"\w\MEMORY.DMP") && File.Exists(b + @"\w\explorer.exe") && File.Exists(b + @"\w\sub\MEMORY.DMP"));

            // Brauzer ochiq bo'lsa tegilmaydi
            Put(b + @"\c\x.bin", 1 << 20, true);
            Check("running app blocked", Junk.Clean(new JunkItem { Id = "x", Title = "x", Roots = { b + @"\c" }, Processes = new[] { Process.GetCurrentProcess().ProcessName } }) == 0 && File.Exists(b + @"\c\x.bin"));

            Say("trash");
            long bin = Native.BinSize(); var tr = Put(b + @"\trash me'ö.bin", 4 << 20, true);
            bool ok = false; var th = new System.Threading.Thread(() => ok = Remover.ToTrash(tr, 4 << 20, IntPtr.Zero)); th.SetApartmentState(System.Threading.ApartmentState.STA); th.Start(); th.Join();
            Check("to trash", ok && !File.Exists(tr) && Native.BinSize() >= bin + (4 << 20), bin + " -> " + Native.BinSize());
            Check("trash refuses protected", !Remover.ToTrash(@"C:\Windows\notepad.exe", 1, IntPtr.Zero) && File.Exists(@"C:\Windows\notepad.exe"));
            Remover.DeleteTree(b); Remover.DeleteTree(outside);
        }

        static void Uninstall()
        {
            var a = InstalledApp.Parse("\"C:\\Program Files\\A B\\un.exe\" /S"); Check("parse quoted", a.file == @"C:\Program Files\A B\un.exe" && a.args == "/S");
            a = InstalledApp.Parse(@"C:\Program Files\A B\un.exe _?=1"); Check("parse bare", a.file == @"C:\Program Files\A B\un.exe" && a.args == "_?=1");
            a = InstalledApp.Parse("MsiExec.exe /I{X}"); Check("parse msi", a.file.EndsWith(@"System32\msiexec.exe", StringComparison.OrdinalIgnoreCase) && a.args == "/X{X}");
        }

        static void RealClean()
        {
            var running = new[] { "wuauserv", "bits", "DoSvc" }.Where(s => { try { return new ServiceController(s).Status == ServiceControllerStatus.Running; } catch { return false; } }).ToList();
            foreach (var j in Junk.Scan((x, n) => Say("measuring " + n)))
            {
                if (j.Kind == JunkKind.OldWindows) { Say("skip " + j.Id); continue; }
                Say("cleaning " + j.Id); long before = j.Size, freed = Junk.Clean(j);
                Say($"CLEAN {j.Id,-22} {Fmt.Bytes(before),10} -> {Fmt.Bytes(freed),10} {(j.Blocked ? j.Hint : "")}");
            }
            System.Threading.Thread.Sleep(3000);
            foreach (var s in running) Check("service back: " + s, new ServiceController(s).Status != ServiceControllerStatus.Stopped, new ServiceController(s).Status.ToString());
        }

        static void ScanSpeed()
        {
            var sc = new Scanner(); var sw = Stopwatch.StartNew();
            using (new System.Threading.Timer(_ => Say($"  {sw.Elapsed.TotalSeconds:0}s {Fmt.Bytes(sc.Bytes)} {sc.Count} items {sc.Current} threads {Process.GetCurrentProcess().Threads.Count} cpu {Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds:0}s"), null, 5000, 10000))
            {
                var t = sc.Scan(Dirs.SystemRoot); Say($"scan speed {sw.Elapsed.TotalSeconds:0.0} s, {sc.Count} items, {Fmt.Bytes(t.Size)}"); sw.Restart();
                Diagnosis.Run(t); Say($"scan diagnosis {sw.Elapsed.TotalSeconds:0.0} s");
            }
        }

        static void Shots(string dir)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Say("scan threads on this disk: " + Scanner.ThreadsFor(Dirs.SystemRoot)); Scanner.ForceThreads = 48; // CI diski tarmoqda, har murojaati juda sekin
            Exception err = null;
            app.Startup += async (s, e) =>
            {
                try
                {
                    L.Current = Lang.uz;
                    var w = new MainWindow { Width = 1180, Height = 780, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 }; w.Show();
                    await Shot(w, dir, "0-start");
                    Say("scanning"); var sw = Stopwatch.StartNew(); await Timed("cold scan, 48 threads", 3000, w.ScanForTest); Say("threads " + Process.GetCurrentProcess().Threads.Count); Say("scan time " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s");
                    var t = w.trees[Dirs.SystemRoot]; var d = new DriveInfo(Dirs.SystemRoot); long used = d.TotalSize - d.TotalFreeSpace;
                    Check("measured vs used", Math.Abs(t.Size - used) < used * .05, Fmt.Bytes(t.Size) + " / " + Fmt.Bytes(used));
                    foreach (var f in Diagnosis.Run(t)) Say($"WHY {Fmt.Bytes(f.Size),10}  {f.Title}  {f.Path}  [{f.Act}] recent {Fmt.Bytes(f.Recent)}");
                    var parts = Diagnosis.Breakdown(t, used); foreach (var x in parts) Say($"WHY PART {Fmt.Bytes(x.Size),10}  {x.Title}");
                    Check("breakdown sums to used", Math.Abs(parts.Sum(x => x.Size) - used) < used * .03, Fmt.Bytes(parts.Sum(x => x.Size)));
                    Scanner.ForceThreads = null; sw.Restart(); await Timed("scan with real thread count", 250, w.ScanForTest); Say("scan time " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s"); t = w.trees[Dirs.SystemRoot];
                    int i = 1;
                    await Shot(w, dir, "1-smart");
                    foreach (var p in new[] { Page.Why, Page.Junk, Page.Map, Page.Big, Page.Apps }) { await Timed("page " + p, 250, () => { w.Go(p); return Task.CompletedTask; }); await Shot(w, dir, ++i + "-" + p); }
                    foreach (var l in new[] { Lang.en, Lang.ru }) { L.Current = l; foreach (Page p in Enum.GetValues(typeof(Page))) { w.Go(p); await Task.Delay(50); } }
                    w.Go(Page.Map); foreach (var dn in t.All().OrderByDescending(x => x.Dirs.Count).Take(3)) await Timed("map " + dn.Dirs.Count + " dirs", 250, () => { w.mapAt = dn; w.Render(); return Task.CompletedTask; });
                    w.Go(Page.Why); w.Width = 960; w.Height = 640; await Shot(w, dir, "7-why-ru-small");
                }
                catch (Exception x) { err = x; }
                app.Shutdown();
            };
            app.DispatcherUnhandledException += (s, e) => { err = e.Exception; e.Handled = true; app.Shutdown(); };
            app.Run();
            Check("ui", err == null, err?.ToString() ?? "");
        }

        /// Oyna oqimi eng uzoq qancha vaqt javob bermadi (ms)
        class Stall : IDisposable
        {
            readonly DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) }; readonly Stopwatch sw = Stopwatch.StartNew(); long last; public long Max, At; public int Over; int g2 = GC.CollectionCount(2); public int G2 => GC.CollectionCount(2) - g2;
            public Stall() { t.Tick += (s, e) => { var d = sw.ElapsedMilliseconds - last; if (d > 250) Over++; if (d > Max) { Max = d; At = last; } last = sw.ElapsedMilliseconds; }; t.Start(); }
            public void Dispose() => t.Stop();
        }

        static async Task Timed(string name, int limit, Func<Task> work)
        {
            using (var st = new Stall()) { await work(); await Task.Delay(500); Check("stall " + name, st.Max <= limit, $"{st.Max} ms at {st.At / 1000}s, over 250ms: {st.Over}, gen2: {st.G2}"); }
        }

        static async Task Shot(Window w, string dir, string name)
        {
            await Task.Delay(400); await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            var c = (FrameworkElement)w.Content; var b = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32); b.Render(c);
            var enc = new JpegBitmapEncoder { QualityLevel = 80 }; enc.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(Path.Combine(dir, name + ".jpg"))) enc.Save(f);
        }
    }
}
