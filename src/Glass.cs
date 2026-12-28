// The frosted glass of the "blur" background: a plain window of its own, under the strip, that carries Windows' acrylic blur.
//
// ITS CORNERS ARE WINDOWS' OWN (about 8 px on Windows 11, square on Windows 10). Windows blurs a window's whole rectangle whatever
// region the window is given (tried on 26200, on the strip itself and on this window: a square of blur showed around the pill),
// and the only outline it does cut the blur to is its own rounded-window corner. So a frosted pill is not to be had this way; the
// strip draws its border to match (Corner). A second window because the corner setting has no effect on the strip, which is a
// per-pixel see-through window.
using System;
using System.Runtime.InteropServices;

namespace DockLyrics
{
    class Glass
    {
        [StructLayout(LayoutKind.Sequential)] struct ACCENT { public int State, Flags; public uint Gradient; public int Anim; }
        [StructLayout(LayoutKind.Sequential)] struct WCA { public int Attr; public IntPtr Data; public int Size; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASS { public uint style; public IntPtr proc; public int clsExtra, wndExtra; public IntPtr instance, icon, cursor, background; public string? menu; public string name; }
        delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WNDCLASS c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WCA data);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int i);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(IntPtr name);

        static WndProc? _proc;   // kept alive: Windows calls it for as long as the class lives
        IntPtr _hwnd;
        uint _tint; bool _shown; byte _alpha = 255;

        /// Windows' Settings > Personalisation > Colours > Transparency effects.
        public static bool Available
        {
            get
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                        return !(k?.GetValue("EnableTransparency") is int v) || v != 0;
                }
                catch { return true; }
            }
        }

        /// The corner radius Windows gives the blur, in pixels at 100 %.
        public static double Corner => Environment.OSVersion.Version.Build >= 22000 ? 8 : 0;

        void Make()
        {
            if (_hwnd != IntPtr.Zero) return;
            if (_proc == null)
            {
                _proc = (h, m, w, l) => m == 0x0084 /* hit test */ ? new IntPtr(-1) /* transparent */ : DefWindowProc(h, m, w, l);
                var c = new WNDCLASS { proc = Marshal.GetFunctionPointerForDelegate(_proc), instance = GetModuleHandle(IntPtr.Zero), background = GetStockObject(4 /* black: nothing of our own over the blur */), name = "DockLyrics.Glass" };
                RegisterClass(ref c);
            }
            // popup; layered (one opacity for the whole window, so it can fade) | transparent to the mouse | tool window | never activated | topmost
            _hwnd = CreateWindowEx(0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8, "DockLyrics.Glass", "", unchecked((int)0x80000000), 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
            SetLayeredWindowAttributes(_hwnd, 0, _alpha, 2 /* alpha */);
            int round = 2, noBorder = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(_hwnd, 33 /* corner preference */, ref round, 4);
            DwmSetWindowAttribute(_hwnd, 34 /* border colour: none, the strip draws its own */, ref noBorder, 4);
        }

        /// The tint laid over the blur, as 0xAABBGGRR.
        public void Tint(uint abgr)
        {
            if (abgr == _tint && _hwnd != IntPtr.Zero) return;
            _tint = abgr;
            if (_hwnd != IntPtr.Zero) Accent();
        }

        void Accent()
        {
            var a = new ACCENT { State = 4 /* acrylic */, Flags = 2, Gradient = _tint };
            var p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ACCENT)));
            try
            {
                Marshal.StructureToPtr(a, p, false);
                var d = new WCA { Attr = 19, Data = p, Size = Marshal.SizeOf(typeof(ACCENT)) };
                SetWindowCompositionAttribute(_hwnd, ref d);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        /// Under the window `above`, at this rectangle (screen pixels).
        public void Place(IntPtr above, int x, int y, int w, int h)
        {
            Make();
            SetWindowPos(_hwnd, above, x, y, w, h, (uint)(0x0010 /* no activate */ | (_shown ? 0 : 0x0040 /* show */)));
            if (!_shown) { _shown = true; Accent(); }
        }

        /// 0 to 1: the glass fades with the strip.
        public void Opacity(double o)
        {
            var a = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, o)));
            if (a == _alpha) return;
            _alpha = a;
            if (_hwnd != IntPtr.Zero) SetLayeredWindowAttributes(_hwnd, 0, a, 2);
        }

        public void Hide()
        {
            if (_hwnd != IntPtr.Zero && _shown) ShowWindow(_hwnd, 0);
            _shown = false;
        }
    }
}
