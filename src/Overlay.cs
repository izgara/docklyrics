// The strip itself: a see-through window in the Dock's gap that never takes a click or the keyboard. Without a background it
// covers the whole gap and only the text shows; with one it is the pill, as wide as the line, and glides to each new width.
// Drawn with GDI+ on a layered window (Win.cs): WPF did this before and held ~40 MB for one line of text.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DockLyrics
{
    class Overlay
    {
        readonly Layer _win = new Layer("DockLyrics.Strip", clickThrough: true);
        readonly Glass _glass = new Glass();
        readonly Ui.Timer _frame;
        Settings _s = new Settings();

        enum Phase { Hidden, Shown, Leaving }
        Phase _phase = Phase.Hidden;
        bool _swapping;
        string _displayed = "", _wanted = "";
        bool _gapKnown; Dock.RECT _gap;

        // The window's rectangle in screen pixels: where it is, where it started this glide and where it is going.
        double[] _cur = new double[4], _from = new double[4], _to = new double[4];
        DateTime _glideStart; bool _gliding;

        /// An opacity on its way from one value to another (straight line, like WPF's default), then `Then`.
        class Fade
        {
            public double Value, From, To; public DateTime Start; public double Ms, WaitMs; public Action? Then; public bool Running;
            public void Go(double to, double ms, Action? then, double waitMs = 0)
            {
                From = Value; To = to; Start = DateTime.UtcNow; Ms = ms; WaitMs = waitMs; Then = then; Running = true;
                if (ms <= 0 && waitMs <= 0) { Value = to; Running = false; then?.Invoke(); }
            }
            public void Set(double v) { Value = v; Running = false; Then = null; }
            public void Step(DateTime now)
            {
                if (!Running) return;
                var t = ((now - Start).TotalMilliseconds - WaitMs) / Math.Max(1, Ms);
                if (t < 0) return;
                if (t >= 1) { Value = To; Running = false; var then = Then; Then = null; then?.Invoke(); return; }
                Value = From + (To - From) * t;
            }
        }
        readonly Fade _root = new Fade(), _text = new Fade { Value = 1 };

        // The look, worked out by Apply and Fonts.
        Col _textCol, _bgCol, _edgeCol, _shadowCol, _outlineCol;
        bool _blur, _shadow;
        string _fontNames = "Segoe UI Variable Text";
        float _sizeDip = 14; int _lines = 1;
        StringAlignment _align = StringAlignment.Center;
        double _scale = 1;
        Font? _font; string _fontKey = "";
        Bitmap? _textBmp; string _textKey = "";

        public Overlay()
        {
            _frame = new Ui.Timer(15, Frame);
        }

        /// Windows' Settings > Personalisation > Colours > Transparency effects.
        public static bool BlurAvailable => Glass.Available;

        bool HasBackground => _s.Background != "none";


        /// New settings or a new look of rustyfiles.
        public void Apply(Settings s)
        {
            _s = s;
            var look = Look.Current;
            var mode = s.Background;
            Col bg;
            if (s.BackgroundColor == "accent") bg = look.Accent;
            else if (s.BackgroundColor != "auto" && Look.TryParse(s.BackgroundColor, out var custom)) bg = custom;
            else bg = look.Opaque(mode == "solid" ? "card" : "window");
            byte alpha = mode == "solid" ? (byte)255 : (byte)Math.Round(255 * Math.Max(0, Math.Min(100, s.BackgroundOpacity)) / 100.0);
            Col text;
            if (s.Color == "accent") text = look.Accent;
            else if (s.Color != "auto" && Look.TryParse(s.Color, out var tc)) text = tc;
            else if (!HasBackground) text = Col.White;                                   // over the wallpaper
            else text = Look.Luma(bg) > 0.55 ? Col.FromArgb(0xE6, 0, 0, 0) : Col.White;
            _textCol = text;
            _shadow = s.Shadow;
            // "Shadow": a dark outline round each letter (light one round dark text) with a soft shadow behind it, so the line
            // stays readable over any wallpaper.
            var edge = Look.Luma(text) > 0.5 ? Col.Black : Col.White;
            _outlineCol = edge.WithAlpha(235);
            _shadowCol = edge.WithAlpha((byte)Math.Round(255 * 0.6));
            _fontNames = s.Font == "auto" || s.Font.Trim().Length == 0 ? look.Font : s.Font;

            // Windows only blurs behind a window while its "Transparency effects" are on; without them the pill is the tint alone.
            _blur = mode == "blur" && BlurAvailable;
            _bgCol = bg.WithAlpha(alpha);
            _edgeCol = Look.Luma(bg) > 0.55 ? Col.FromArgb(0x24, 0, 0, 0) : Col.FromArgb(0x24, 255, 255, 255);
            _glass.Tint(((uint)Math.Max((byte)1, alpha) << 24) | ((uint)bg.B << 16) | ((uint)bg.G << 8) | bg.R);
            if (!_blur) _glass.Hide();

            var a = s.Align.ToLowerInvariant();
            _align = HasBackground && s.Width != "fill" ? StringAlignment.Center
                : a == "left" ? StringAlignment.Near : a == "right" ? StringAlignment.Far : StringAlignment.Center;
            _textKey = "";
            if (_gapKnown) { Fonts(); if (_phase != Phase.Hidden) { Retarget(false); if (_blur) _glass.Opacity(1); } }
        }

        /// Text size and line count for the gap's height.
        void Fonts()
        {
            _scale = Win.ScaleAt(_gap.L + _gap.W / 2, _gap.T + _gap.H / 2);
            var h = _gap.H / _scale;
            var lines = Math.Max(1, Math.Min(2, _s.MaxLines));
            var size = (_s.FontSize > 0 ? _s.FontSize : Math.Max(11, Math.Min(17, h * 0.29))) * Look.Current.TextScale;
            if (size * 1.3 * lines > h - (HasBackground ? 6 : 0)) lines = 1;
            _sizeDip = (float)size; _lines = lines;
            var key = _fontNames + "|" + _s.Bold + "|" + Math.Round(size * _scale, 2);
            if (key != _fontKey || _font == null)
            {
                _font?.Dispose();
                _font = Paint.Font(_fontNames, (float)(size * _scale), _s.Bold);
                _fontKey = key; _textKey = "";
            }
        }

        double Margin => HasBackground ? 14 * _scale : 0;

        /// Where the window belongs for the text it shows.
        double[] Target()
        {
            var g = _gap;
            if (!HasBackground || _s.Width == "fill") return new double[] { g.L, g.T, g.W, g.H };
            var w = Math.Ceiling(Paint.Width(_displayed, _font!) + 2 * 20 * _scale);
            w = Math.Max(Math.Min(g.H * 2.2, g.W), Math.Min(w, g.W));
            var a = _s.Align.ToLowerInvariant();
            var x = a == "left" ? g.L : a == "right" ? g.R - w : g.L + (g.W - w) / 2.0;
            return new double[] { Math.Round(x), g.T, w, g.H };
        }

        double GlideMs => Math.Max(120.0, _s.FadeMs * 1.4);
        double HalfMs => Math.Max(0, _s.FadeMs) / 2.0;

        /// Moves the window to where its text needs it. True: it glides there.
        bool Retarget(bool glide)
        {
            _to = Target();
            if (glide && _phase == Phase.Shown && _win.Shown && _s.FadeMs > 0 && (Math.Abs(_to[0] - _cur[0]) > 1 || Math.Abs(_to[2] - _cur[2]) > 1))
            {
                _from = (double[])_cur.Clone(); _glideStart = DateTime.UtcNow; _gliding = true;
                _frame.Start();
                return true;
            }
            _gliding = false; _cur = (double[])_to.Clone();
            Draw();
            return false;
        }

        /// Every 15 ms while something moves or fades.
        void Frame()
        {
            var now = DateTime.UtcNow;
            if (_gliding)
            {
                var t = Math.Min(1, (now - _glideStart).TotalMilliseconds / GlideMs);
                var e = 1 - Math.Pow(1 - t, 3);   // fast, then settling
                for (int i = 0; i < 4; i++) _cur[i] = _from[i] + (_to[i] - _from[i]) * e;
                if (t >= 1) _gliding = false;
            }
            _root.Step(now); _text.Step(now);
            if (_phase == Phase.Hidden) { _frame.Stop(); return; }
            Draw();
            if (!_gliding && !_root.Running && !_text.Running) _frame.Stop();
        }

        /// The strip as it is now: the pill, the line, the window's opacity.
        void Draw()
        {
            if (_phase == Phase.Hidden || _font == null) return;
            int x = (int)Math.Round(_cur[0]), y = (int)Math.Round(_cur[1]), w = Math.Max(1, (int)Math.Round(_cur[2])), h = Math.Max(1, (int)Math.Round(_cur[3]));
            var g = _win.Begin(w, h);
            try
            {
                Paint.Quality(g);
                var r = (float)Math.Min((_blur ? Glass.Corner : Math.Max(0, _s.CornerRadius)) * _scale, h / 2.0);
                if (HasBackground)
                {
                    using (var path = Paint.Round(new RectangleF(0, 0, w, h), r))
                    {
                        if (!_blur) using (var b = new SolidBrush(_bgCol.Gdi)) g.FillPath(b, path);
                    }
                    if (_s.Border)
                        using (var path = Paint.Round(new RectangleF(0.5f, 0.5f, w - 1, h - 1), Math.Max(0, r - 0.5f)))
                        using (var p = new Pen(_edgeCol.Gdi, 1)) g.DrawPath(p, path);
                }
                var m = (int)Math.Round(Margin);
                var tw = Math.Max(1, w - 2 * m);
                var key = _displayed + "|" + tw + "|" + h + "|" + _fontKey + "|" + _textCol + "|" + _shadow + "|" + _lines + "|" + _align;
                if (key != _textKey || _textBmp == null)
                {
                    _textBmp?.Dispose();
                    _textBmp = Paint.Text(_displayed, _font, _textCol, _align, _lines, (float)(_sizeDip * 1.3 * _scale), tw, h,
                        _shadow ? _shadowCol : (Col?)null, (float)(8 * _scale),
                        _shadow ? _outlineCol : (Col?)null, (float)(2 * _scale));
                    _textKey = key;
                }
                Paint.Image(g, _textBmp, m, 0, _text.Value);
            }
            finally { g.Dispose(); }
            _win.Show(x, y, _root.Value);
            if (_blur)
            {
                _glass.Place(_win.Hwnd, x, y, w, h);
                _glass.Opacity(_root.Value);
            }
        }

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
            _text.Go(0, HalfMs, Swap);
            _frame.Start();
        }

        void Appear()
        {
            _displayed = _wanted;
            _text.Set(1);
            _phase = Phase.Shown;
            Fonts();
            _root.Set(0);
            Retarget(false);
            _root.Go(1, HalfMs * 2, null);
            _frame.Start();
            Draw();
        }

        void Swap()
        {
            _swapping = false;
            if (_phase != Phase.Shown) return;
            if (_wanted.Length == 0) { Leave(); return; }
            _displayed = _wanted;
            // A pill that has to widen first: the new line waits until it has room, or it would show broken in two for a moment.
            var wait = Retarget(true) && _to[2] > _from[2] ? GlideMs * 0.6 : 0;
            _text.Go(1, HalfMs, null, wait);
            _frame.Start();
        }

        void Leave()
        {
            _phase = Phase.Leaving;
            _root.Go(0, HalfMs * 2, () =>
            {
                if (_phase != Phase.Leaving) return;
                Vanish();
                if (_wanted.Length > 0 && _gapKnown) Appear();
            });
            _frame.Start();
        }

        void Vanish()
        {
            _frame.Stop(); _gliding = false;
            _root.Set(0); _text.Set(1);
            _glass.Hide();
            _win.Hide();
            _textBmp?.Dispose(); _textBmp = null; _textKey = "";
            _phase = Phase.Hidden; _swapping = false; _displayed = "";
        }

        public bool Showing => _phase != Phase.Hidden;
        public bool IsVisible => _win.Shown;
    }
}
