using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Huayi.Core;

namespace Huayi.Ui
{
    public class Hot
    {
        public string Id;
        public RectangleF Rect;
        public object Tag;
        public bool Enabled = true;
    }

    /// <summary>
    /// 纯自绘视图。整个窗口只有一层画布，避免 WinForms 子控件在深色主题下的
    /// 透视背景和重绘问题；点击通过矩形热区分发。
    /// </summary>
    public abstract class View
    {
        protected readonly AppController C;
        public Rectangle Bounds;
        public readonly List<Hot> Hots = new List<Hot>();
        public string HoverId;
        public string PressId;

        protected View(AppController controller)
        {
            C = controller;
        }

        public abstract void Paint(Graphics g);

        public virtual void Tick() { }

        public virtual void OnEnter() { }

        public virtual void OnLeave() { }

        protected void Clear()
        {
            Hots.Clear();
        }

        protected Hot Add(string id, RectangleF rect, object tag = null, bool enabled = true)
        {
            var hot = new Hot { Id = id, Rect = rect, Tag = tag, Enabled = enabled };
            Hots.Add(hot);
            return hot;
        }

        public Hot HitTest(Point point)
        {
            for (int i = Hots.Count - 1; i >= 0; i--)
            {
                var hot = Hots[i];
                if (hot.Enabled && hot.Rect.Contains(point)) return hot;
            }
            return null;
        }

        public void MouseMove(Point point)
        {
            var hot = HitTest(point);
            string id = hot == null ? null : hot.Id;
            if (id != HoverId)
            {
                HoverId = id;
                OnHoverChanged(hot);
            }
        }

        protected virtual void OnHoverChanged(Hot hot) { }

        public bool MouseDown(Point point)
        {
            var hot = HitTest(point);
            PressId = hot == null ? null : hot.Id;
            return hot != null;
        }

        public void MouseUp(Point point)
        {
            var hot = HitTest(point);
            string id = hot == null ? null : hot.Id;
            if (id != null && id == PressId) OnClick(hot);
            PressId = null;
        }

        protected virtual void OnClick(Hot hot) { }

        public virtual bool MouseWheel(int delta)
        {
            return false;
        }

        public virtual Cursor CursorFor(Point point)
        {
            return HitTest(point) != null ? Cursors.Hand : Cursors.Default;
        }
    }

    public static class Draw
    {
        public static void Card(Graphics g, RectangleF rect, bool highlight, float radius = 18f)
        {
            using (var brush = new LinearGradientBrush(
                new RectangleF(rect.X, rect.Y, Math.Max(rect.Width, 1), Math.Max(rect.Height, 1)),
                Color.FromArgb(0x22, 0x14, 0x2B),
                Color.FromArgb(0x16, 0x0C, 0x1D), 90f))
            {
                Theme.FillRound(g, brush, rect, Theme.Px(radius));
            }
            Theme.StrokeRound(g, highlight ? Color.FromArgb(0x88, 0xFF, 0x83, 0xBA) : Theme.Stroke,
                Theme.Px(1f), rect, Theme.Px(radius));
        }

        public static void GhostButton(Graphics g, RectangleF rect, string text, bool hover, bool primary)
        {
            if (primary)
            {
                using (var brush = new LinearGradientBrush(rect, Theme.PinkDeep, Theme.Pink, 45f))
                {
                    Theme.FillRound(g, brush, rect, Theme.Px(10f));
                }
                Theme.Text(g, text, Theme.F(12.5f, true), Color.FromArgb(0x2A, 0x0B, 0x1B), rect,
                    StringAlignment.Center);
                return;
            }

            Theme.FillRound(g, hover ? Theme.SurfaceHi : Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF),
                rect, Theme.Px(10f));
            Theme.StrokeRound(g, Theme.Stroke, Theme.Px(1f), rect, Theme.Px(10f));
            Theme.Text(g, text, Theme.F(12.5f, false), hover ? Theme.TextPri : Theme.TextSec, rect,
                StringAlignment.Center);
        }

        public static void Pill(Graphics g, RectangleF rect, string title, string subtitle, bool active, bool hover)
        {
            if (active)
            {
                using (var brush = new LinearGradientBrush(rect,
                    Color.FromArgb(0x4A, 0x17, 0x33), Color.FromArgb(0x2A, 0x12, 0x2A), 30f))
                {
                    Theme.FillRound(g, brush, rect, Theme.Px(16f));
                }
                Theme.StrokeRound(g, Color.FromArgb(0xCC, 0xFF, 0x83, 0xBA), Theme.Px(1.4f), rect, Theme.Px(16f));
            }
            else
            {
                Theme.FillRound(g, hover ? Color.FromArgb(0x26, 0x16, 0x2F) : Color.FromArgb(0x16, 0x0C, 0x1E),
                    rect, Theme.Px(16f));
                Theme.StrokeRound(g, Theme.Stroke, Theme.Px(1f), rect, Theme.Px(16f));
            }

            float iconSize = Theme.Px(30f);
            var iconRect = new RectangleF(rect.X + Theme.Px(14f), rect.Y + (rect.Height - iconSize) / 2, iconSize, iconSize);
            using (var brush = new SolidBrush(active ? Theme.Pink : Theme.SurfaceHi))
            {
                g.FillEllipse(brush, iconRect);
            }

            if (title == "智能连接")
            {
                PaintSparkIcon(g, iconRect, active ? Color.FromArgb(0x2A, 0x0B, 0x1B) : Theme.Rose);
            }
            else
            {
                PaintGlobeIcon(g, iconRect, active ? Color.FromArgb(0x2A, 0x0B, 0x1B) : Theme.Rose);
            }

            var textRect = new RectangleF(iconRect.Right + Theme.Px(10f), rect.Y + Theme.Px(13f),
                rect.Width - iconSize - Theme.Px(26f), Theme.Px(20f));
            Theme.Text(g, title, Theme.F(13.5f, true), active ? Theme.TextPri : Theme.TextSec, textRect);

            var subRect = new RectangleF(textRect.X, rect.Y + Theme.Px(35f), textRect.Width, Theme.Px(18f));
            Theme.Text(g, subtitle, Theme.F(10.5f, false), active ? Theme.Rose : Color.FromArgb(0x7A, 0xB8, 0x9B, 0xAD), subRect);
        }

        private static void PaintSparkIcon(Graphics g, RectangleF rect, Color color)
        {
            float cx = rect.X + rect.Width / 2f;
            float cy = rect.Y + rect.Height / 2f;
            float size = rect.Width * 0.26f;
            Theme.PaintSpark(g, cx, cy - rect.Height * 0.06f, size, color);
            Theme.PaintSpark(g, cx + rect.Width * 0.18f, cy + rect.Height * 0.18f, size * 0.55f, color);
        }

        private static void PaintGlobeIcon(Graphics g, RectangleF rect, Color color)
        {
            float pad = rect.Width * 0.24f;
            var inner = new RectangleF(rect.X + pad, rect.Y + pad, rect.Width - pad * 2, rect.Height - pad * 2);
            using (var pen = new Pen(color, Math.Max(1f, Theme.Px(1.3f))))
            {
                g.DrawEllipse(pen, inner);
                g.DrawLine(pen, inner.X, inner.Y + inner.Height / 2, inner.Right, inner.Y + inner.Height / 2);
                g.DrawEllipse(pen, inner.X + inner.Width * 0.3f, inner.Y, inner.Width * 0.4f, inner.Height);
            }
        }

        public static void Toggle(Graphics g, RectangleF rect, bool on, bool hover)
        {
            float h = rect.Height;
            float w = rect.Width;
            using (var path = Theme.Round(rect, h / 2))
            using (var brush = new SolidBrush(on ? Theme.PinkDeep : Color.FromArgb(0x33, 0x1C, 0x2B)))
            {
                g.FillPath(brush, path);
            }
            if (!on)
            {
                Theme.StrokeRound(g, hover ? Color.FromArgb(0x66, 0xFF, 0xC1, 0xDC) : Theme.Stroke,
                    Theme.Px(1f), rect, h / 2);
            }
            float knob = h - Theme.Px(6f);
            float x = on ? rect.Right - knob - Theme.Px(3f) : rect.X + Theme.Px(3f);
            using (var brush = new SolidBrush(on ? Color.FromArgb(0x2A, 0x0B, 0x1B) : Theme.TextSec))
            {
                g.FillEllipse(brush, x, rect.Y + Theme.Px(3f), knob, knob);
            }
        }

        public static void ScoreBadge(Graphics g, RectangleF rect, Node node)
        {
            Color color;
            string text;
            if (!node.HasProbe)
            {
                color = Color.FromArgb(0x4A, 0xFF, 0xC1, 0xDC);
                text = "--";
            }
            else if (!node.Reachable)
            {
                color = Theme.Danger;
                text = "×";
            }
            else if (node.Score >= 65)
            {
                color = Theme.Mint;
                text = node.Score.ToString();
            }
            else if (node.Score >= 35)
            {
                color = Theme.Gold;
                text = node.Score.ToString();
            }
            else
            {
                color = Theme.Danger;
                text = node.Score.ToString();
            }

            Theme.FillRound(g, Color.FromArgb(0x22, color.R, color.G, color.B), rect, rect.Height / 2);
            Theme.Text(g, text, Theme.N(11.5f, true), color, rect, StringAlignment.Center);
        }

        public static void PowerGlyph(Graphics g, PointF center, float radius, Color color, float sweep)
        {
            using (var pen = new Pen(color, Math.Max(1.5f, Theme.Px(3.2f))))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                var rect = new RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2);
                g.DrawArc(pen, rect, -60 + sweep, 300);
                g.DrawLine(pen, center.X, center.Y - radius * 1.28f, center.X, center.Y - radius * 0.1f);
            }
        }
    }
}
