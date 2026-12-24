// The settings window. Every change is applied and saved at once; while it is open and no song plays, the strip shows a sample line.
// It is drawn with rustyfiles' colours (Look), from a few small controls of its own: WPF's stock ones cannot be recoloured without
// a page of templates each.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using static DockLyrics.Strings;

namespace DockLyrics
{
    class SettingsWindow : Window
    {
        public static SettingsWindow? Open;
        readonly Settings _s;
        readonly Action _changed;
        // rustyfiles' look as it is now, or always dark when the settings say so (Settings.WindowTheme).
        readonly Look _look;
        readonly List<Action> _refresh = new List<Action>();
        readonly Brush _text, _dim, _card, _line, _accent, _accentText;

        public static void ShowIt(Settings s, Action changed)
        {
            if (Open == null)
            {
                Open = new SettingsWindow(s, changed);
                Open.Closed += (_, __) => { Open = null; changed(); };
                Open.Show();
            }
            // Asked for by another program (rustyfiles' Open, a second start): Windows would leave the window behind the others.
            if (Open.WindowState == WindowState.Minimized) Open.WindowState = WindowState.Normal;
            Open.Topmost = true; Open.Topmost = false;
            Open.Activate();
        }

        SettingsWindow(Settings s, Action changed)
        {
            _s = s; _changed = changed;
            _look = s.WindowTheme == "dark"
                ? new Look { Dark = true, Accent = Look.Current.Accent, Font = Look.Current.Font, TextScale = Look.Current.TextScale }
                : Look.Current;
            _text = new SolidColorBrush(_look.C("text")); _dim = new SolidColorBrush(_look.C("text_secondary"));
            _card = new SolidColorBrush(_look.Opaque("card")); _line = new SolidColorBrush(_look.C("border"));
            _accent = new SolidColorBrush(_look.Accent); _accentText = new SolidColorBrush(_look.C("accent_text"));
            Title = "DockLyrics";
            Width = 540; Height = Math.Min(900, SystemParameters.WorkArea.Height - 40);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Loaded += (_, __) => WindowStartupLocation = WindowStartupLocation.Manual;
            Background = new SolidColorBrush(_look.Opaque("window"));
            FontFamily = new FontFamily(_look.Font + ", Segoe UI Variable Text, Segoe UI");
            FontSize = 13 * _look.TextScale;
            Foreground = _text;
            UseLayoutRounding = true;
            SourceInitialized += (_, __) => DarkTitleBar();

            var page = new StackPanel { Margin = new Thickness(22, 14, 22, 20) };

            Header(page, T("Theme"));
            Row(page, null, Chips(Settings.Themes.Select(t => (t, T(char.ToUpper(t[0]) + t.Substring(1)))).ToArray(), () => _s.Theme, v => _s.ApplyTheme(v), keepTheme: true, wide: true));

            Header(page, T("Background"));
            Row(page, T("Style"), Chips(new[] { ("none", T("None")), ("tint", T("Tint")), ("blur", T("Blur")), ("solid", T("Solid")) }, () => _s.Background, v => _s.Background = v));
            var note = new TextBlock { Foreground = _dim, TextWrapping = TextWrapping.Wrap, FontSize = FontSize * 0.92, Margin = new Thickness(0, 0, 0, 4) };
            page.Children.Add(note);
            Action noteShown = () =>
            {
                note.Visibility = _s.Background == "blur" ? Visibility.Visible : Visibility.Collapsed;
                note.Text = Overlay.BlurAvailable ? T("Windows can only blur a rectangle with its own small corners, so Corners has no effect here.")
                    : T("Windows' transparency effects are off, so Blur shows as a tint without the blur.");
            };
            _refresh.Add(noteShown); noteShown();
            Row(page, T("Colour"), ColourPicker(() => _s.BackgroundColor, v => _s.BackgroundColor = v));
            Row(page, T("Opacity"), Slide(5, 100, 5, () => _s.BackgroundOpacity, v => _s.BackgroundOpacity = (int)v, v => v + " %"));
            Row(page, T("Corners"), Slide(0, 32, 1, () => _s.CornerRadius, v => _s.CornerRadius = (int)v, v => v.ToString(CultureInfo.InvariantCulture)));
            Row(page, T("Width"), Chips(new[] { ("fit", T("Fit the line")), ("fill", T("Fill the gap")) }, () => _s.Width, v => _s.Width = v));
            Row(page, T("Border"), Switch(() => _s.Border, v => _s.Border = v));

            Header(page, T("Text"));
            Row(page, T("Font"), Box(() => _s.Font == "auto" ? "" : _s.Font, v => _s.Font = v.Trim().Length == 0 ? "auto" : v.Trim(), T("rustyfiles' font"), 220));
            Row(page, T("Size"), Slide(0, 26, 1, () => _s.FontSize, v => _s.FontSize = v, v => v == 0 ? T("fitted") : v + " px"));
            Row(page, T("Colour"), ColourPicker(() => _s.Color, v => _s.Color = v));
            Row(page, T("Bold"), Switch(() => _s.Bold, v => _s.Bold = v));
            Row(page, T("Shadow"), Switch(() => _s.Shadow, v => _s.Shadow = v));
            Row(page, T("Position"), Chips(new[] { ("left", T("Left")), ("center", T("Center")), ("right", T("Right")) }, () => _s.Align, v => _s.Align = v, keepTheme: true));
            Row(page, T("Lines"), Chips(new[] { ("1", T("One")), ("2", T("Two")) }, () => _s.MaxLines > 1 ? "2" : "1", v => _s.MaxLines = v == "2" ? 2 : 1, keepTheme: true));

            Header(page, T("Behaviour"));
            Row(page, T("Show lyrics"), Switch(() => _s.Show, v => _s.Show = v, keepTheme: true));
            Row(page, T("Song title during the intro"), Switch(() => _s.ShowTitleInIntro, v => _s.ShowTitleInIntro = v, keepTheme: true));
            Row(page, T("Keep the line while paused"), Switch(() => _s.ShowWhenPaused, v => _s.ShowWhenPaused = v, keepTheme: true));
            Row(page, T("Timing"), Slide(-2000, 2000, 50, () => _s.OffsetMs, v => _s.OffsetMs = (int)v,
                v => v == 0 ? "0 s" : (Math.Abs(v) / 1000).ToString("0.00", CultureInfo.InvariantCulture) + " s " + (v > 0 ? T("earlier") : T("later")), keepTheme: true));
            Row(page, T("Fade"), Slide(0, 600, 20, () => _s.FadeMs, v => _s.FadeMs = (int)v, v => v + " ms", keepTheme: true));

            Header(page, T("Players"));
            Row(page, "Spotify", Switch(() => Has("spotify"), v => Player(v, "spotify"), keepTheme: true));
            Row(page, "TIDAL", Switch(() => Has("tidal"), v => Player(v, "tidal"), keepTheme: true));
            Row(page, "Apple Music", Switch(() => Has("applemusic"), v => Player(v, "applemusic", "apple.music", "itunes"), keepTheme: true));

            Header(page, T("General"));
            // Every label and colour is made when the window is: after these two it is opened again, where it stands.
            Action again = () => Dispatcher.BeginInvoke(new Action(() => { var at = new Point(Left, Top); Close(); ShowIt(_s, _changed); if (Open != null) { Open.Left = at.X; Open.Top = at.Y; } }));
            Row(page, T("Language"), Chips(new[] { ("auto", T("Follow rustyfiles")), ("en", "English"), ("tr", "T\u00FCrk\u00E7e") },
                () => _s.Language == "en" || _s.Language == "tr" ? _s.Language : "auto", v => { _s.Language = v; Strings.Use(v); again(); }, keepTheme: true));
            Row(page, T("Settings window"), Chips(new[] { ("auto", T("Follow rustyfiles")), ("dark", T("Always dark")) },
                () => _s.WindowTheme == "dark" ? "dark" : "auto", v => { _s.WindowTheme = v; again(); }, keepTheme: true));
            Row(page, T("Start with Windows"), Switch(App.Autostart, App.SetAutostart, keepTheme: true));
            var link = new TextBlock { Text = T("Open settings.json"), Foreground = _accent, Cursor = Cursors.Hand, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            link.MouseLeftButtonUp += (_, __) => { _s.Save(); try { Process.Start(new ProcessStartInfo(Settings.File) { UseShellExecute = true }); } catch { } };
            page.Children.Add(link);
            page.Children.Add(new TextBlock { Text = T("Lyrics come from LRCLIB (lrclib.net). Only the song's artist, title, album and length are sent."), Foreground = _dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), FontSize = FontSize * 0.92 });
            page.Children.Add(new TextBlock { Text = "DockLyrics " + App.Version, Foreground = _dim, Margin = new Thickness(0, 6, 0, 0), FontSize = FontSize * 0.92 });

            Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        }

        bool Has(string app) => _s.Apps.Any(a => a.Equals(app, StringComparison.OrdinalIgnoreCase));

        void Player(bool on, params string[] names)
        {
            var list = _s.Apps.Where(a => !names.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
            if (on) list.AddRange(names);
            _s.Apps = list.ToArray();
        }

        /// A value changed: a change to the look makes the theme "custom"; then save, apply, and redraw the controls that depend on it.
        void Done(bool keepTheme)
        {
            if (!keepTheme) _s.Theme = "custom";
            _s.Save();
            _changed();
            foreach (var r in _refresh) r();
        }

        void Header(Panel page, string text) =>
            page.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, FontSize = FontSize * 1.08, Margin = new Thickness(0, 18, 0, 6) });

        void Row(Panel page, string? label, FrameworkElement control)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = false, MinHeight = 30 };
            if (label != null)
            {
                var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = _text };
                DockPanel.SetDock(l, System.Windows.Controls.Dock.Left);
                row.Children.Add(l);
                DockPanel.SetDock(control, System.Windows.Controls.Dock.Right);
            }
            control.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(control);
            page.Children.Add(row);
        }

        /// One of several: a row of buttons, the chosen one in the accent colour.
        FrameworkElement Chips((string Value, string Label)[] options, Func<string> get, Action<string> set, bool keepTheme = false, bool wide = false)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var chips = new List<Tuple<string, Border, TextBlock>>();
            foreach (var o in options)
            {
                var label = new TextBlock { Text = o.Label, HorizontalAlignment = HorizontalAlignment.Center };
                var chip = new Border { Child = label, CornerRadius = new CornerRadius(6), Padding = new Thickness(wide ? 22 : 13, 6, wide ? 22 : 13, 6), Margin = new Thickness(panel.Children.Count == 0 ? 0 : 6, 0, 0, 0), Cursor = Cursors.Hand, BorderThickness = new Thickness(1) };
                var value = o.Value;
                chip.MouseLeftButtonUp += (_, __) => { set(value); Done(keepTheme); };
                chips.Add(Tuple.Create(value, chip, label));
                panel.Children.Add(chip);
            }
            Action paint = () =>
            {
                var now = get();
                foreach (var c in chips)
                {
                    var on = c.Item1 == now;
                    c.Item2.Background = on ? _accent : _card; c.Item2.BorderBrush = on ? _accent : _line; c.Item3.Foreground = on ? _accentText : _text;
                }
            };
            _refresh.Add(paint); paint();
            return panel;
        }

        /// On or off.
        FrameworkElement Switch(Func<bool> get, Action<bool> set, bool keepTheme = false)
        {
            var knob = new Ellipse { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) };
            var track = new Border { Width = 40, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = knob, Cursor = Cursors.Hand };
            Action paint = () =>
            {
                var on = get();
                track.Background = on ? _accent : Brushes.Transparent; track.BorderBrush = on ? _accent : _dim;
                knob.Fill = on ? _accentText : _dim; knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            };
            track.MouseLeftButtonUp += (_, __) => { set(!get()); Done(keepTheme); };
            _refresh.Add(paint); paint();
            return track;
        }

        /// A number: drag or click the bar, or turn the wheel over it.
        FrameworkElement Slide(double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> show, bool keepTheme = false)
        {
            const double width = 200;
            var fill = new Border { Background = _accent, CornerRadius = new CornerRadius(2), Height = 4, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            var rail = new Border { Background = _line, CornerRadius = new CornerRadius(2), Height = 4, VerticalAlignment = VerticalAlignment.Center };
            var thumb = new Ellipse { Width = 14, Height = 14, Fill = _accent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            var bar = new Grid { Width = width, Height = 24, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            bar.Children.Add(rail); bar.Children.Add(fill); bar.Children.Add(thumb);
            var value = new TextBlock { Foreground = _dim, Width = 104, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            Action paint = () =>
            {
                var v = Math.Max(min, Math.Min(max, get()));
                var at = (v - min) / (max - min) * (width - 14);
                fill.Width = at + 7; thumb.Margin = new Thickness(at, 0, 0, 0);
                value.Text = show(v);
            };
            Action<double> to = v =>
            {
                v = Math.Max(min, Math.Min(max, Math.Round(v / step) * step));
                if (v == get()) return;
                set(v); Done(keepTheme);
            };
            Action<MouseEventArgs> drag = e => to(min + (e.GetPosition(bar).X - 7) / (width - 14) * (max - min));
            bar.MouseLeftButtonDown += (_, e) => { bar.CaptureMouse(); drag(e); };
            bar.MouseMove += (_, e) => { if (bar.IsMouseCaptured) drag(e); };
            bar.MouseLeftButtonUp += (_, __) => bar.ReleaseMouseCapture();
            bar.MouseWheel += (_, e) => { to(get() + (e.Delta > 0 ? step : -step)); e.Handled = true; };
            _refresh.Add(paint); paint();
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(value); panel.Children.Add(bar);
            return panel;
        }

        /// A line of text, taken when Enter is pressed or the field is left.
        TextBox Box(Func<string> get, Action<string> set, string hint, double width, bool keepTheme = false)
        {
            var box = new TextBox { Width = width, Padding = new Thickness(6, 4, 6, 4), Background = _card, Foreground = _text, BorderBrush = _line, CaretBrush = _text, SelectionBrush = _accent, ToolTip = hint, Text = get() };
            Action take = () => { if (box.Text != get()) { set(box.Text); Done(keepTheme); } };
            box.LostKeyboardFocus += (_, __) => take();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { take(); e.Handled = true; } };
            _refresh.Add(() => { if (!box.IsKeyboardFocused) box.Text = get(); });
            return box;
        }

        /// A colour: the theme's own, the accent, or one typed as #RRGGBB.
        FrameworkElement ColourPicker(Func<string> get, Action<string> set)
        {
            Func<string> kind = () => { var v = get(); return v == "auto" || v == "accent" ? v : "custom"; };
            var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), BorderBrush = _line, BorderThickness = new Thickness(1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var box = Box(() => kind() == "custom" ? get() : "", v =>
            {
                v = v.Trim(); if (v.Length > 0 && v[0] != '#') v = "#" + v;
                Color parsed;
                if (v.Length == 7 && Look.TryParse(v, out parsed)) set(v.ToUpperInvariant());
            }, "#RRGGBB", 84);
            box.Margin = new Thickness(8, 0, 0, 0);
            var chips = Chips(new[] { ("auto", T("Auto")), ("accent", T("Accent")), ("custom", T("Custom")) }, kind, v =>
            {
                if (v != "custom") { set(v); return; }
                if (kind() != "custom") set("#" + _look.Accent.R.ToString("X2") + _look.Accent.G.ToString("X2") + _look.Accent.B.ToString("X2"));
            });
            Action paint = () =>
            {
                var custom = kind() == "custom";
                box.Visibility = swatch.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
                Color c;
                if (custom && Look.TryParse(get(), out c)) swatch.Background = new SolidColorBrush(c);
            };
            _refresh.Add(paint); paint();
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(chips); panel.Children.Add(box); panel.Children.Add(swatch);
            return panel;
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        void DarkTitleBar()
        {
            int on = _look.Dark ? 1 : 0;
            DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20 /* immersive dark mode */, ref on, 4);
        }
    }
}
