// Drawing helpers for GDI+: fonts by name with fallbacks, rounded rectangles, and text with a soft shadow.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace DockLyrics
{
    static class Paint
    {
        static readonly Dictionary<string, FontFamily?> Families = new Dictionary<string, FontFamily?>(StringComparer.OrdinalIgnoreCase);

        static FontFamily? Family(string name)
        {
            if (Families.TryGetValue(name, out var f)) return f;
            try { f = new FontFamily(name); } catch { f = null; }
            return Families[name] = f;
        }

        /// The first of these fonts that is installed, `px` pixels high. "Semibold": Windows keeps a variable font's semibold as a
        /// family of its own ("Segoe UI Variable Text Semibold"); without one, bold.
        public static Font Font(string names, float px, bool semibold)
        {
            foreach (var raw in (names + ",Segoe UI Variable Text,Segoe UI").Split(','))
            {
                var name = raw.Trim();
                if (name.Length == 0) continue;
                if (semibold && Family(name + " Semibold") is FontFamily sb && sb.IsStyleAvailable(FontStyle.Regular)) return new Font(sb, px, FontStyle.Regular, GraphicsUnit.Pixel);
                if (Family(name) is FontFamily fam)
                {
                    var style = semibold && fam.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular;
                    if (fam.IsStyleAvailable(style)) return new Font(fam, px, style, GraphicsUnit.Pixel);
                }
            }
            return new Font(FontFamily.GenericSansSerif, px, semibold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// How text is smoothed. Grey only: ClearType needs a solid background behind the text.
        public static TextRenderingHint Hint = TextRenderingHint.AntiAlias;

        public static void Quality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = Hint;   // grey smoothing: ClearType needs a solid background
            g.CompositingQuality = CompositingQuality.HighQuality;
        }

        /// How wide one line of `text` is, in pixels.
        public static float Width(string text, Font font)
        {
            using (var b = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(b))
            using (var f = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
                return g.MeasureString(text, font, new PointF(0, 0), f).Width;
            }
        }

        /// The text drawn once on its own see-through bitmap (w x h), centred vertically, ellipsis when it does not fit; with a
        /// shadow, a blurred copy in `shadow` lies under it.
        public static Bitmap Text(string text, Font font, Col color, StringAlignment align, int lines, float lineHeight, int w, int h, Col? shadow, float blurPx, Col? outline = null, float outlinePx = 0)
        {
            if (outline is Col oc && outlinePx > 0) return Outlined(text, font, color, align, lines, lineHeight, w, h, shadow, blurPx, oc, outlinePx);
            var bmp = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppPArgb);
            using (var f = new StringFormat(StringFormat.GenericTypographic))
            {
                f.Alignment = align;
                f.LineAlignment = StringAlignment.Center;
                f.Trimming = StringTrimming.EllipsisCharacter;
                f.FormatFlags |= StringFormatFlags.LineLimit;
                if (lines <= 1) f.FormatFlags |= StringFormatFlags.NoWrap;
                var boxH = Math.Min(h, lineHeight * lines + 1);
                var box = new RectangleF(0, (h - boxH) / 2f, w, boxH);
                if (shadow is Col sc)
                {
                    using (var g = Graphics.FromImage(bmp))
                    using (var br = new SolidBrush(sc.Gdi))
                    {
                        Quality(g);
                        g.DrawString(text, font, br, box, f);
                    }
                    Blur(bmp, Math.Max(1, (int)Math.Round(blurPx / 3)));
                }
                using (var g = Graphics.FromImage(bmp))
                using (var br = new SolidBrush(color.Gdi))
                {
                    Quality(g);
                    g.DrawString(text, font, br, box, f);
                }
            }
            return bmp;
        }

        /// The text as outlines: a dark edge of `outlinePx` all round each letter, the letter filled over it, and (optionally) a soft
        /// shadow under both. Drawn from the letters' shapes, so the edge is even on every side.
        static Bitmap Outlined(string text, Font font, Col color, StringAlignment align, int lines, float lineHeight, int w, int h, Col? shadow, float blurPx, Col outline, float outlinePx)
        {
            var bmp = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppPArgb);
            using (var f = new StringFormat(StringFormat.GenericTypographic))
            using (var path = new GraphicsPath())
            {
                f.Alignment = align;
                f.LineAlignment = StringAlignment.Center;
                f.Trimming = StringTrimming.EllipsisCharacter;
                f.FormatFlags |= StringFormatFlags.LineLimit;
                if (lines <= 1) f.FormatFlags |= StringFormatFlags.NoWrap;
                var boxH = Math.Min(h, lineHeight * lines + 1);
                var pad = outlinePx;   // room for the edge at the ends
                var box = new RectangleF(pad, (h - boxH) / 2f, Math.Max(1, w - 2 * pad), boxH);
                path.AddString(text, font.FontFamily, (int)font.Style, font.Size, box, f);
                using (var pen = new Pen(outline.Gdi, outlinePx * 2) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    if (shadow is Col sc)
                    {
                        using (var g = Graphics.FromImage(bmp))
                        using (var sp = new Pen(sc.Gdi, outlinePx * 2) { LineJoin = LineJoin.Round })
                        using (var sb = new SolidBrush(sc.Gdi))
                        {
                            Quality(g);
                            g.DrawPath(sp, path); g.FillPath(sb, path);
                        }
                        Blur(bmp, Math.Max(1, (int)Math.Round(blurPx / 3)));
                    }
                    using (var g = Graphics.FromImage(bmp))
                    using (var fill = new SolidBrush(color.Gdi))
                    {
                        Quality(g);
                        g.DrawPath(pen, path);
                        g.FillPath(fill, path);
                    }
                }
            }
            return bmp;
        }

        /// Three box blurs, which come close to a Gaussian one (all four channels, so premultiplied colour stays right).
        static void Blur(Bitmap bmp, int r)
        {
            int w = bmp.Width, h = bmp.Height;
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            var px = new int[w * h];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            var tmp = new int[px.Length];
            for (int pass = 0; pass < 3; pass++) { BoxH(px, tmp, w, h, r); BoxH(tmp, px, h, w, r, transposed: true); }
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            bmp.UnlockBits(data);
        }

        // One direction of a box blur. Not transposed: along rows of src (w wide) into dst; transposed: along columns, where `w`
        // and `h` are swapped by the caller so the same loop serves.
        static void BoxH(int[] src, int[] dst, int w, int h, int r, bool transposed = false)
        {
            int W = transposed ? h : w;   // the real row width
            int n = 2 * r + 1;
            for (int line = 0; line < h; line++)
            {
                int a = 0, rr = 0, gg = 0, bb = 0;
                Func<int, int> at = i => transposed ? i * W + line : line * W + i;
                for (int i = -r; i <= r; i++)
                {
                    var p = src[at(Math.Max(0, Math.Min(w - 1, i)))];
                    a += (p >> 24) & 255; rr += (p >> 16) & 255; gg += (p >> 8) & 255; bb += p & 255;
                }
                for (int i = 0; i < w; i++)
                {
                    dst[at(i)] = ((a / n) << 24) | ((rr / n) << 16) | ((gg / n) << 8) | (bb / n);
                    var add = src[at(Math.Min(w - 1, i + r + 1))];
                    var del = src[at(Math.Max(0, i - r))];
                    a += ((add >> 24) & 255) - ((del >> 24) & 255);
                    rr += ((add >> 16) & 255) - ((del >> 16) & 255);
                    gg += ((add >> 8) & 255) - ((del >> 8) & 255);
                    bb += (add & 255) - (del & 255);
                }
            }
        }

        /// Draws a bitmap at an opacity (0 to 1).
        public static void Image(Graphics g, Bitmap b, float x, float y, double opacity)
        {
            if (opacity <= 0) return;
            if (opacity >= 1) { g.DrawImage(b, new RectangleF(x, y, b.Width, b.Height)); return; }
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)opacity });
                g.DrawImage(b, new Rectangle((int)Math.Round(x), (int)Math.Round(y), b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
            }
        }
    }
}
