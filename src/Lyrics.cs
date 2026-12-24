// Synced lyrics from LRCLIB (lrclib.net, free, no account). Only the artist, title, album and length of the song are sent.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DockLyrics
{
    record Line(double At, string Text);

    static class Lyrics
    {
        static HttpClient? _http;
        static readonly string CacheDir = Path.Combine(App.LocalDir, "cache");

        static HttpClient Http()
        {
            if (_http == null)
            {
                _http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
                _http.DefaultRequestHeaders.UserAgent.ParseAdd("DockLyrics/" + App.Version);
            }
            return _http;
        }

        /// The song's lines in time order; empty when there are no synced lyrics. Null: the lookup failed (no connection), try later.
        public static async Task<List<Line>?> Get(string artist, string title, string album, double seconds)
        {
            Directory.CreateDirectory(CacheDir);
            string key;
            using (var sha = SHA1.Create())
                key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes((artist + "\n" + title + "\n" + Math.Round(seconds).ToString(CultureInfo.InvariantCulture)).ToLowerInvariant()))).Replace("-", "");
            var hit = Path.Combine(CacheDir, key + ".lrc");
            var miss = Path.Combine(CacheDir, key + ".none");
            if (File.Exists(hit)) return Parse(File.ReadAllText(hit));
            if (File.Exists(miss) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(miss)).TotalDays < 3) return new List<Line>();
            try
            {
                var lrc = await Fetch(artist, title, album, seconds);
                if (lrc == null) { File.WriteAllText(miss, ""); return new List<Line>(); }
                File.WriteAllText(hit, lrc);
                return Parse(lrc);
            }
            catch (Exception e)
            {
                var inner = e.InnerException?.InnerException ?? e.InnerException ?? e;
                App.Log("lookup failed: " + inner.GetType().Name + ": " + inner.Message);
                return null;
            }
        }

        static async Task<string?> Fetch(string artist, string title, string album, double seconds)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
            // 1. The exact song.
            if (seconds > 0)
            {
                var url = "https://lrclib.net/api/get?artist_name=" + E(artist) + "&track_name=" + E(title) + "&duration=" + Math.Round(seconds).ToString(CultureInfo.InvariantCulture);
                if (album.Length > 0) url += "&album_name=" + E(album);
                using (var r = await Http().GetAsync(url))
                {
                    if (r.IsSuccessStatusCode)
                    {
                        var s = Str(json.DeserializeObject(await r.Content.ReadAsStringAsync()) as Dictionary<string, object>, "syncedLyrics");
                        if (!string.IsNullOrWhiteSpace(s)) return s;
                    }
                    else if ((int)r.StatusCode != 404) r.EnsureSuccessStatusCode();
                }
            }
            // 2. A search, with the title as it is and then without "- Remastered 2011", "(feat. X)" and the like.
            var first = artist.Split(new[] { ",", " & ", " feat", " x ", ";" }, StringSplitOptions.None)[0].Trim();
            var tried = new HashSet<string>();
            foreach (var t in new[] { title, Clean(title) })
            {
                if (t.Length == 0 || !tried.Add(t)) continue;
                using (var r = await Http().GetAsync("https://lrclib.net/api/search?track_name=" + E(t) + "&artist_name=" + E(first)))
                {
                    r.EnsureSuccessStatusCode();
                    string? best = null; double bestOff = double.MaxValue;
                    if (json.DeserializeObject(await r.Content.ReadAsStringAsync()) is IEnumerable list)
                        foreach (var o in list)
                        {
                            var e = o as Dictionary<string, object>;
                            var s = Str(e, "syncedLyrics");
                            if (e == null || string.IsNullOrWhiteSpace(s)) continue;
                            double off = 0;
                            if (seconds > 0 && e.TryGetValue("duration", out var du) && du != null)
                                try { off = Math.Abs(Convert.ToDouble(du, CultureInfo.InvariantCulture) - seconds); } catch { }
                            if (off < bestOff) { best = s; bestOff = off; }
                        }
                    if (best != null && bestOff <= 4 && (seconds > 0 || first.Length > 0)) return best;   // another cut of the song would run out of step
                }
            }
            return null;
        }

        static string E(string s) => Uri.EscapeDataString(s);
        static string? Str(Dictionary<string, object>? e, string name) => e != null && e.TryGetValue(name, out var v) ? v as string : null;

        public static string Clean(string title)
        {
            var t = Regex.Replace(title, @"\s*[\(\[][^\)\]]*(feat|ft\.|with |remaster|version|edit|live|mono|stereo|deluxe|bonus|mix|explicit|from )[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
            var dash = t.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0) t = t.Substring(0, dash);
            return t.Trim();
        }

        public static List<Line> Parse(string lrc)
        {
            var list = new List<Line>();
            double offset = 0;
            foreach (var raw in lrc.Split('\n'))
            {
                var rest = raw.Trim();
                var stamps = new List<double>();
                while (rest.StartsWith("[", StringComparison.Ordinal))
                {
                    var end = rest.IndexOf(']');
                    if (end < 0) break;
                    var tag = rest.Substring(1, end - 1);
                    rest = rest.Substring(end + 1);
                    if (tag.StartsWith("offset:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (double.TryParse(tag.Substring(7).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)) offset = ms / 1000;
                        continue;
                    }
                    var colon = tag.IndexOf(':');
                    if (colon > 0 && int.TryParse(tag.Substring(0, colon), out var min) &&
                        double.TryParse(tag.Substring(colon + 1).Replace(':', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
                        stamps.Add(min * 60 + sec);
                }
                var text = Regex.Replace(rest, @"<\d+:\d+(\.\d+)?>", "").Trim();   // word stamps of "enhanced" LRC
                foreach (var s in stamps) list.Add(new Line(Math.Max(0, s - offset), text));
            }
            list.Sort((a, b) => a.At.CompareTo(b.At));
            return list;
        }
    }
}
