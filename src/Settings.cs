using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace DockLyrics
{
    /// %APPDATA%\DockLyrics\settings.json. Written by the settings window and the tray menu; read again when the file is edited by
    /// hand. In the file a property is its name in snake_case (OffsetMs = "offset_ms").
    class Settings
    {
        // ---- what and when
        /// Players whose songs get lyrics: a part of the program's name is enough.
        public string[] Apps { get; set; } = { "spotify", "tidal", "applemusic", "apple.music", "itunes" };
        public bool Show { get; set; } = true;
        /// Lyrics earlier (+) or later (-), in milliseconds.
        public int OffsetMs { get; set; } = 0;
        /// The song's name while no line is sung yet (the intro).
        public bool ShowTitleInIntro { get; set; } = true;
        /// Keep the line on screen while the song is paused.
        public bool ShowWhenPaused { get; set; } = false;
        public int FadeMs { get; set; } = 160;
        /// The interface's language: "auto" (rustyfiles' own, where we have it: English otherwise), "en" or "tr".
        public string Language { get; set; } = "auto";
        /// The settings window: "auto" (rustyfiles' theme: light, dark or black) or "dark" (always dark).
        public string WindowTheme { get; set; } = "auto";

        // ---- the look
        /// "clean", "glass", "solid", "accent", or "custom" once a single value was changed by hand.
        public string Theme { get; set; } = "clean";
        /// "center", "left" or "right" within the gap.
        public string Align { get; set; } = "center";
        /// Text size in pixels at 100 %; 0 = fitted to the dock's height.
        public double FontSize { get; set; } = 0;
        /// A font's name; "auto" = rustyfiles' interface font.
        public string Font { get; set; } = "auto";
        public bool Bold { get; set; } = true;
        /// "auto" (white on the wallpaper, the theme's text colour on a background), "accent", or "#RRGGBB".
        public string Color { get; set; } = "auto";
        public bool Shadow { get; set; } = true;
        /// 1 or 2: a long line may wrap onto a second one.
        public int MaxLines { get; set; } = 2;
        /// "none", "tint" (see-through colour), "blur" (Windows' frosted acrylic; its corners are Windows' own, not a pill) or "solid".
        public string Background { get; set; } = "none";
        /// "auto" (rustyfiles' surface colour), "accent", or "#RRGGBB".
        public string BackgroundColor { get; set; } = "auto";
        /// 0 to 100; "solid" is always 100.
        public int BackgroundOpacity { get; set; } = 60;
        /// 0 to 32; the Dock's islands have 24.
        public int CornerRadius { get; set; } = 24;
        public bool Border { get; set; } = true;
        /// "fit": as wide as the line; "fill": the whole gap.
        public string Width { get; set; } = "fit";

        public static readonly string[] Themes = { "clean", "glass", "solid", "accent" };

        /// A theme is a set of values for the look; nothing else is touched.
        public void ApplyTheme(string name)
        {
            Theme = name;
            Color = "auto"; BackgroundColor = "auto"; CornerRadius = 24; Width = "fit"; Bold = true; Border = true;
            switch (name)
            {
                case "glass": Background = "tint"; BackgroundOpacity = 55; Shadow = false; break;   // the Dock's islands: a see-through pill
                case "solid": Background = "solid"; BackgroundOpacity = 100; Shadow = false; break;
                case "accent": Background = "tint"; BackgroundColor = "accent"; BackgroundOpacity = 92; Shadow = false; Border = false; break;
                default: Theme = "clean"; Background = "none"; BackgroundOpacity = 60; Shadow = true; break;
            }
        }

        public static string File => Path.Combine(App.RoamingDir, "settings.json");
        /// When we last wrote the file ourselves (the watcher skips that change).
        public static DateTime SavedAt;

        static string Snake(string name)
        {
            var sb = new StringBuilder();
            foreach (var ch in name) { if (char.IsUpper(ch) && sb.Length > 0) sb.Append('_'); sb.Append(char.ToLowerInvariant(ch)); }
            return sb.ToString();
        }

        static IEnumerable<PropertyInfo> Props() => typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite);

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!System.IO.File.Exists(File)) { s.Save(); return s; }
                if (!(new JavaScriptSerializer().DeserializeObject(System.IO.File.ReadAllText(File)) is Dictionary<string, object> d)) return s;
                // A file from 0.1 named its font and colour outright; those were the defaults of "auto".
                if (!d.ContainsKey("theme"))
                {
                    if (d.TryGetValue("color", out var c) && "#FFFFFF".Equals(c as string, StringComparison.OrdinalIgnoreCase)) d.Remove("color");
                    if (d.TryGetValue("font", out var f) && "Segoe UI Variable Text".Equals(f as string)) d.Remove("font");
                }
                foreach (var p in Props())
                {
                    if (!d.TryGetValue(Snake(p.Name), out var v) || v == null) continue;
                    try
                    {
                        if (p.PropertyType == typeof(string[])) p.SetValue(s, ((IEnumerable)v).Cast<object>().Select(o => Convert.ToString(o, CultureInfo.InvariantCulture)).ToArray());
                        else p.SetValue(s, Convert.ChangeType(v, p.PropertyType, CultureInfo.InvariantCulture));
                    }
                    catch { }
                }
            }
            catch (Exception e) { App.Log("settings unreadable, defaults used: " + e.Message); return new Settings(); }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(App.RoamingDir);
                var sb = new StringBuilder("{\n");
                var props = Props().ToList();
                for (int i = 0; i < props.Count; i++)
                {
                    var v = props[i].GetValue(this);
                    string text;
                    if (v is string str) text = Quote(str);
                    else if (v is bool b) text = b ? "true" : "false";
                    else if (v is string[] arr) text = "[" + string.Join(", ", arr.Select(Quote)) + "]";
                    else text = Convert.ToString(v, CultureInfo.InvariantCulture);
                    sb.Append("  ").Append(Quote(Snake(props[i].Name))).Append(": ").Append(text).Append(i < props.Count - 1 ? ",\n" : "\n");
                }
                sb.Append("}\n");
                SavedAt = DateTime.UtcNow;
                System.IO.File.WriteAllText(File, sb.ToString());
            }
            catch (Exception e) { App.Log("settings not saved: " + e.Message); }
        }

        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
