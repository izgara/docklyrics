// The interface's words: English or Turkish. Out of the box the language is rustyfiles' own (Settings.Language "auto"); the
// settings can fix it to either.
using System.Collections.Generic;

namespace DockLyrics
{
    static class Strings
    {
        static readonly Dictionary<string, string> Tr = new Dictionary<string, string>
        {
            ["Settings"] = "Ayarlar", ["Language"] = "Dil", ["Follow rustyfiles"] = "rustyfiles'ı izle", ["Settings window"] = "Ayarlar penceresi", ["Always dark"] = "Her zaman koyu", ["Show lyrics"] = "Şarkı sözlerini göster", ["Start with Windows"] = "Windows ile başlat", ["Quit"] = "Çıkış",
            ["Theme"] = "Tema", ["Clean"] = "Sade", ["Glass"] = "Cam", ["Solid"] = "Dolu", ["Accent"] = "Vurgu", ["Custom"] = "Özel",
            ["Background"] = "Arka plan", ["Style"] = "Stil", ["None"] = "Yok", ["Tint"] = "Renk", ["Blur"] = "Buzlu",
            ["Colour"] = "Renk", ["Auto"] = "Otomatik", ["Opacity"] = "Opaklık", ["Corners"] = "Köşeler", ["Width"] = "Genişlik",
            ["Fit the line"] = "Satıra göre", ["Fill the gap"] = "Boşluğu doldur", ["Border"] = "Kenarlık",
            ["Text"] = "Yazı", ["Font"] = "Yazı tipi", ["Size"] = "Boyut", ["Bold"] = "Kalın", ["Shadow"] = "Gölge", ["Position"] = "Konum",
            ["Left"] = "Sol", ["Center"] = "Orta", ["Right"] = "Sağ", ["Lines"] = "Satır", ["One"] = "Bir", ["Two"] = "İki",
            ["Behaviour"] = "Davranış", ["Song title during the intro"] = "Girişte şarkı adı", ["Keep the line while paused"] = "Duraklatınca satır kalsın",
            ["Timing"] = "Zamanlama", ["Fade"] = "Geçiş", ["Players"] = "Oynatıcılar", ["General"] = "Genel",
            ["Open settings.json"] = "settings.json dosyasını aç", ["Lyrics come from LRCLIB (lrclib.net). Only the song's artist, title, album and length are sent."] = "Sözler LRCLIB'den (lrclib.net) gelir. Yalnızca şarkının sanatçısı, adı, albümü ve süresi gönderilir.",
            ["rustyfiles' font"] = "rustyfiles'ın yazı tipi", ["fitted"] = "otomatik", ["earlier"] = "erken", ["later"] = "geç",
            ["This is how a line of the song looks"] = "Şarkının bir satırı böyle görünür",
            ["Nothing is playing"] = "Şu anda bir şey çalmıyor", ["Lyrics are off"] = "Şarkı sözleri kapalı", ["looking for lyrics"] = "sözler aranıyor",
            ["lyrics server not reached"] = "söz sunucusuna ulaşılamadı", ["no synced lyrics"] = "eşzamanlı söz yok",
            ["Windows' transparency effects are off, so Blur shows as a tint without the blur."] = "Windows'un saydamlık efektleri kapalı; Buzlu, bulanıklık olmadan renk olarak görünür.",
            ["Windows can only blur a rectangle with its own small corners, so Corners has no effect here."] = "Windows yalnızca kendi küçük köşeli dikdörtgenini bulanıklaştırabilir; Köşeler burada etkisizdir.",
            ["waiting for the player"] = "oynatıcı bekleniyor",
            ["The Dock of rustyfiles was not found"] = "rustyfiles'ın Dock'u bulunamadı",
        };

        /// "en" or "tr", worked out by Use.
        public static string Lang = "en";

        /// The settings' choice: "auto" takes rustyfiles' language.
        public static void Use(string setting) => Lang = setting == "en" || setting == "tr" ? setting : (Look.Current.Language.StartsWith("tr", System.StringComparison.OrdinalIgnoreCase) ? "tr" : "en");

        public static string T(string en) => Lang == "tr" && Tr.TryGetValue(en, out var tr) ? tr : en;
    }
}
