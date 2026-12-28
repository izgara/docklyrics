// The tray icon and its menu, straight on Windows' own calls (Shell_NotifyIcon, a popup menu). Windows Forms did this before and
// cost about 30 MB of memory for one icon; WPF after it most of the rest.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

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
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA d);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int r, IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);

    const uint Callback = 0x8000 + 77;
    readonly IntPtr _hwnd;
    readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    IntPtr _icon;
    string _tip = "DockLyrics";

    /// An entry of the menu: text, whether it is ticked, what a click does; Sub for a submenu; null text for a line.
    public record Item(string? Text, Func<bool>? Ticked = null, Action? Click = null, Item[]? Sub = null);
    public Func<Item[]> Menu = () => new Item[0];
    public Action? DoubleClick;

    public Tray()
    {
        // A window of its own that is never shown: it only receives the icon's messages. Not a message-only one: those miss the
        // "TaskbarCreated" broadcast, and the icon would not come back after the shell restarts.
        _hwnd = Win.Create("DockLyrics.Tray", 0x80 /* tool window */, 0x80000000 /* popup, never shown */, IntPtr.Zero, Hook);
        _icon = MakeIcon();
        Add();
    }

    NOTIFYICONDATA Data() => new NOTIFYICONDATA
    {
        cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)), hWnd = _hwnd, uID = 1, uFlags = 0x1 | 0x2 | 0x4, uCallbackMessage = Callback,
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

    IntPtr Hook(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        if (msg == _taskbarCreated) { Add(); return IntPtr.Zero; }   // the shell restarted: the icon has to be put back
        if (msg == Callback)
        {
            var what = (int)l.ToInt64() & 0xFFFF;
            if (what == 0x0205 /* right button up */) Show();
            else if (what == 0x0202 /* left button up */) { if (DoubleClick != null) DoubleClick(); else Show(); }
            return IntPtr.Zero;
        }
        return Win.DefWindowProc(hwnd, msg, w, l);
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
        SetForegroundWindow(_hwnd);   // or the menu does not close on a click elsewhere
        var id = TrackPopupMenu(menu, 0x0100 /* return the choice */ | 0x0020 /* bottom aligned */, p.X, p.Y, 0, _hwnd, IntPtr.Zero);
        DestroyMenu(menu);
        if (id > 0 && id < actions.Count) actions[id]?.Invoke();
    }

    /// A white note on nothing, drawn once.
    static IntPtr MakeIcon()
    {
        const int n = 32;
        using (var b = new Bitmap(n, n, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(b))
            using (var f = new Font("Segoe UI Symbol", 25, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.DrawString("\u266B", f, Brushes.White, new RectangleF(0, -2, n, n), fmt);
            }
            return b.GetHicon();
        }
    }

    public void Dispose()
    {
        var d = Data(); Shell_NotifyIcon(2 /* delete */, ref d);
        if (_icon != IntPtr.Zero) { DestroyIcon(_icon); _icon = IntPtr.Zero; }
        Win.DestroyWindow(_hwnd);
    }
}
}
