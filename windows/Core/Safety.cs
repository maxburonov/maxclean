using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MaxClean
{
    /// Qo'lda tanlab o'chirishda tegib bo'lmaydigan joylar
    static class Safety
    {
        static readonly StringComparison IC = StringComparison.OrdinalIgnoreCase;
        static readonly string Root = Dirs.SystemRoot;

        /// O'zi ham, ichi ham himoyada
        static readonly string[] Trees = new[]
        {
            Dirs.Windows, Root + "Program Files", Root + "Program Files (x86)", Root + "Recovery", Root + "Boot", Root + "EFI",
            Root + "PerfLogs", Root + "Windows.old", Root + "$WINDOWS.~BT", Root + "$WINDOWS.~WS", Root + "$WinREAgent", Root + "Config.Msi",
            Dirs.ProgramData + @"\Microsoft", Dirs.ProgramData + @"\Package Cache", Dirs.ProgramData + @"\Packages",
            Dirs.Roaming + @"\Microsoft\Credentials", Dirs.Roaming + @"\Microsoft\Protect", Dirs.Roaming + @"\Microsoft\Crypto",
            Dirs.Local + @"\Microsoft\Credentials", Dirs.Local + @"\Microsoft\Windows", Dirs.Roaming + @"\Max Clean",
            AppDomain.CurrentDomain.BaseDirectory + AppDomain.CurrentDomain.FriendlyName,
        };

        /// Papkaning o'zi himoyada, ichidagilarni tanlash mumkin
        static readonly string[] Exact = new[]
        {
            Root + "Users", Root + @"Users\Public", Root + @"Users\Default", Dirs.ProgramData, Dirs.Home,
            Dirs.Home + @"\AppData", Dirs.Local, Dirs.Roaming, Dirs.Home + @"\AppData\LocalLow",
            Dirs.Local + @"\Microsoft", Dirs.Local + @"\Packages", Dirs.Local + @"\Programs", Dirs.Local + @"\Temp", Dirs.Roaming + @"\Microsoft",
        }.Concat(new[] { "Desktop", "Documents", "Downloads", "Pictures", "Music", "Videos", "OneDrive", "Contacts", "Favorites", "Links", "Saved Games", "Searches" }
            .Select(x => Dirs.Home + "\\" + x))
         .Concat(new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos }
            .Select(Environment.GetFolderPath))
         .Concat(new[] { Environment.GetEnvironmentVariable("OneDrive") ?? "" })
         .Where(x => x.Length > 0).ToArray();

        static readonly HashSet<string> RootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "System Volume Information", "$Recycle.Bin", "Recovery", "pagefile.sys", "swapfile.sys", "hiberfil.sys", "bootmgr", "BOOTNXT", "DumpStack.log.tmp", "Documents and Settings" };

        static bool Inside(string p, string dir) => p.StartsWith(dir + "\\", IC);

        /// checkDisk=false — faqat yo'l bo'yicha (ro'yxat chizish uchun, diskka murojaatsiz). O'chirishdan oldin doim to'liq tekshiriladi
        public static bool IsProtected(string path, bool checkDisk = true)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length < 4 || path[1] != ':' || path[2] != '\\') return true;
            var p = path.TrimEnd('\\');
            if (p.Split('\\').Any(x => x == ".." || x == "." || (x.Length > 0 && x.Trim() != x) || x.EndsWith("."))) return true;
            if (p.Length <= 3) return true;
            if (RootNames.Contains(p.Substring(3).Split('\\')[0])) return true;   // har qanday diskda
            if (Trees.Any(t => p.Equals(t, IC) || Inside(p, t) || Inside(t, p))) return true;
            if (Exact.Any(t => p.Equals(t, IC) || Inside(t, p))) return true;
            // Boshqa foydalanuvchilarning profili
            if (Inside(p, Root + "Users"))
            {
                var rest = p.Substring((Root + @"Users\").Length);
                if (!rest.Contains("\\")) return true;
                if (!Inside(p, Dirs.Home) && !Inside(p, Root + @"Users\Public")) return true;
            }
            return checkDisk && Native.HasReparse(Path.GetDirectoryName(p));
        }
    }

    static class Remover
    {
        /// Papkani butunlay o'chiradi. Havola (junction/symlink) uchrasa faqat havolaning o'zi olinadi, ichiga kirilmaydi.
        public static long DeleteTree(string path)
        {
            long freed = 0;
            foreach (var e in Native.List(path) ?? new List<Entry>())
            {
                var p = Native.Join(path, e.Name);
                if (e.IsDir) { if (e.IsLink) Native.RemoveDir(p); else freed += DeleteTree(p); }
                else if (Native.Delete(p)) freed += e.Allocated;
            }
            Native.RemoveDir(path);
            return freed;
        }

        public static bool ToTrash(string path, long size, IntPtr owner)
        {
            if (Safety.IsProtected(path)) return false;
            if (!Native.Trash(path, owner)) return false;
            History.Add("SAVATGA\t" + Fmt.Bytes(size) + "\t" + path);
            return true;
        }
    }
}
