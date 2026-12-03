using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Huayi.Ui
{
    /// <summary>桃井爱莉舞台配色，取自 Android 版 Theme.kt。</summary>
    public static class Theme
    {
        public static readonly Color Ink = Color.FromArgb(0x0B, 0x07, 0x10);
        public static readonly Color Deep = Color.FromArgb(0x15, 0x0B, 0x1B);
        public static readonly Color Surface = Color.FromArgb(0x1B, 0x10, 0x23);
        public static readonly Color SurfaceHi = Color.FromArgb(0x2A, 0x17, 0x33);
        public static readonly Color Pink = Color.FromArgb(0xFF, 0x83, 0xBA);
        public static readonly Color PinkDeep = Color.FromArgb(0xD9, 0x4C, 0x8B);
        public static readonly Color Rose = Color.FromArgb(0xFF, 0xB7, 0xD3);
        public static readonly Color Gold = Color.FromArgb(0xFF, 0xD3, 0x7A);
        public static readonly Color Mint = Color.FromArgb(0x62, 0xE6, 0xC2);
        public static readonly Color MintDeep = Color.FromArgb(0x18, 0xB9, 0x90);
        public static readonly Color Sky = Color.FromArgb(0xB7, 0x9C, 0xFF);
        public static readonly Color TextPri = Color.FromArgb(0xFF, 0xF4, 0xFA);
        public static readonly Color TextSec = Color.FromArgb(0xB8, 0x9B, 0xAD);
        public static readonly Color Stroke = Color.FromArgb(0x33, 0xFF, 0xC1, 0xDC);
        public static readonly Color Danger = Color.FromArgb(0xFF, 0x71, 0x8E);

        public static float S = 1f;
        public static string FamilyName = "Microsoft YaHei UI";
        public static string NumericFamily = "Bahnschrift";

        private static readonly Dictionary<string, Font> Cache = new Dictionary<string, Font>();
        private static readonly Dictionary<string, Font> NumericCache = new Dictionary<string, Font>();

        public static float Px(float value)
        {
            return value * S;
        }

        public static RectangleF Rect(float x, float y, float w, float h)
        {
            return new RectangleF(Px(x), Px(y), Px(w), Px(h));
        }

        public static Font F(float size, bool bold)
        {
            string key = size.ToString("0.0") + (bold ? "b" : "n");
            Font cached;
            if (Cache.TryGetValue(key, out cached)) return cached;
            var font = new Font(FamilyName, size * S, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
            Cache[key] = font;
            return font;
        }

        public static Font N(float size, bool bold)
        {
            string key = size.ToString("0.0") + (bold ? "b" : "n");
            Font cached;
            if (NumericCache.TryGetValue(key, out cached)) return cached;
            Font font;
            try
            {
                font = new Font(NumericFamily, size * S, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
                if (font.Name != NumericFamily) throw new InvalidOperationException();
            }
            catch
            {
                font = F(size, bold);
            }
            NumericCache[key] = font;
            return font;
        }

        public static void Init(float scale)
        {
            S = scale <= 0 ? 1f : scale;
            Cache.Clear();
            NumericCache.Clear();
            foreach (var name in new[] { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Segoe UI" })
            {
                try
                {
                    using (var family = new FontFamily(name))
                    {
                        FamilyName = name;
                        break;
                    }
                }
                catch
                {
                    // 继续尝试下一个
                }
            }
        }

        public static GraphicsPath Round(RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f);
            if (r <= 0.5f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float d = r * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, Color color, RectangleF rect, float radius)
        {
            using (var path = Round(rect, radius))
            using (var brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
        }

        public static void FillRound(Graphics g, Brush brush, RectangleF rect, float radius)
        {
            using (var path = Round(rect, radius))
            {
                g.FillPath(brush, path);
            }
        }

        public static void StrokeRound(Graphics g, Color color, float width, RectangleF rect, float radius)
        {
            using (var path = Round(rect, radius))
            using (var pen = new Pen(color, width))
            {
                g.DrawPath(pen, path);
            }
        }

        public static void Text(Graphics g, string text, Font font, Color color, RectangleF rect,
            StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center, bool ellipsis = true)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var format = new StringFormat())
            {
                format.Alignment = h;
                format.LineAlignment = v;
                format.FormatFlags = StringFormatFlags.NoWrap;
                format.Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None;
                using (var brush = new SolidBrush(color))
                {
                    g.DrawString(text, font, brush, rect, format);
                }
            }
        }

        public static float Measure(Graphics g, string text, Font font)
        {
            return g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width;
        }

        /// <summary>背景：深紫黑 + 中央粉色舞台光。</summary>
        public static void PaintBackdrop(Graphics g, Rectangle bounds, bool spotlight)
        {
            using (var brush = new LinearGradientBrush(bounds,
                Color.FromArgb(0x0B, 0x07, 0x10), Color.FromArgb(0x17, 0x09, 0x1C), 90f))
            {
                g.FillRectangle(brush, bounds);
            }

            if (!spotlight) return;

            var center = new PointF(bounds.Width * 0.52f, bounds.Height * 0.42f);
            float radius = Math.Max(bounds.Width, bounds.Height) * 0.62f;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(center.X - radius, center.Y - radius, radius * 2, radius * 2);
                using (var brush = new PathGradientBrush(path))
                {
                    brush.CenterPoint = center;
                    brush.CenterColor = Color.FromArgb(46, 0xFF, 0x83, 0xBA);
                    brush.SurroundColors = new[] { Color.FromArgb(0, 0xFF, 0x83, 0xBA) };
                    g.FillPath(brush, path);
                }
            }
        }

        public static void PaintSpark(Graphics g, float x, float y, float size, Color color)
        {
            using (var pen = new Pen(color, Math.Max(1f, Px(1.4f))))
            using (var brush = new SolidBrush(color))
            {
                g.DrawLine(pen, x - size, y, x + size, y);
                g.DrawLine(pen, x, y - size, x, y + size);
                g.FillEllipse(brush, x - size * 0.28f, y - size * 0.28f, size * 0.56f, size * 0.56f);
            }
        }

        public static Color Blend(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }
    }
}
