// The settings window's own process (docklyrics.exe --settings-window), started by the running DockLyrics when you open the
// settings. It is the only part of the program that uses WPF, so WPF's memory is given back when the window closes. Every change
// is saved at once; the running DockLyrics sees the file change and applies it.
using System;
using System.Threading;

namespace DockLyrics
{
    static class SettingsMain
    {
        /// Held while the window is open: the strip shows its sample line meanwhile.
        public static readonly string MutexName = "DockLyrics.SettingsWindow" + App.Suffix;
        static readonly string FrontName = "DockLyrics.SettingsFront" + App.Suffix;

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        public static int Run()
        {
            bool mine;
            using (var one = new Mutex(true, MutexName, out mine))
            {
                if (!mine)
                {
                    // Already open: bring that window forward.
                    try { AllowSetForegroundWindow(-1); if (EventWaitHandle.TryOpenExisting(FrontName, out var e)) { e.Set(); e.Dispose(); } } catch { }
                    return 0;
                }
                using (var front = new EventWaitHandle(false, EventResetMode.AutoReset, FrontName))
                    try { Show(front); }
                    catch (Exception e) { App.Log("settings window failed: " + e); return 1; }
            }
            return 0;
        }

        static void Show(EventWaitHandle front)
        {
            Look.Refresh();
            var s = Settings.Load();
            Strings.Use(s.Language);
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (_, e) => { App.Log("settings window error: " + e.Exception); e.Handled = true; };
            // Closed: end, unless it was only rebuilt (a new language or theme closes it and opens a new one at once).
            Action changed = () => app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { if (SettingsWindow.Open == null) app.Shutdown(); }));
            SettingsWindow.ShowIt(s, changed);
            new Thread(() => { while (true) { front.WaitOne(); app.Dispatcher.BeginInvoke(new Action(() => SettingsWindow.ShowIt(s, changed))); } }) { IsBackground = true }.Start();
            app.Run();
        }
    }
}
