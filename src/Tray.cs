// The tray icon and its menu, straight on Windows' own calls (Shell_NotifyIcon, a popup menu). Windows Forms did this before and
// cost about 30 MB of memory for one icon.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DockLyrics
{

class Tray : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize; public IntPtr hWnd; public uint uID, uFlags, uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public bool fIcon; public int x, y; public IntPtr hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA d);
    [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref ICONINFO i);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("gdi32.dll")] static extern IntPtr CreateBitmap(int w, int h, uint planes, uint bits, byte[]? px);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int r, IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);

    const uint Callback = 0x8000 + 77;
    readonly HwndSource _src;
    readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    IntPtr _icon;
    string _tip = "DockLyrics";

    /// An entry of the menu: text, whether it is ticked, what a click does; Sub for a submenu; null text for a line.
    public record Item(string? Text, Func<bool>? Ticked = null, Action? Click = null, Item[]? Sub = null);
    public Func<Item[]> Menu = () => new Item[0];
    public Action? DoubleClick;

    public Tray()
    {
        // A window of its own that is never shown: it only receives the icon's messages.
        _src = new HwndSource(new HwndSourceParameters("DockLyrics.Tray") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) /* message-only */ });
        _src.AddHook(Hook);
        _icon = MakeIcon();
        Add();
    }

    NOTIFYICONDATA Data() => new NOTIFYICONDATA
    {
        cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)), hWnd = _src.Handle, uID = 1, uFlags = 0x1 | 0x2 | 0x4, uCallbackMessage = Callback,
        hIcon = _icon, szTip = _tip, szInfo = "", szInfoTitle = "",
    };

    void Add() { var d = Data(); Shell_NotifyIcon(0 /* add */, ref d); }

    public void Tip(string tip)
    {
        tip = tip.Length > 120 ? tip.Substring(0, 120) : tip;
        if (tip == _tip) return;
        _tip = tip;
        var d = Data(); Shell_NotifyIcon(1 /* modify */, ref d);
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if ((uint)msg == _taskbarCreated) Add();   // the shell restarted: the icon has to be put back
        else if ((uint)msg == Callback)
        {
            var what = (int)l & 0xFFFF;
            if (what == 0x0205 /* right button up */) Show();
            else if (what == 0x0202 /* left button up */) { if (DoubleClick != null) DoubleClick(); else Show(); }
            handled = true;
        }
        return IntPtr.Zero;
    }

    void Show()
    {
        var actions = new List<Action?> { null };
        IntPtr Build(Item[] items)
        {
            var m = CreatePopupMenu();
            foreach (var it in items)
            {
                if (it.Text == null) { AppendMenu(m, 0x800, UIntPtr.Zero, null); continue; }
                if (it.Sub != null) { AppendMenu(m, 0x10, (UIntPtr)(ulong)(long)Build(it.Sub), it.Text); continue; }
                actions.Add(it.Click);
                AppendMenu(m, it.Ticked?.Invoke() == true ? 0x8u : 0u, (UIntPtr)(uint)(actions.Count - 1), it.Text);
            }
            return m;
        }
        var menu = Build(Menu());
        GetCursorPos(out var p);
        SetForegroundWindow(_src.Handle);   // or the menu does not close on a click elsewhere
        var id = TrackPopupMenu(menu, 0x0100 /* return the choice */ | 0x0020 /* bottom aligned */, p.X, p.Y, 0, _src.Handle, IntPtr.Zero);
        DestroyMenu(menu);
        if (id > 0 && id < actions.Count) actions[id]?.Invoke();
    }

    /// A white note on nothing, drawn once.
    static IntPtr MakeIcon()
    {
        const int n = 32;
        var note = new TextBlock { Text = "\u266B", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 25, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Width = n, Height = n, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, -4, 0, 0) };
        note.Measure(new Size(n, n)); note.Arrange(new Rect(0, 0, n, n));
        var bmp = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(note);
        var px = new byte[n * n * 4];
        bmp.CopyPixels(px, n * 4, 0);
        var color = CreateBitmap(n, n, 1, 32, px);
        var mask = CreateBitmap(n, n, 1, 1, new byte[n * n / 8]);
        var info = new ICONINFO { fIcon = true, hbmColor = color, hbmMask = mask };
        var icon = CreateIconIndirect(ref info);
        DeleteObject(color); DeleteObject(mask);
        return icon;
    }

    public void Dispose()
    {
        var d = Data(); Shell_NotifyIcon(2 /* delete */, ref d);
        if (_icon != IntPtr.Zero) { DestroyIcon(_icon); _icon = IntPtr.Zero; }
        _src.Dispose();
    }
}
}
