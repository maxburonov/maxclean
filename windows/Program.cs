using System;
using System.Windows;
using System.Windows.Threading;

namespace MaxClean
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Native.EnableBackupPrivilege();
#if SELFTEST
            return SelfTest.Run(args);
#else
            License.Load();
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                History.Add("XATO\t" + e.Exception);
                MessageBox.Show(e.Exception.Message, "Max Clean", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            var w = new MainWindow();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += async (s, e) =>
            {
                timer.Interval = TimeSpan.FromHours(12);
                bool was = License.Valid;
                await License.Recheck();
                if (was != License.Valid) w.Render();
            };
            timer.Start();
            return app.Run(w);
#endif
        }
    }
}
