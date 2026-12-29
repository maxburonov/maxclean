using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MaxClean
{
    struct Entry
    {
        public string Name;
        public uint Attr;
        public uint Tag;
        public long Allocated;
        public long Newest;      // yaratilgan/özgartirilgan vaqtning kattasi (FILETIME)
        public ulong Id;
        public bool IsDir => (Attr & 0x10) != 0;
        /// Boshqa joyga havola (junction, symlink). OneDrive papkalari havola emas.
        public bool IsLink => (Attr & 0x400) != 0 && (Tag & 0x20000000) != 0;
    }

    static unsafe class Native
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int cls, byte* buf, uint size);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetCompressedFileSizeW(string name, out uint high);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool DeleteFileW(string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool RemoveDirectoryW(string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetFileAttributesW(string name, uint attr);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFileAttributesW(string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileExW(string from, string to, uint flags);

        public static string Long(string p) => p.StartsWith(@"\\") ? p : @"\\?\" + p;
        public static string Join(string dir, string name) => dir.EndsWith("\\") ? dir + name : dir + "\\" + name;

        [ThreadStatic] static byte[] buffer;

        /// Papka ichidagilar. O'qib bo'lmasa — null.
        public static List<Entry> List(string dir)
        {
            using (var h = CreateFileW(Long(dir), 1, 7, IntPtr.Zero, 3, 0x02000000 | 0x00200000, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var list = new List<Entry>();
                var buf = buffer ?? (buffer = new byte[128 * 1024]);
                fixed (byte* b = buf)
                {
                    while (GetFileInformationByHandleEx(h, 10, b, (uint)buf.Length)) // FileIdBothDirectoryInfo
                    {
                        byte* p = b;
                        while (true)
                        {
                            var name = new string((char*)(p + 104), 0, *(int*)(p + 60) / 2);
                            if (name != "." && name != "..")
                            {
                                var e = new Entry
                                {
                                    Name = name, Attr = *(uint*)(p + 56), Tag = *(uint*)(p + 64),
                                    Allocated = *(long*)(p + 48), Id = *(ulong*)(p + 96),
                                    Newest = Math.Max(*(long*)(p + 8), *(long*)(p + 24)),
                                };
                                // Siyrak yoki siqilgan fayl (WSL, Docker diski) va hajmi 0 ko'ringan (WOF bilan siqilgan) fayl: haqiqiy egallagan joyi.
                                // Bulutda turgan OneDrive fayllari (0x441000) bundan mustasno
                                if (!e.IsDir && ((e.Attr & 0xA00) != 0 || (e.Allocated == 0 && *(long*)(p + 40) > 1024 && (e.Attr & 0x441000) == 0)))
                                {
                                    uint lo = GetCompressedFileSizeW(Long(Join(dir, name)), out uint hi);
                                    if (lo != uint.MaxValue || Marshal.GetLastWin32Error() == 0) e.Allocated = ((long)hi << 32) | lo;
                                }
                                list.Add(e);
                            }
                            uint next = *(uint*)p;
                            if (next == 0) break;
                            p += next;
                        }
                    }
                    int err = Marshal.GetLastWin32Error();
                    if (err != 18 && list.Count == 0) return null; // 18 = ERROR_NO_MORE_FILES
                }
                return list;
            }
        }

        public static bool Exists(string p) => GetFileAttributesW(Long(p)) != uint.MaxValue;
        public static bool IsDir(string p) { var a = GetFileAttributesW(Long(p)); return a != uint.MaxValue && (a & 0x10) != 0; }
        /// Yo'lning istalgan bo'g'ini reparse nuqtasimi (junction orqali boshqa joyga olib ketmasin)
        public static bool HasReparse(string p)
        {
            for (var d = p; d != null; d = System.IO.Path.GetDirectoryName(d))
            {
                if (d.Length <= 3) break;
                var a = GetFileAttributesW(Long(d));
                if (a != uint.MaxValue && (a & 0x400) != 0) return true;
            }
            return false;
        }

        public static bool Delete(string file)
        {
            if (DeleteFileW(Long(file))) return true;
            if (Marshal.GetLastWin32Error() != 5) return false;
            var a = GetFileAttributesW(Long(file));
            if (a == uint.MaxValue || (a & 1) == 0) return false;
            SetFileAttributesW(Long(file), a & ~1u);
            if (DeleteFileW(Long(file))) return true;
            SetFileAttributesW(Long(file), a);
            return false;
        }
        public static bool RemoveDir(string dir) => RemoveDirectoryW(Long(dir));
        public static bool Move(string a, string b) => MoveFileExW(Long(a), Long(b), 0);

        // ---- Savat ----
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

        /// Savatga yuboradi. Savatga sig'maydigan fayl uchun Windows o'zi ogohlantiradi (jim o'chirib yubormaydi).
        public static bool Trash(string path, IntPtr owner)
        {
            // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING
            var op = new SHFILEOPSTRUCT { hwnd = owner, wFunc = 3, pFrom = path + "\0\0", fFlags = 0x40 | 0x10 | 0x4000 };
            return SHFileOperationW(ref op) == 0 && !op.fAnyOperationsAborted && !Exists(path);
        }

        [StructLayout(LayoutKind.Sequential)] struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref SHQUERYRBINFO info);
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr hwnd, string root, uint flags);
        public static long BinSize()
        {
            var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
            return SHQueryRecycleBinW(null, ref i) == 0 ? i.i64Size : 0;
        }
        public static bool EmptyBin() => SHEmptyRecycleBinW(IntPtr.Zero, null, 7) == 0;

        // ---- O'qish huquqi: administrator ham ko'ra olmaydigan papkalarni o'lchash uchun (faqat o'qish) ----
        [DllImport("advapi32", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr tok);
        [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LookupPrivilegeValueW(string sys, string name, out long luid);
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct TP { public int Count; public long Luid; public int Attr; }
        [DllImport("advapi32", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr tok, bool all, ref TP tp, int len, IntPtr prev, IntPtr ret);
        [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        public static void EnableBackupPrivilege()
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x28, out var tok)) return;
            var tp = new TP { Count = 1, Attr = 2 };
            if (LookupPrivilegeValueW(null, "SeBackupPrivilege", out tp.Luid)) AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
            CloseHandle(tok);
        }

        [DllImport("kernel32", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, int[] inBuf, int inSize, byte[] outBuf, int outSize, out int ret, IntPtr ov);
        /// Aylanuvchi disk (HDD) mi? Aniqlab bo'lmasa — yo'q
        public static bool SeekPenalty(string root)
        {
            using (var h = CreateFileW(@"\\.\" + root.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                var o = new byte[12];   // StorageDeviceSeekPenaltyProperty = 7
                return DeviceIoControl(h, 0x2D1400, new[] { 7, 0, 0 }, 12, o, o.Length, out int n, IntPtr.Zero) && n >= 9 && o[8] != 0;
            }
        }

        [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    }
}
