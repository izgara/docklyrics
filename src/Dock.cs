// Where the lyrics go: the empty stretch of rustyfiles' Dock between the middle island (the apps) and the right one (tray, clock).
// rustyfiles has no interface for this, so the islands are found as windows: its GPUI windows that carry a window region.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace DockLyrics
{
    static class Dock
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int L, T, R, B;
            public int W => R - L;
            public int H => B - T;
            public bool Same(RECT o) => L == o.L && T == o.T && R == o.R && B == o.B;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int cb; public RECT rcMonitor, rcWork; public uint flags; }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);

        // Process id -> "is rustyfiles", asked once per id (the table is emptied now and then, ids get reused).
        static readonly Dictionary<uint, bool> Known = new Dictionary<uint, bool>();
        static readonly StringBuilder Buf = new StringBuilder(520);
        static readonly StringBuilder Cls = new StringBuilder(64);

        static bool IsRusty(uint pid)
        {
            if (Known.TryGetValue(pid, out var yes)) return yes;
            if (Known.Count > 400) Known.Clear();
            var h = OpenProcess(0x1000 /* query limited */, false, pid);
            if (h != IntPtr.Zero)
            {
                uint n = (uint)Buf.Capacity; Buf.Clear();
                if (QueryFullProcessImageName(h, 0, Buf, ref n))
                    yes = Buf.ToString().EndsWith("\\rustyfiles.exe", StringComparison.OrdinalIgnoreCase);
                CloseHandle(h);
            }
            Known[pid] = yes;
            return yes;
        }

        static string Class(IntPtr h) { Cls.Clear(); GetClassName(h, Cls, 64); return Cls.ToString(); }

        /// The gap between the two rightmost islands on the main monitor, in screen pixels. False: no Dock there now (hidden, full
        /// screen, rustyfiles not running, or the islands leave no room).
        public static bool TryGap(out RECT gap)
        {
            gap = default(RECT);
            var islands = new List<RECT>();
            RECT monitor = default(RECT);
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h) || GetWindowRgnBox(h, out var box) < 2 || Class(h) != "GPUI::Window") return true;
                GetWindowThreadProcessId(h, out var pid);
                if (!IsRusty(pid) || !GetWindowRect(h, out var wr)) return true;
                var mi = new MONITORINFO { cb = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref mi) || (mi.flags & 1) == 0) return true;
                var r = new RECT { L = wr.L + box.L, T = wr.T + box.T, R = wr.L + box.R, B = wr.T + box.B };
                if (r.H <= 0 || r.H > 300 || r.W < r.H) return true;                 // an island is a low, wide strip
                if (r.T < mi.rcMonitor.T || r.B > mi.rcMonitor.B + 4) return true;   // slid away (auto-hide)
                monitor = mi.rcMonitor;
                islands.Add(r);
                return true;
            }, IntPtr.Zero);
            return Gap(islands, monitor, out gap) && !FullScreenInFront(monitor);
        }

        /// The gap among these strips of rustyfiles on one monitor. Only the strips that stand on the Dock's line count: HyperIsland
        /// at the top of the screen, a preview card or a menu above the Dock are strips of rustyfiles too, and are not islands.
        public static bool Gap(List<RECT> strips, RECT monitor, out RECT gap)
        {
            gap = default(RECT);
            int half = (monitor.T + monitor.B) / 2, floor = int.MinValue;
            foreach (var r in strips) if (r.T >= half && r.B > floor) floor = r.B;
            var islands = strips.FindAll(r => r.T >= half && r.B >= floor - 28);
            if (islands.Count < 2) return false;
            islands.Sort((a, b) => a.L.CompareTo(b.L));
            var mid = islands[islands.Count - 2]; var right = islands[islands.Count - 1];
            // The right island must reach the screen's right fifth: otherwise this is not the Dock's usual row (a card left open, say).
            if (right.R < monitor.L + (monitor.R - monitor.L) * 4 / 5) return false;
            const int pad = 18;
            gap = new RECT { L = mid.R + pad, R = right.L - pad, T = right.T, B = right.B };
            return gap.W >= 160;
        }

        /// A program fills the whole monitor (a game, a film): nothing of ours may lie over it.
        static bool FullScreenInFront(RECT monitor)
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || IsZoomed(fg) || !GetWindowRect(fg, out var r)) return false;
            if (r.L > monitor.L || r.T > monitor.T || r.R < monitor.R || r.B < monitor.B) return false;
            var cls = Class(fg);
            if (cls == "Progman" || cls == "WorkerW") return false;
            GetWindowThreadProcessId(fg, out var pid);
            return !IsRusty(pid);
        }
    }
}
