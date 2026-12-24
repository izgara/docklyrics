// The strip itself: a see-through window in the Dock's gap that never takes a click or the keyboard. Without a background it
// covers the whole gap and only the text shows; with one it is the pill, as wide as the line, and glides to each new width.
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace DockLyrics
{
    class Overlay : Window
    {
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int cy, uint flags);

        readonly Grid _root = new Grid { Opacity = 0 };
        readonly Border _pill = new Border();
        readonly TextBlock _text = new TextBlock();
        readonly DispatcherTimer _tween;
        IntPtr _hwnd;
        Settings _s = new Settings();

        enum Phase { Hidden, Shown, Leaving }
        Phase _phase = Phase.Hidden;
        bool _swapping;
        string _displayed = "", _wanted = "";
        bool _gapKnown; Dock.RECT _gap;

        // The window's rectangle in screen pixels: where it is, where it started this glide and where it is going.
        double[] _cur = new double[4], _from = new double[4], _to = new double[4];
        DateTime _glideStart;
        bool _blur;
        readonly Glass _glass = new Glass();
        readonly DispatcherTimer _glassFade;

        public Overlay()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; Focusable = false; ResizeMode = ResizeMode.NoResize;
            Left = -10000; Top = -10000; Width = 300; Height = 50; Title = "DockLyrics";
            _text.TextTrimming = TextTrimming.CharacterEllipsis;
            _text.VerticalAlignment = VerticalAlignment.Center;
            _text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            TextOptions.SetTextFormattingMode(_text, TextFormattingMode.Ideal);
            _pill.SnapsToDevicePixels = true;
            _root.Children.Add(_pill);
            _root.Children.Add(_text);
            Content = _root;
            _tween = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            _tween.Tick += (_, __) => Glide();
            // The glass is another window: it follows the strip's own fade by looking at it while one runs.
            _glassFade = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            _glassFade.Tick += (_, __) => { _glass.Opacity(_root.Opacity); if ((_phase == Phase.Shown && _root.Opacity >= 1) || _phase == Phase.Hidden) _glassFade.Stop(); };
            SourceInitialized += (_, __) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                // layered | transparent to the mouse | tool window (no Alt+Tab entry) | never activated
                SetWindowLong(_hwnd, -20, GetWindowLong(_hwnd, -20) | 0x80000 | 0x20 | 0x80 | 0x08000000);
            };
        }

        /// Windows' Settings > Personalisation > Colours > Transparency effects.
        public static bool BlurAvailable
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

        double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;
        bool HasBackground => _s.Background != "none";

        /// New settings or a new look of rustyfiles.
        public void Apply(Settings s)
        {
            _s = s;
            var look = Look.Current;
            var mode = s.Background;
            // Colours.
            Color bg;
            if (s.BackgroundColor == "accent") bg = look.Accent;
            else if (s.BackgroundColor != "auto" && Look.TryParse(s.BackgroundColor, out var custom)) bg = custom;
            else bg = look.Opaque(mode == "solid" ? "card" : "window");
            byte alpha = mode == "solid" ? (byte)255 : (byte)Math.Round(255 * Math.Max(0, Math.Min(100, s.BackgroundOpacity)) / 100.0);
            Color text;
            if (s.Color == "accent") text = look.Accent;
            else if (s.Color != "auto" && Look.TryParse(s.Color, out var tc)) text = tc;
            else if (!HasBackground) text = Colors.White;                                   // over the wallpaper
            else text = Look.Luma(bg) > 0.55 ? Color.FromArgb(0xE6, 0, 0, 0) : Colors.White;
            _text.Foreground = new SolidColorBrush(text);
            _text.Effect = s.Shadow ? new DropShadowEffect { BlurRadius = 7, ShadowDepth = 0, Color = Look.Luma(text) > 0.5 ? Colors.Black : Colors.White, Opacity = 0.85 } : null;
            _text.FontFamily = new FontFamily((s.Font == "auto" || s.Font.Trim().Length == 0 ? look.Font : s.Font) + ", Segoe UI Variable Text, Segoe UI");
            _text.FontWeight = s.Bold ? FontWeights.SemiBold : FontWeights.Normal;

            // The pill.
            // Windows only blurs behind a window while its "Transparency effects" are on; without them the pill is the tint alone.
            _blur = mode == "blur" && BlurAvailable;
            _pill.Background = HasBackground && !_blur ? new SolidColorBrush(Color.FromArgb(alpha, bg.R, bg.G, bg.B)) : null;
            var edge = Look.Luma(bg) > 0.55 ? Color.FromArgb(0x24, 0, 0, 0) : Color.FromArgb(0x24, 255, 255, 255);
            _pill.BorderBrush = new SolidColorBrush(edge);
            _pill.BorderThickness = new Thickness(HasBackground && s.Border ? 1 : 0);
            _glass.Tint(((uint)Math.Max((byte)1, alpha) << 24) | ((uint)bg.B << 16) | ((uint)bg.G << 8) | bg.R);
            if (!_blur) _glass.Hide();

            _text.Margin = HasBackground ? new Thickness(14, 0, 14, 0) : new Thickness(0);
            var a = s.Align.ToLowerInvariant();
            _text.TextAlignment = HasBackground && s.Width != "fill" ? TextAlignment.Center
                : a == "left" ? TextAlignment.Left : a == "right" ? TextAlignment.Right : TextAlignment.Center;
            if (_gapKnown) { Fonts(); if (_phase != Phase.Hidden) { Retarget(false); if (_blur) _glass.Opacity(1); } }
        }

        /// Text size and line count for the gap's height.
        void Fonts()
        {
            var h = _gap.H / Scale;
            var lines = Math.Max(1, Math.Min(2, _s.MaxLines));
            var size = (_s.FontSize > 0 ? _s.FontSize : Math.Max(11, Math.Min(17, h * 0.29))) * Look.Current.TextScale;
            if (size * 1.3 * lines > h - (HasBackground ? 6 : 0)) lines = 1;
            _text.FontSize = size;
            _text.LineHeight = size * 1.3;
            _text.TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;
            _text.MaxHeight = size * 1.3 * lines + 1;
        }

        /// Where the window belongs for the text it shows.
        double[] Target()
        {
            var g = _gap;
            if (!HasBackground || _s.Width == "fill") return new double[] { g.L, g.T, g.W, g.H };
            var scale = Scale;
            var ft = new FormattedText(_displayed, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(_text.FontFamily, _text.FontStyle, _text.FontWeight, _text.FontStretch), _text.FontSize, Brushes.White, scale);
            var w = Math.Ceiling(ft.WidthIncludingTrailingWhitespace * scale + 2 * 20 * scale);
            w = Math.Max(Math.Min(g.H * 2.2, g.W), Math.Min(w, g.W));
            var a = _s.Align.ToLowerInvariant();
            var x = a == "left" ? g.L : a == "right" ? g.R - w : g.L + (g.W - w) / 2.0;
            return new double[] { Math.Round(x), g.T, w, g.H };
        }

        double GlideMs => Math.Max(120.0, _s.FadeMs * 1.4);

        /// Moves the window to where its text needs it. True: it glides there.
        bool Retarget(bool glide)
        {
            _to = Target();
            if (glide && _phase == Phase.Shown && IsVisible && _s.FadeMs > 0 && (Math.Abs(_to[0] - _cur[0]) > 1 || Math.Abs(_to[2] - _cur[2]) > 1))
            {
                _from = (double[])_cur.Clone(); _glideStart = DateTime.UtcNow;
                _tween.Start();
                return true;
            }
            _tween.Stop(); _cur = (double[])_to.Clone(); Move();
            return false;
        }

        void Glide()
        {
            var t = Math.Min(1, (DateTime.UtcNow - _glideStart).TotalMilliseconds / GlideMs);
            var e = 1 - Math.Pow(1 - t, 3);   // fast, then settling
            for (int i = 0; i < 4; i++) _cur[i] = _from[i] + (_to[i] - _from[i]) * e;
            Move();
            if (t >= 1) _tween.Stop();
        }

        void Move()
        {
            if (_hwnd == IntPtr.Zero) return;
            int x = (int)Math.Round(_cur[0]), y = (int)Math.Round(_cur[1]), w = Math.Max(1, (int)Math.Round(_cur[2])), h = Math.Max(1, (int)Math.Round(_cur[3]));
            var scale = Scale;
            var r = Math.Min((_blur ? Glass.Corner : Math.Max(0, _s.CornerRadius)) * scale, h / 2.0);
            _pill.CornerRadius = new CornerRadius(r / scale);
            SetWindowPos(_hwnd, new IntPtr(-1), x, y, w, h, 0x0010 /* no activate */);
            if (_blur && _phase != Phase.Hidden) _glass.Place(_hwnd, x, y, w, h);
        }

        TimeSpan Half => TimeSpan.FromMilliseconds(Math.Max(0, _s.FadeMs) / 2.0);

        /// Called ten times a second: where the gap is now (null: no Dock to stand in) and the line to show ("" for none).
        public void Update(Dock.RECT? gap, string line)
        {
            if (gap == null)
            {
                if (_phase != Phase.Hidden) Vanish();
                _gapKnown = false; _wanted = "";
                return;
            }
            var g = gap.Value;
            if (!_gapKnown || !g.Same(_gap))
            {
                _gap = g; _gapKnown = true;
                Fonts();
                if (_phase != Phase.Hidden) Retarget(false);
            }
            if (line == _wanted) return;
            _wanted = line;
            if (_phase == Phase.Leaving || _swapping) return;       // the running fade picks the new line up when it ends
            if (_phase == Phase.Hidden) { if (line.Length > 0) Appear(); return; }
            if (line.Length == 0) { Leave(); return; }
            _swapping = true;
            Fade(_text, 0, Half, Swap);
        }

        void Appear()
        {
            _displayed = _wanted;
            _text.Text = _displayed;
            _text.BeginAnimation(OpacityProperty, null); _text.Opacity = 1;
            _phase = Phase.Shown;
            Fonts();
            if (!IsVisible) Show();
            if (_blur) { _glass.Opacity(0); _glassFade.Start(); }
            Retarget(false);
            Fade(_root, 1, Half + Half, null);
        }

        void Swap()
        {
            _swapping = false;
            if (_phase != Phase.Shown) return;
            if (_wanted.Length == 0) { Leave(); return; }
            _displayed = _wanted;
            _text.Text = _displayed;
            // A pill that has to widen first: the new line waits until it has room, or it would show broken in two for a moment.
            var wait = Retarget(true) && _to[2] > _from[2] ? TimeSpan.FromMilliseconds(GlideMs * 0.6) : TimeSpan.Zero;
            Fade(_text, 1, Half, null, wait);
        }

        void Leave()
        {
            _phase = Phase.Leaving;
            if (_blur) _glassFade.Start();
            Fade(_root, 0, Half + Half, () =>
            {
                if (_phase != Phase.Leaving) return;
                Vanish();
                if (_wanted.Length > 0 && _gapKnown) Appear();
            });
        }

        void Vanish()
        {
            _tween.Stop();
            _root.BeginAnimation(OpacityProperty, null); _root.Opacity = 0;
            _glassFade.Stop(); _glass.Hide();
            if (IsVisible) Hide();
            _phase = Phase.Hidden; _swapping = false; _displayed = "";
        }

        static void Fade(UIElement what, double to, TimeSpan over, Action? then, TimeSpan wait = default(TimeSpan))
        {
            if (over <= TimeSpan.Zero)
            {
                what.BeginAnimation(OpacityProperty, null); what.Opacity = to;
                then?.Invoke();
                return;
            }
            var a = new DoubleAnimation(to, over) { BeginTime = wait };
            if (then != null) a.Completed += (_, __) => then();
            what.BeginAnimation(OpacityProperty, a);
        }

        public bool Showing => _phase != Phase.Hidden;
    }
}
