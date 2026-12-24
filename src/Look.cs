// rustyfiles' look, from the look.json it writes for its add-ons (docs/addons.md there): theme, accent, font, text size, language,
// material and palette. Without the file (an older rustyfiles, or started on its own) Windows' own theme and accent are used.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Media;
using Microsoft.Win32;

namespace DockLyrics
{
    class Look
    {
        public bool Dark = true;
        public bool Black;
        public Color Accent = Color.FromRgb(0x4C, 0xC2, 0xFF);
        public string Font = "Segoe UI Variable Text";
        public double TextScale = 1;
        /// The language rustyfiles' interface is in (without its file: the one it passed with --lang, or Windows').
        public string Language = "en";
        public string Material = "acrylic";
        public bool FromFile;
        readonly Dictionary<string, Color> _colors = new Dictionary<string, Color>();

        public static Look Current = new Look();
        public static string? LangArg, ThemeArg;
        static DateTime _stamp; static string _sig = ""; static string? _path;

        /// A colour of the palette, or the stand-in when rustyfiles gave none.
        public Color C(string name)
        {
            if (_colors.TryGetValue(name, out var c)) return c;
            switch (name)
            {
                case "window": return Black ? Colors.Black : Dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
                case "card": return Black ? Color.FromRgb(0x12, 0x12, 0x12) : Dark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xFB, 0xFB, 0xFB);
                case "text": return Dark ? Color.FromArgb(0xF0, 255, 255, 255) : Color.FromArgb(0xE6, 0, 0, 0);
                case "text_secondary": return Dark ? Color.FromArgb(0xB3, 255, 255, 255) : Color.FromArgb(0x9E, 0, 0, 0);
                case "border": return Dark ? Color.FromArgb(0x20, 255, 255, 255) : Color.FromArgb(0x1C, 0, 0, 0);
                case "hover": return Dark ? Color.FromArgb(0x12, 255, 255, 255) : Color.FromArgb(0x0C, 0, 0, 0);
                case "accent": return Accent;
                case "accent_text": return Luma(Accent) > 0.55 ? Color.FromArgb(0xE6, 0, 0, 0) : Colors.White;
                default: return Dark ? Colors.White : Colors.Black;
            }
        }

        public static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

        /// The same colour without see-through (a colour meant to lie over glass, laid on the window colour instead).
        public Color Opaque(string name)
        {
            var c = C(name);
            if (c.A == 255) return c;
            var b = Dark ? (Black ? Colors.Black : Color.FromRgb(0x20, 0x20, 0x20)) : Color.FromRgb(0xF3, 0xF3, 0xF3);
            double a = c.A / 255.0;
            return Color.FromRgb((byte)(c.R * a + b.R * (1 - a)), (byte)(c.G * a + b.G * (1 - a)), (byte)(c.B * a + b.B * (1 - a)));
        }

        static string? Find()
        {
            var env = Environment.GetEnvironmentVariable("RUSTYFILES_LOOK");
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            try
            {
                // <add-ons folder>\docklyrics\<version>\docklyrics.exe -> <add-ons folder>\look.json
                var up = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(App.ExePath) ?? ".", "..", "..", "look.json"));
                if (File.Exists(up)) return up;
            }
            catch { }
            var usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "rustyfiles-addons", "look.json");
            return File.Exists(usual) ? usual : null;
        }

        /// Reads the look again when it changed. True: it did.
        public static bool Refresh()
        {
            try
            {
                if (_path == null || !File.Exists(_path)) _path = Find();
                var look = new Look();
                string sig;
                if (_path != null)
                {
                    var stamp = File.GetLastWriteTimeUtc(_path);
                    if (stamp == _stamp && _sig.Length > 0) return false;
                    _stamp = stamp;
                    var text = File.ReadAllText(_path);
                    sig = text;
                    if (!(new JavaScriptSerializer().DeserializeObject(text) is Dictionary<string, object> d)) return false;
                    look.FromFile = true;
                    var theme = S(d, "theme") ?? "dark";
                    look.Dark = theme != "light"; look.Black = theme == "black";
                    look.Language = S(d, "language") ?? "en";
                    look.Font = S(d, "font") ?? look.Font;
                    look.Material = S(d, "material") ?? "acrylic";
                    if (d.TryGetValue("text_percent", out var tp) && tp != null) look.TextScale = Math.Max(0.5, Math.Min(2, Convert.ToDouble(tp, CultureInfo.InvariantCulture) / 100));
                    if (TryParse(S(d, "accent"), out var acc)) look.Accent = acc;
                    if (d.TryGetValue("colors", out var co) && co is Dictionary<string, object> colors)
                        foreach (var kv in colors)
                            if (TryParse(kv.Value as string, out var c)) look._colors[kv.Key] = c;
                }
                else
                {
                    // No rustyfiles look: Windows' own.
                    var light = Reg(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme") is int l && l != 0;
                    if (ThemeArg == "light") light = true; else if (ThemeArg == "dark" || ThemeArg == "black") light = false;
                    look.Dark = !light; look.Black = ThemeArg == "black";
                    if (Reg(@"Software\Microsoft\Windows\DWM", "AccentColor") is int abgr)
                        look.Accent = Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
                    look.Language = LangArg != null && LangArg != "system" ? LangArg : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                    sig = look.Dark + "|" + look.Black + "|" + look.Accent + "|" + look.Language;
                    if (sig == _sig) return false;
                }
                _sig = sig;
                Current = look;
                return true;
            }
            catch (Exception e) { App.Log("look not read: " + e.Message); return false; }
        }

        static object? Reg(string key, string name)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(key)) return k?.GetValue(name);
        }

        static string? S(Dictionary<string, object> d, string name) => d.TryGetValue(name, out var v) ? v as string : null;

        /// "#RRGGBB" or "#RRGGBBAA", as look.json writes colours.
        public static bool TryParse(string? s, out Color c)
        {
            c = Colors.Transparent;
            if (s == null) return false;
            s = s.Trim().TrimStart('#');
            if (s.Length != 6 && s.Length != 8) return false;
            if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
            c = s.Length == 6
                ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v)
                : Color.FromArgb((byte)v, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8));
            return true;
        }
    }
}
