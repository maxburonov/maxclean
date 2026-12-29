using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading;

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
        // Yuz minglab papkada ro'yxat bo'sh bo'ladi — ularga xotira ajratilmaydi (GC oynani qotirmasin)
        static readonly List<Node> noDirs = new List<Node>(0); static readonly List<BigFile> noFiles = new List<BigFile>(0);
        List<Node> dirs; List<BigFile> files;
        public List<Node> Dirs => dirs ?? noDirs;
        public List<BigFile> Files => files ?? noFiles;   // faqat 1 MB dan kattalari
        public void Add(Node d) => (dirs ?? (dirs = new List<Node>())).Add(d);
        public void Add(BigFile f) => (files ?? (files = new List<BigFile>(1))).Add(f);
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
        readonly HashSet<ulong>[] seen = Enumerable.Range(0, 64).Select(_ => new HashSet<ulong>()).ToArray();
        bool FirstTime(ulong id) { var h = seen[id & 63]; lock (h) return h.Add(id); }
        readonly string win = Dirs.Windows;
        bool ntfs;

        public Scanner(CancellationToken ct = default) { this.ct = ct; }

        /// Bir vaqtda diskka murojaat qiladigan oqimlar. Ko'p bo'lsa butun kompyuter sekinlashadi, HDD'da esa tekshiruvning o'zi ham.
        public static int ThreadsFor(string root) => Native.SeekPenalty(root) ? 1 : Math.Max(2, Math.Min(6, Environment.ProcessorCount - 1));
        public static int? ForceThreads;   // faqat sinov uchun

        struct Job { public Node Node; public string Path; public bool InWin; }

        public Node Scan(string root)
        {
            var n = new Node { Name = root };
            try { ntfs = new DriveInfo(root.Substring(0, 3)).DriveFormat == "NTFS"; } catch { }
            var mode = GCSettings.LatencyMode;
            try { GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; return Scan(n, root); } finally { GCSettings.LatencyMode = mode; }
        }

        Node Scan(Node n, string root)
        {
            int threads = ForceThreads ?? ThreadsFor(root);
            var later = new ConcurrentBag<Job>();
            RunAll(new[] { new Job { Node = n, Path = root, InWin = root.Equals(win, StringComparison.OrdinalIgnoreCase) } }, threads, later);
            // WinSxS oxirida: fayllarining ko'pi System32 bilan umumiy, shunda uning o'z hajmi chiqadi
            RunAll(later.ToArray(), threads, null);
            ct.ThrowIfCancellationRequested();
            var order = n.All().ToList();   // ota-papka doim bolasidan oldin
            for (int i = order.Count - 1; i > 0; i--) { order[i].Parent.Size += order[i].Size; order[i].Parent.Recent += order[i].Recent; }
            return n;
        }

        void RunAll(Job[] start, int threads, ConcurrentBag<Job> later)
        {
            if (start.Length == 0) return;
            using (var queue = new BlockingCollection<Job>(new ConcurrentStack<Job>()))
            {
                int pending = start.Length; Exception error = null;
                foreach (var j in start) queue.Add(j);
                void Work()
                {
                    foreach (var j in queue.GetConsumingEnumerable())
                    {
                        try
                        {
                            if (!ct.IsCancellationRequested && error == null)
                                foreach (var c in Read(j, later)) { Interlocked.Increment(ref pending); queue.Add(c); }
                        }
                        catch (Exception e) { error = e; }
                        if (Interlocked.Decrement(ref pending) == 0) queue.CompleteAdding();
                    }
                }
                var ts = Enumerable.Range(0, threads).Select(_ => new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal }).ToList();
                foreach (var t in ts) t.Start();
                foreach (var t in ts) t.Join();
                if (error != null) throw error;
            }
        }

        List<Job> Read(Job j, ConcurrentBag<Job> later)
        {
            var n = j.Node; var jobs = new List<Job>();
            Current = j.Path;
            var list = Native.List(j.Path);
            if (list == null) { n.Denied = true; return jobs; }
            long size = 0, recent = 0;
            foreach (var e in list)
            {
                if (e.IsLink) continue;
                if (e.IsDir)
                {
                    var d = new Node { Name = e.Name, Parent = n }; n.Add(d);
                    var p = Native.Join(j.Path, e.Name);
                    var job = new Job { Node = d, Path = p, InWin = j.InWin || p.Equals(win, StringComparison.OrdinalIgnoreCase) };
                    if (later != null && j.InWin && e.Name.Equals("WinSxS", StringComparison.OrdinalIgnoreCase)) later.Add(job); else jobs.Add(job);
                    continue;
                }
                // Bitta faylning bir nechta nomi (hardlink) bir marta sanaladi. Windows'dan tashqarida mayda fayllar xotira uchun tekshirilmaydi
                if ((j.InWin || (ntfs && e.Allocated >= 32 << 10)) && e.Id != 0 && !FirstTime(e.Id)) continue;
                size += e.Allocated;
                if (e.Newest >= recentFrom) recent += e.Allocated;
                if (e.Allocated >= 1 << 20) n.Add(new BigFile { Name = e.Name, Dir = n, Size = e.Allocated, Newest = e.Newest });
            }
            n.Size = size; n.Recent = recent;
            Interlocked.Add(ref Bytes, size); Interlocked.Add(ref Count, list.Count);
            return jobs;
        }
    }
}
