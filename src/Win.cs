// Windows' own window plumbing, without WPF or Windows Forms: either of them loads tens of megabytes just to show one line of text.
// The program's thread runs a plain message loop (Ui.Run); timers, work from other threads and `await` continuations come back
// to it through one hidden window. Layer is a see-through window drawn with GDI+ (System.Drawing, part of Windows).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace DockLyrics
{
    static class Win
    {
        public delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASS { public uint style; public IntPtr proc; public int clsExtra, wndExtra; public IntPtr instance, icon, cursor, background; public string? menu; public string name; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WNDCLASS c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] public static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
        [DllImport("user32.dll")] public static extern UIntPtr SetTimer(IntPtr h, UIntPtr id, uint ms, IntPtr proc);
        [DllImport("user32.dll")] public static extern bool KillTimer(IntPtr h, UIntPtr id);
        [DllImport("user32.dll")] public static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, out RECT r, uint ini);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(IntPtr name);

        static readonly Dictionary<IntPtr, WndProc> Handlers = new Dictionary<IntPtr, WndProc>();
        static readonly HashSet<string> Classes = new HashSet<string>();
        static readonly WndProc Router = Route;   // kept alive: Windows calls it for as long as the classes live
        static WndProc? _creating;

        static IntPtr Route(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            if (!Handlers.TryGetValue(h, out var f))
            {
                if (_creating == null) return DefWindowProc(h, m, w, l);
                Handlers[h] = f = _creating;   // messages sent while the window is being made
            }
            if (m == 0x0082 /* WM_NCDESTROY */) Handlers.Remove(h);
            try { return f(h, m, w, l); }
            catch (Exception e) { Ui.Fail(e); return DefWindowProc(h, m, w, l); }
        }

        /// A window of class `cls` (registered on first use) whose messages go to `handler`.
        public static IntPtr Create(string cls, int ex, uint style, IntPtr parent, WndProc handler, bool arrow = false)
        {
            if (Classes.Add(cls))
            {
                var c = new WNDCLASS { proc = Marshal.GetFunctionPointerForDelegate(Router), instance = GetModuleHandle(IntPtr.Zero), name = cls, cursor = arrow ? LoadCursor(IntPtr.Zero, new IntPtr(32649 /* hand */)) : IntPtr.Zero };
                RegisterClass(ref c);
            }
            _creating = handler;
            try { return CreateWindowEx(ex, cls, "", style, -32000, -32000, 1, 1, parent, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero); }
            finally { _creating = null; }
        }

        public static void Loop()
        {
            while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
        }

        public static void Quit() => PostQuitMessage(0);

        /// The scale of the monitor under a point (1 = 100 %).
        public static double ScaleAt(int x, int y)
        {
            try
            {
                var m = MonitorFromPoint(new POINT { X = x, Y = y }, 2 /* nearest */);
                if (GetDpiForMonitor(m, 0, out var dx, out _) == 0 && dx > 0) return dx / 96.0;
            }
            catch { }
            return 1;
        }

        /// The primary monitor's working area (without the bands the taskbar or the Dock keep), in pixels.
        public static RECT WorkArea() { SystemParametersInfo(0x0030 /* SPI_GETWORKAREA */, 0, out var r, 0); return r; }
    }

    /// The thread with the windows: work posted to it, timers, and where `await` comes back to.
    static class Ui
    {
        const uint Run = 0x8000 + 1;
        static IntPtr _hwnd;
        static readonly ConcurrentQueue<Action> Queue = new ConcurrentQueue<Action>();
        static readonly Dictionary<uint, Action> Timers = new Dictionary<uint, Action>();
        static uint _nextTimer = 1;
        static int _thread;
        /// Where errors go (the log).
        public static Action<Exception> OnError = _ => { };

        public static void Init()
        {
            _thread = Thread.CurrentThread.ManagedThreadId;
            _hwnd = Win.Create("DockLyrics.Ui", 0, 0, new IntPtr(-3) /* message-only */, Proc);
            SynchronizationContext.SetSynchronizationContext(new Context());
        }

        static IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            if (m == Run) { while (Queue.TryDequeue(out var a)) Do(a); return IntPtr.Zero; }
            if (m == 0x0113 /* WM_TIMER */) { if (Timers.TryGetValue((uint)w, out var a)) Do(a); return IntPtr.Zero; }
            return Win.DefWindowProc(h, m, w, l);
        }

        static void Do(Action a) { try { a(); } catch (Exception e) { Fail(e); } }
        public static void Fail(Exception e) { try { OnError(e); } catch { } }

        /// Runs `a` on the window thread (from any thread).
        public static void Post(Action a) { Queue.Enqueue(a); Win.PostMessage(_hwnd, Run, IntPtr.Zero, IntPtr.Zero); }

        public static bool OnThread => Thread.CurrentThread.ManagedThreadId == _thread;

        /// A repeating timer; Start and Stop it on the window thread.
        public sealed class Timer
        {
            readonly uint _id = _nextTimer++;
            readonly uint _ms;
            public bool Running { get; private set; }
            public Timer(int ms, Action tick) { _ms = (uint)Math.Max(1, ms); Timers[_id] = tick; }
            public void Start() { if (Running) return; Running = true; Win.SetTimer(_hwnd, (UIntPtr)_id, _ms, IntPtr.Zero); }
            public void Stop() { if (!Running) return; Running = false; Win.KillTimer(_hwnd, (UIntPtr)_id); }
        }

        /// Runs `a` once, `ms` from now; asking again before then moves it later.
        public sealed class Later
        {
            readonly Timer _t;
            public Later(int ms, Action a) { _t = new Timer(ms, () => { _t!.Stop(); a(); }); }
            public void Ask() { _t.Stop(); _t.Start(); }
        }

        sealed class Context : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object? state) => Ui.Post(() => d(state));
            public override void Send(SendOrPostCallback d, object? state)
            {
                if (OnThread) { d(state); return; }
                using (var done = new ManualResetEventSlim())
                {
                    Ui.Post(() => { try { d(state); } finally { done.Set(); } });
                    done.Wait();
                }
            }
            public override SynchronizationContext CreateCopy() => this;
        }
    }

    /// A colour, 0 to 255 each.
    struct Col
    {
        public byte A, R, G, B;
        public static Col FromRgb(byte r, byte g, byte b) => new Col { A = 255, R = r, G = g, B = b };
        public static Col FromArgb(byte a, byte r, byte g, byte b) => new Col { A = a, R = r, G = g, B = b };
        public static readonly Col White = FromRgb(255, 255, 255), Black = FromRgb(0, 0, 0), Transparent = FromArgb(0, 255, 255, 255);
        public Color Gdi => Color.FromArgb(A, R, G, B);
        public Col WithAlpha(byte a) => FromArgb(a, R, G, B);
        public override string ToString() => "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2") + A.ToString("X2");
    }

    /// A see-through popup window drawn from a bitmap with its own transparency (a "layered" window). It never takes the keyboard;
    /// with clickThrough the mouse goes through it too.
    sealed class Layer
    {
        [StructLayout(LayoutKind.Sequential)] struct BLEND { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, XPels, YPels, Used, Important; }

        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Win.POINT pos, ref Win.SIZE size, IntPtr src, ref Win.POINT srcPos, uint key, ref BLEND blend, uint flags);
        [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")] static extern bool UpdateAlpha(IntPtr h, IntPtr dst, IntPtr pos, IntPtr size, IntPtr src, IntPtr srcPos, uint key, ref BLEND blend, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        public readonly IntPtr Hwnd;
        IntPtr _dc, _dib, _old, _bits;
        Bitmap? _bmp;
        int _w, _h;
        bool _shown;
        byte _alpha = 255;
        /// Mouse messages (when not clickThrough): message, x, y in the window's pixels.
        public Action<uint, int, int>? Mouse;

        public Layer(string cls, bool clickThrough, bool hand = false)
        {
            // layered | tool window (no Alt+Tab entry) | never activated | topmost (| transparent to the mouse)
            var ex = 0x80000 | 0x80 | 0x08000000 | 0x8 | (clickThrough ? 0x20 : 0);
            Hwnd = Win.Create(cls, ex, 0x80000000 /* popup */, IntPtr.Zero, Proc, hand);
        }

        IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            if (m == 0x0021 /* WM_MOUSEACTIVATE */) return new IntPtr(3);   // no activation on a click
            if (Mouse != null && m >= 0x0200 && m <= 0x020E)
            {
                var v = (int)l.ToInt64();
                Mouse(m, (short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF));
                return IntPtr.Zero;
            }
            return Win.DefWindowProc(h, m, w, l);
        }

        /// A drawing surface of this size (kept while the size stays the same), cleared. Draw on it, then call Show.
        public Graphics Begin(int w, int h)
        {
            w = Math.Max(1, w); h = Math.Max(1, h);
            if (w != _w || h != _h || _bmp == null)
            {
                Free();
                var screen = GetDC(IntPtr.Zero);
                _dc = CreateCompatibleDC(screen);
                ReleaseDC(IntPtr.Zero, screen);
                var bi = new BITMAPINFOHEADER { Size = Marshal.SizeOf(typeof(BITMAPINFOHEADER)), Width = w, Height = -h /* top-down */, Planes = 1, Bits = 32 };
                _dib = CreateDIBSection(_dc, ref bi, 0, out _bits, IntPtr.Zero, 0);
                _old = SelectObject(_dc, _dib);
                _bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, _bits);
                _w = w; _h = h;
            }
            var g = Graphics.FromImage(_bmp);
            g.Clear(Color.Transparent);
            return g;
        }

        /// Puts what was drawn on the screen at x, y (pixels), with the whole window's opacity (0 to 1).
        public void Show(int x, int y, double opacity)
        {
            _alpha = Byte(opacity);
            var pos = new Win.POINT { X = x, Y = y };
            var size = new Win.SIZE { W = _w, H = _h };
            var zero = new Win.POINT();
            var blend = new BLEND { Op = 0, Alpha = _alpha, Format = 1 /* per-pixel alpha */ };
            var screen = GetDC(IntPtr.Zero);
            UpdateLayeredWindow(Hwnd, screen, ref pos, ref size, _dc, ref zero, 0, ref blend, 2 /* ULW_ALPHA */);
            ReleaseDC(IntPtr.Zero, screen);
            if (!_shown) { _shown = true; Win.ShowWindow(Hwnd, 4 /* show, not activated */); }
            Win.SetWindowPos(Hwnd, new IntPtr(-1) /* topmost */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* no size, no move, no activate */);
        }

        /// Only the whole window's opacity changes.
        public void Opacity(double opacity)
        {
            var a = Byte(opacity);
            if (a == _alpha || !_shown) return;
            _alpha = a;
            var blend = new BLEND { Op = 0, Alpha = a, Format = 1 };
            UpdateAlpha(Hwnd, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref blend, 2);
        }

        static byte Byte(double o) => (byte)Math.Round(255 * Math.Max(0, Math.Min(1, o)));

        public bool Shown => _shown;

        /// Hidden, and the drawing surface given back.
        public void Hide()
        {
            if (_shown) Win.ShowWindow(Hwnd, 0);
            _shown = false;
            Free();
        }

        void Free()
        {
            _bmp?.Dispose(); _bmp = null;
            if (_dc != IntPtr.Zero) { SelectObject(_dc, _old); DeleteDC(_dc); _dc = IntPtr.Zero; }
            if (_dib != IntPtr.Zero) { DeleteObject(_dib); _dib = IntPtr.Zero; }
            _w = _h = 0;
        }
    }
}
