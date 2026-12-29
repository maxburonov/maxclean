using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MaxClean
{
    class BigFile
    {
        public string Name; public Node Dir; public long Size; public long Newest;
        public string Path => Native.Join(Dir.Path, Name);
        public DateTime Date => DateTime.FromFileTimeUtc(Math.Max(0, Newest)).ToLocalTime();
    }

    class Node
    {
        public string Name; public Node Parent;
        public long Size;      // diskda haqiqatda egallagan joy
        public long Recent;    // shundan oxirgi 7 kunda paydo bo'lgan yoki o'zgargan
        public bool Denied;
        public List<Node> Dirs = new List<Node>();
        public List<BigFile> Files = new List<BigFile>();   // faqat 1 MB dan kattalari
        public string Path => Parent == null ? Name : Native.Join(Parent.Path, Name);

        public IEnumerable<Node> All()
        {
            var st = new Stack<Node>(); st.Push(this);
            while (st.Count > 0) { var n = st.Pop(); yield return n; foreach (var d in n.Dirs) st.Push(d); }
        }

        public Node Find(string path)
        {
            var root = Path;
            if (path == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
            var n = this;
            foreach (var part in path.Substring(root.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                n = n.Dirs.FirstOrDefault(d => d.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
                if (n == null) return null;
            }
            return n;
        }

        /// O'chirilgandan keyin yuqoridagi papkalar hajmini ham kamaytiradi
        public void Shrink(long size, long recent)
        {
            for (var n = this; n != null; n = n.Parent) { n.Size -= size; n.Recent = Math.Max(0, n.Recent - recent); }
        }
    }

    /// Butun diskni o'lchaydi. Junction/symlink ichiga kirmaydi, WinSxS'dagi qattiq havolalarni ikki marta sanamaydi.
    class Scanner
    {
        public long Bytes, Count;
        public string Current = "";
        readonly CancellationToken ct;
        readonly long recentFrom = DateTime.UtcNow.AddDays(-7).ToFileTimeUtc();
        readonly ConcurrentDictionary<ulong, byte> seen = new ConcurrentDictionary<ulong, byte>();
        readonly string win = Dirs.Windows;
        bool ntfs;

        public Scanner(CancellationToken ct = default) { this.ct = ct; }

        public Node Scan(string root)
        {
            var n = new Node { Name = root };
            try { ntfs = new DriveInfo(root.Substring(0, 3)).DriveFormat == "NTFS"; } catch { }
            Walk(n, root, 0, root.Equals(win, StringComparison.OrdinalIgnoreCase));
            ct.ThrowIfCancellationRequested();
            return n;
        }

        void Walk(Node n, string path, int depth, bool inWin)
        {
            if (ct.IsCancellationRequested) return;
            if (depth < 5) Current = path;
            var list = Native.List(path);
            if (list == null) { n.Denied = true; return; }
            long size = 0, recent = 0;
            foreach (var e in list)
            {
                if (e.IsLink) continue;
                if (e.IsDir) { n.Dirs.Add(new Node { Name = e.Name, Parent = n }); continue; }
                // Bitta faylning bir nechta nomi (hardlink) bir marta sanaladi. Windows'dan tashqarida mayda fayllar xotira uchun tekshirilmaydi
                if ((inWin || (ntfs && e.Allocated >= 32 << 10)) && e.Id != 0 && !seen.TryAdd(e.Id, 0)) continue;
                size += e.Allocated;
                if (e.Newest >= recentFrom) recent += e.Allocated;
                if (e.Allocated >= 1 << 20) n.Files.Add(new BigFile { Name = e.Name, Dir = n, Size = e.Allocated, Newest = e.Newest });
            }
            Interlocked.Add(ref Bytes, size);
            Interlocked.Add(ref Count, list.Count);

            void Go(Node d) { var p = Native.Join(path, d.Name); Walk(d, p, depth + 1, inWin || (depth == 0 && p.Equals(win, StringComparison.OrdinalIgnoreCase))); }
            // WinSxS oxirida: fayllarining ko'pi System32 bilan umumiy, shunda uning o'z hajmi chiqadi
            var last = inWin ? n.Dirs.FirstOrDefault(d => d.Name.Equals("WinSxS", StringComparison.OrdinalIgnoreCase)) : null;
            var dirs = n.Dirs.Where(d => d != last).ToList();
            if (depth < 5 && dirs.Count > 1) Parallel.ForEach(dirs, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(4, Environment.ProcessorCount) }, Go);
            else foreach (var d in dirs) Go(d);
            if (last != null) Go(last);

            foreach (var d in n.Dirs) { size += d.Size; recent += d.Recent; }
            n.Size = size; n.Recent = recent;
        }
    }
}
