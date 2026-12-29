using System;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace MaxClean
{
    enum Lang { uz, en, ru }

    /// Uch tildagi matn: L.T("özbekça", "English", "Русский") — Mac versiyasidagi T() bilan bir xil
    static class L
    {
        public static Lang Current = Load();

        static Lang Load()
        {
            if (Enum.TryParse(Settings.Get("lang"), out Lang l)) return l;
            switch (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
            {
                case "uz": return Lang.uz;
                case "ru": case "kk": case "ky": case "tg": case "be": case "uk": return Lang.ru;
                default: return Lang.en;
            }
        }

        public static string T(string uz, string en, string ru) =>
            Current == Lang.uz ? uz : Current == Lang.ru ? ru : en;
    }

    static class Settings
    {
        const string Key = @"Software\MaxClean";
        public static string Get(string name)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k?.GetValue(name) as string ?? ""; }
            catch { return ""; }
        }
        public static void Set(string name, string value)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue(name, value); }
            catch { }
        }
    }

    static class Fmt
    {
        /// Windows Explorer bilan bir xil: 1 GB = 1024³
        public static string Bytes(long b)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double v = Math.Max(0, b);
            int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            string f = i == 0 || v >= 100 ? "0" : v >= 10 ? "0.#" : "0.##";
            return v.ToString(f, CultureInfo.InvariantCulture) + " " + u[i];
        }
    }

    static class Dirs
    {
        public static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        public static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        public static string SystemRoot => Path.GetPathRoot(Windows);
        public static string App
        {
            get { var d = Path.Combine(Roaming, "Max Clean"); Directory.CreateDirectory(d); return d; }
        }
    }

    static class History
    {
        static readonly object gate = new object();
        public static string FilePath => Path.Combine(Dirs.App, "history.log");
        public static void Add(string line)
        {
            lock (gate)
            {
                try { File.AppendAllText(FilePath, DateTime.Now.ToString("s") + "\t" + line + "\r\n", Encoding.UTF8); }
                catch { }
            }
        }
    }
}
