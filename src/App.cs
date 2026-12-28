// DockLyrics: the line being sung, in the empty part of rustyfiles' Dock. One program: the strip, a tray icon and a settings window.
// The strip and the tray run on Windows' own calls and GDI+ (Win.cs). The settings window is WPF and runs as a second process of the
// same program (--settings-window), only while it is open: WPF alone would keep ~40 MB in the program all day.
//
// Started again while it runs (rustyfiles' Open button, the Start menu) it opens the settings window. Arguments: --settings (open
// the settings), --background (start without a window, used by the start-with-Windows entry), --quit (end the running copy),
// --uninstall (rustyfiles' Remove: take the start-with-Windows entry away and end), --theme / --lang (from rustyfiles, used only
// when it wrote no look.json). Anything else is accepted quietly.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using static DockLyrics.Strings;

namespace DockLyrics
{
    static class App
    {
        /// DOCKLYRICS_DIR (environment): a test copy that runs beside the real one, with its own settings, log and names, and that
        /// never touches the start-with-Windows entry or the real copy.
        static readonly string? TestDir = Environment.GetEnvironmentVariable("DOCKLYRICS_DIR");
        public static bool Testing => !string.IsNullOrEmpty(TestDir);
        public static readonly string Suffix = Testing ? ".Test" : "";
        public static readonly string RoamingDir = Testing ? TestDir! : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DockLyrics");
        public static readonly string LocalDir = Testing ? Path.Combine(TestDir!, "local") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DockLyrics");
        public static readonly string ExePath = Assembly.GetExecutingAssembly().Location;
        public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "DockLyrics";

        static readonly object LogLock = new object();
        public static void Log(string line)
        {
            try
            {
                lock (LogLock)
                {
                    Directory.CreateDirectory(LocalDir);
                    var f = Path.Combine(LocalDir, "log.txt");
                    if (File.Exists(f) && new FileInfo(f).Length > 300000) { File.Delete(f + ".old"); File.Move(f, f + ".old"); }
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + line + "\n");
                }
            }
            catch { }
        }

        static Settings _s = new Settings();
        static Overlay _overlay = null!;
        static Tray _tray = null!;
        static readonly Media _media = new Media();
        static Playing? _now;
        static string _song = "";
        static List<Line>? _lines;
        static bool _looking;
        static DateTime _retryAt;
        static string _state = "";
        static int _tick;
        static bool _reading;
        static Dock.RECT? _gap;
        static bool _dockMissing;
        static string _statusLine = "\0";

        [STAThread]
        static int Main(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--lang") Look.LangArg = args[i + 1];
                if (args[i] == "--theme") Look.ThemeArg = args[i + 1];
            }
            if (args.Contains("--uninstall")) { if (!Testing) SetAutostart(false); Signal("Quit"); return 0; }
            if (args.Contains("--quit")) { Signal("Quit"); return 0; }
            if (args.Contains("--settings-window")) return SettingsMain.Run();
            var test = Array.IndexOf(args, "--gap-test");
            if (test >= 0) return GapTest(args[test + 1], args[test + 2]);
            bool mine;
            using (var one = new Mutex(true, "DockLyrics.Single" + Suffix, out mine))
            {
                // A copy from another folder is running (the version before an update, which rustyfiles then removes): this one takes over.
                if (!mine && !Testing && OtherCopyRuns())
                {
                    Signal("Quit");
                    try { mine = one.WaitOne(6000); } catch (AbandonedMutexException) { mine = true; }
                }
                if (!mine) { if (!args.Contains("--background")) Signal("Open"); return 0; }
                using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, "DockLyrics.Quit" + Suffix))
                using (var open = new EventWaitHandle(false, EventResetMode.AutoReset, "DockLyrics.Open" + Suffix))
                    Run(args, quit, open);
            }
            return 0;
        }

        static bool OtherCopyRuns()
        {
            try
            {
                var me = System.Diagnostics.Process.GetCurrentProcess();
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
                    if (p.Id != me.Id && !string.Equals(p.MainModule.FileName, ExePath, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        /// For tests: --gap-test "l,t,r,b" "l,t,r,b;l,t,r,b;..." (the monitor, then rustyfiles' strips) writes the gap found.
        static int GapTest(string monitor, string strips)
        {
            Func<string, Dock.RECT> rect = t => { var n = t.Split(',').Select(int.Parse).ToArray(); return new Dock.RECT { L = n[0], T = n[1], R = n[2], B = n[3] }; };
            Dock.RECT gap;
            var found = Dock.Gap(strips.Split(';').Select(rect).ToList(), rect(monitor), out gap);
            Console.Out.WriteLine(found ? gap.L + "," + gap.T + "," + gap.R + "," + gap.B : "none");
            Console.Out.Flush();
            return 0;
        }

        static void Run(string[] args, EventWaitHandle quit, EventWaitHandle open)
        {
            Log("started " + Version);
            // Start with Windows is on, but for another folder (an update moved the program): point it here.
            try
            {
                if (!Testing)
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    if (k?.GetValue(RunName) is string was && was.IndexOf(ExePath, StringComparison.OrdinalIgnoreCase) < 0) SetAutostart(true);
            }
            catch { }
            var firstRun = !File.Exists(Settings.File);
            Look.Refresh();
            _s = Settings.Load();
            Strings.Use(_s.Language);
            Ui.Init();
            Ui.OnError = e => Log("error: " + e);
            _overlay = new Overlay();
            _overlay.Apply(_s);
            MakeTray();

            // The settings window (another process) and hand edits change the file: read it again, once the writing has settled.
            Directory.CreateDirectory(RoamingDir);
            var reload = new Ui.Later(120, () =>
            {
                if ((DateTime.UtcNow - Settings.SavedAt).TotalSeconds < 1.5) return;   // our own write (the tray menu)
                _s = Settings.Load(); Strings.Use(_s.Language); _overlay.Apply(_s);
            });
            var watcher = new FileSystemWatcher(RoamingDir, "settings.json") { EnableRaisingEvents = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
            FileSystemEventHandler changed = (_, __) => Ui.Post(reload.Ask);
            watcher.Changed += changed; watcher.Created += changed;
            watcher.Renamed += (a, b) => changed(a, b);   // an editor that saves by replacing the file

            var timer = new Ui.Timer(100, Tick);
            timer.Start();
            new Thread(() => { quit.WaitOne(); Ui.Post(Win.Quit); }) { IsBackground = true }.Start();
            new Thread(() => { while (true) { open.WaitOne(); Ui.Post(OpenSettings); } }) { IsBackground = true }.Start();
            if (args.Contains("--settings") || (firstRun && !args.Contains("--background"))) OpenSettings();
            Win.Loop();
            _tray.Dispose();
            GC.KeepAlive(watcher);
            Log("ended");
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        static void Signal(string name)
        {
            try
            {
                EventWaitHandle e;
                AllowSetForegroundWindow(-1);   // the running copy may bring its settings window to the front
                if (EventWaitHandle.TryOpenExisting("DockLyrics." + name + Suffix, out e)) { e.Set(); e.Dispose(); }
            }
            catch { }
        }

        /// Starts the settings window's process (or brings its window forward, when it already runs).
        static void OpenSettings()
        {
            try
            {
                var extra = (Look.LangArg != null ? " --lang \"" + Look.LangArg + "\"" : "") + (Look.ThemeArg != null ? " --theme \"" + Look.ThemeArg + "\"" : "");
                AllowSetForegroundWindow(-1);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ExePath, "--settings-window" + extra) { UseShellExecute = false })?.Dispose();
                _settingsSeenAt = DateTime.UtcNow;   // the sample line shows at once, before the window's process says it is there
            }
            catch (Exception e) { Log("settings window not started: " + e.Message); }
        }

        static DateTime _settingsSeenAt;
        /// The settings window is open (in its own process, which holds this name while it runs).
        static bool SettingsOpen()
        {
            if (_tick % 5 == 0)
            {
                Mutex? m;
                if (Mutex.TryOpenExisting(SettingsMain.MutexName, out m)) { m.Dispose(); _settingsSeenAt = DateTime.UtcNow; }
            }
            return (DateTime.UtcNow - _settingsSeenAt).TotalSeconds < 1.2;
        }

        static async void Tick()
        {
            _tick++;
            if (_tick % 3 == 0 && !_reading && (_media.Due || (!_s.Show && _now != null)))
            {
                _reading = true;
                try
                {
                    _now = _s.Show ? await _media.Read(_s.Apps) : null;
                    await Song();
                }
                finally { _reading = false; }
            }
            if (_tick % 20 == 0 && Look.Refresh()) { Strings.Use(_s.Language); _overlay.Apply(_s); }
            if (_tick % 600 == 0 || _tick == 80) Tidy();

            var line = Current();
            // The settings window is open and no song gives a line: a sample, so that a change can be seen.
            if (line.Length == 0 && SettingsOpen() && _s.Show) line = "\u266A  " + T("This is how a line of the song looks");
            if (line.Length == 0 && !_overlay.Showing) _gap = null;
            else if (_tick % 4 == 0 || _gap == null)
            {
                Dock.RECT gap;
                _gap = Dock.TryGap(out gap) ? gap : (Dock.RECT?)null;
                _dockMissing = _gap == null;
            }
            _overlay.Update(_gap, line);
            // The status file: when the line changes, and every ten seconds otherwise.
            if (line != _statusLine || _tick % 100 == 0) { _statusLine = line; WriteStatus(line); }
        }

        /// A new song: look its lyrics up (once; again after a minute if the lookup itself failed).
        static async Task Song()
        {
            if (_now == null) { _song = ""; _lines = null; _state = _s.Show ? T("Nothing is playing") : T("Lyrics are off"); return; }
            var p = _now;
            // A player that is still loading reports a stand-in ("Connecting…", no artist, no length): that is not a song to look up.
            if (p.Artist.Length == 0 && p.Length <= 0) { _song = ""; _lines = null; _state = p.Title + ": " + T("waiting for the player"); return; }
            // Apple Music names the song a moment before it knows its length; the length picks the right recording, so wait for it
            // (three seconds at most: some players never give one).
            if (p.Length <= 0 && p.Seconds < 3) return;
            var song = p.Artist + "|" + p.Title + "|" + Math.Round(p.Length);
            var again = _lines == null && !_looking && song == _song && _retryAt != default(DateTime) && DateTime.UtcNow >= _retryAt;
            if (song == _song && !again) return;
            if (_looking) return;
            _song = song; _lines = null; _looking = true; _retryAt = default(DateTime);
            var name = p.Artist + " \u2013 " + p.Title;
            _state = name + ": " + T("looking for lyrics");
            try
            {
                var lines = await Lyrics.Get(p.Artist, p.Title, p.Album, p.Length);
                if (song != _song) return;
                _lines = lines;
                if (lines == null) { _retryAt = DateTime.UtcNow.AddMinutes(1); _state = name + ": " + T("lyrics server not reached"); }
                else _state = lines.Count > 0 ? name : name + ": " + T("no synced lyrics");
                Log(p.App + ": " + p.Artist + " - " + p.Title + " [" + p.Length.ToString("0") + "s]: " + (lines == null ? "lookup failed" : lines.Count + " lines"));
            }
            finally { _looking = false; }
        }

        static double Position(Playing p) => p.Seconds + (p.Running ? (DateTimeOffset.UtcNow - p.At).TotalSeconds : 0);

        static string Current()
        {
            var p = _now; var lines = _lines;
            if (!_s.Show || p == null || lines == null || lines.Count == 0) return "";
            if (!p.Running && !_s.ShowWhenPaused) return "";
            var t = Position(p) + _s.OffsetMs / 1000.0 + _s.FadeMs / 2000.0;
            int lo = 0, hi = lines.Count - 1, at = -1;
            while (lo <= hi) { var mid = (lo + hi) / 2; if (lines[mid].At <= t) { at = mid; lo = mid + 1; } else hi = mid - 1; }
            if (at < 0) return _s.ShowTitleInIntro ? "\u266A  " + p.Title + " \u00B7 " + p.Artist : "";
            if (p.Length > 0 && t > p.Length + 1) return "";
            return lines[at].Text;
        }

        /// For "why is nothing shown" and for tests: %LOCALAPPDATA%\DockLyrics\status.txt; the same in the tray tip.
        static void WriteStatus(string line)
        {
            var state = _dockMissing && line.Length > 0 ? T("The Dock of rustyfiles was not found") : _state;
            _tray.Tip("DockLyrics\n" + state);
            try
            {
                var p = _now;
                File.WriteAllText(Path.Combine(LocalDir, "status.txt"),
                    "state: " + state + "\nplaying: " + (p == null ? "" : p.Running.ToString()) + "\nposition: " + (p == null ? 0 : Position(p)).ToString("0.0") + " / " + (p == null ? 0 : p.Length).ToString("0.0") +
                    "\nlines: " + (_lines == null ? "" : _lines.Count.ToString()) + "\nvisible: " + _overlay.IsVisible + "\ntheme: " + _s.Theme + ", background " + _s.Background + "\nline: " + line +
                    "\nmemory: heap " + (GC.GetTotalMemory(false) / 1048576.0).ToString("0.0") + " MB, collections " + GC.CollectionCount(0) + "/" + GC.CollectionCount(2) + "\n");
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

        /// Once a minute: give back what Windows' media objects hold (see Media.cs) and let Windows page out what only starting needed.
        static void Tidy()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            SetProcessWorkingSetSize(new IntPtr(-1) /* this process */, new IntPtr(-1), new IntPtr(-1));
        }

        static void MakeTray()
        {
            Action<Action> set = change => { change(); _s.Save(); _overlay.Apply(_s); };
            _tray = new Tray();
            _tray.DoubleClick = OpenSettings;
            _tray.Menu = () => new[]
            {
                new Tray.Item(T("Settings"), Click: OpenSettings),
                new Tray.Item(T("Theme"), Sub: Settings.Themes.Select(t => new Tray.Item(T(char.ToUpper(t[0]) + t.Substring(1)), () => _s.Theme == t, () => set(() => _s.ApplyTheme(t)))).ToArray()),
                new Tray.Item(T("Show lyrics"), () => _s.Show, () => set(() => _s.Show = !_s.Show)),
                new Tray.Item(null),
                new Tray.Item(T("Start with Windows"), Autostart, () => SetAutostart(!Autostart())),
                new Tray.Item(null),
                new Tray.Item(T("Quit"), Click: Win.Quit),
            };
        }

        public static bool Autostart()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) is string;
        }

        public static void SetAutostart(bool on)
        {
            if (Testing) { Log("test copy: start with Windows left alone"); return; }
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunName, "\"" + ExePath + "\" --background");
                else k.DeleteValue(RunName, false);
            }
        }
    }
}
