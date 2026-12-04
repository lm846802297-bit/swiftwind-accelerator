using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Huayi.Core;

namespace Huayi.Ui
{
    public class HomeView : View
    {
        public HomeView(AppController controller) : base(controller) { }

        public override void Paint(Graphics g)
        {
            Clear();
            float w = Bounds.Width;
            float h = Bounds.Height;
            float pad = Theme.Px(28);

            var node = C.Selected;
            PaintNodeCard(g, new RectangleF(pad, Theme.Px(16), w - pad * 2, Theme.Px(112)), node);

            float y = Theme.Px(144);
            float gap = Theme.Px(14);
            float pillW = (w - pad * 2 - gap) / 2;
            var smart = new RectangleF(pad, y, pillW, Theme.Px(74));
            var global = new RectangleF(pad + pillW + gap, y, pillW, Theme.Px(74));

            Draw.Pill(g, smart, "智能连接", "国内直连 · 外网代理", C.SmartMode, HoverId == "mode.smart");
            Draw.Pill(g, global, "全局连接", AppController.ProxyMode ? "所有请求走代理" : "全部应用走 VPN", !C.SmartMode, HoverId == "mode.global");
            Add("mode.smart", smart);
            Add("mode.global", global);

            float circleD = Theme.Px(190);
            float statsTop = h - Theme.Px(126);
            float blockTop = y + Theme.Px(74);
            float blockH = circleD + Theme.Px(96);
            float gapSpace = (statsTop - Theme.Px(18)) - blockTop;
            if (gapSpace > blockH)
            {
                blockTop += (gapSpace - blockH) * 0.42f;
            }
            var circle = new RectangleF((w - circleD) / 2, blockTop, circleD, circleD);
            PaintPower(g, circle);
            Add("power", circle);

            bool up = C.Phase == TunnelPhase.Up;

            Theme.Text(g, C.Headline, Theme.F(26f, true), up ? Theme.TextPri : Theme.TextPri,
                new RectangleF(0, circle.Bottom + Theme.Px(8), w, Theme.Px(38)), StringAlignment.Center);

            Theme.Text(g, C.Subline, Theme.F(11.5f, false), up ? Theme.Mint : Theme.TextSec,
                new RectangleF(pad, circle.Bottom + Theme.Px(48), w - pad * 2, Theme.Px(22)), StringAlignment.Center);

            if (!Tunnel.IsElevated && !AppController.ProxyMode)
            {
                var warn = new RectangleF(pad, circle.Bottom + Theme.Px(72), w - pad * 2, Theme.Px(20));
                Theme.Text(g, "全局接管需要管理员 · 点击此处以管理员身份重启", Theme.F(10f, false), Theme.Gold,
                    warn, StringAlignment.Center);
                Add("elevate", warn);
            }

            PaintStats(g, new RectangleF(pad, h - Theme.Px(126), w - pad * 2, Theme.Px(84)));

            // 体检概览，填补圆钮与统计之间的留白
            int probed = 0;
            Node best = null;
            foreach (var n in C.Nodes)
            {
                if (!n.HasProbe) continue;
                probed++;
                if (n.Reachable && (best == null || n.LatencyMs < best.LatencyMs)) best = n;
            }
            if (probed > 0)
            {
                string overview = best == null
                    ? "已体检 " + probed + " 条 · 暂无可用线路，请重新体检"
                    : "已体检 " + probed + " 条 · 最快 " + best.LatencyMs + " ms · 质量分仅供参考，真实可用性以连接校验为准";
                Theme.Text(g, overview, Theme.F(9.5f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                    new RectangleF(pad, h - Theme.Px(150), w - pad * 2, Theme.Px(18)), StringAlignment.Center);
            }
            else
            {
                Theme.Text(g, "尚未体检 · 去节点页点「一键体检」，智能连接会优先选最快的线路", Theme.F(9.5f, false),
                    Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD),
                    new RectangleF(pad, h - Theme.Px(150), w - pad * 2, Theme.Px(18)), StringAlignment.Center);
            }

            Theme.Text(g, AppController.ProxyMode ? "免费线路 · 系统代理模式 · 不接管系统网络" : "节点来自你的订阅 · mihomo 内核 · TUN 全局接管", Theme.F(9.5f, false),
                Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD),
                new RectangleF(pad, h - Theme.Px(30), w - pad * 2, Theme.Px(18)), StringAlignment.Center);
        }

        private void PaintNodeCard(Graphics g, RectangleF rect, Node node)
        {
            Draw.Card(g, rect, false);
            Theme.Text(g, "当前节点", Theme.F(10f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(rect.X + Theme.Px(20), rect.Y + Theme.Px(12), Theme.Px(200), Theme.Px(16)));

            Theme.Text(g, node == null ? "尚未获取节点" : node.Name, Theme.F(17f, true), Theme.TextPri,
                new RectangleF(rect.X + Theme.Px(20), rect.Y + Theme.Px(28), rect.Width - Theme.Px(150), Theme.Px(32)));

            Theme.Text(g, node == null ? "点击右上角「获取节点」" : node.Endpoint, Theme.F(10f, false),
                Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(rect.X + Theme.Px(20), rect.Y + Theme.Px(62), rect.Width - Theme.Px(150), Theme.Px(18)));

            string region = "出口地区待连接检测";
            Color regionColor = Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD);
            if (node != null && !string.IsNullOrEmpty(node.RegionCode))
            {
                region = RegionMap.Describe(node.RegionCode, node.RegionDetail);
                bool fresh = (DateTime.Now - node.RegionCheckedAt).TotalMinutes < 10;
                region = fresh ? "最近检测 · " + region : "上次检测 · " + region;
                regionColor = fresh ? Theme.Rose : Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD);
            }
            Theme.Text(g, region, Theme.F(10f, false), regionColor,
                new RectangleF(rect.X + Theme.Px(20), rect.Y + Theme.Px(82), rect.Width - Theme.Px(150), Theme.Px(18)));

            var switchRect = new RectangleF(rect.Right - Theme.Px(96), rect.Y + Theme.Px(42), Theme.Px(80), Theme.Px(28));
            Theme.Text(g, "切换 ›", Theme.F(11f, false), HoverId == "node.switch" ? Theme.Pink : Theme.Rose,
                switchRect, StringAlignment.Far);
            Add("node.switch", switchRect);
        }

        private void PaintPower(Graphics g, RectangleF rect)
        {
            var center = new PointF(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            bool up = C.Phase == TunnelPhase.Up;
            bool starting = C.Phase == TunnelPhase.Starting;
            bool stopping = C.Phase == TunnelPhase.Stopping;
            bool hover = HoverId == "power";

            Color accent = up ? Theme.Mint : starting ? Theme.Gold : stopping ? Theme.Danger : Theme.Pink;

            // 外发光
            float glowR = rect.Width * 0.78f;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(center.X - glowR, center.Y - glowR, glowR * 2, glowR * 2);
                using (var brush = new PathGradientBrush(path))
                {
                    brush.CenterPoint = center;
                    int alpha = hover ? 60 : 40;
                    brush.CenterColor = Color.FromArgb(alpha, accent.R, accent.G, accent.B);
                    brush.SurroundColors = new[] { Color.FromArgb(0, accent.R, accent.G, accent.B) };
                    g.FillPath(brush, path);
                }
            }

            // 内盘
            using (var brush = new LinearGradientBrush(rect,
                Color.FromArgb(0x3A, 0x1F, 0x36), Color.FromArgb(0x14, 0x0A, 0x1A), 90f))
            {
                g.FillEllipse(brush, rect);
            }

            // 圆环
            using (var pen = new Pen(Color.FromArgb(up ? 0xCC : 0x88, accent.R, accent.G, accent.B),
                Theme.Px(up ? 2.2f : 1.6f)))
            {
                var ring = new RectangleF(rect.X + Theme.Px(1), rect.Y + Theme.Px(1), rect.Width - Theme.Px(2), rect.Height - Theme.Px(2));
                g.DrawEllipse(pen, ring);
            }

            if (starting || stopping)
            {
                using (var pen = new Pen(Theme.Pink, Theme.Px(2.6f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    var ring = new RectangleF(rect.X + Theme.Px(1), rect.Y + Theme.Px(1), rect.Width - Theme.Px(2), rect.Height - Theme.Px(2));
                    g.DrawArc(pen, ring, _pulse * 360, 70);
                }
            }

            Color glyph = up ? Theme.Mint : hover ? Theme.Rose : Theme.Pink;
            Draw.PowerGlyph(g, new PointF(center.X, center.Y - Theme.Px(10)), Theme.Px(32f), glyph, 0);

            string label = up ? "断开" : starting ? "连接中" : stopping ? "断开中" : "连接";
            Theme.Text(g, label, Theme.F(11.5f, true), glyph,
                new RectangleF(rect.X, center.Y + Theme.Px(34), rect.Width, Theme.Px(20)), StringAlignment.Center);
        }

        private void PaintStats(Graphics g, RectangleF rect)
        {
            Draw.Card(g, rect, false, 16f);
            float colW = rect.Width / 3f;

            string down = FormatBytes(C.Rx - C._rxBase);
            string upBytes = FormatBytes(C.Tx - C._txBase);

            PaintStatColumn(g, new RectangleF(rect.X, rect.Y, colW, rect.Height), "下行", down, Theme.Mint);
            PaintStatColumn(g, new RectangleF(rect.X + colW, rect.Y, colW, rect.Height), "上行", upBytes, Theme.Sky);
            PaintStatColumn(g, new RectangleF(rect.X + colW * 2, rect.Y, colW, rect.Height), "时长", C.Uptime, Theme.Pink);

            using (var pen = new Pen(Color.FromArgb(0x22, 0xFF, 0xC1, 0xDC)))
            {
                for (int i = 1; i < 3; i++)
                {
                    float x = rect.X + colW * i;
                    g.DrawLine(pen, x, rect.Y + Theme.Px(18), x, rect.Bottom - Theme.Px(18));
                }
            }
        }

        private void PaintStatColumn(Graphics g, RectangleF rect, string label, string value, Color color)
        {
            Theme.Text(g, label, Theme.F(9.5f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(rect.X, rect.Y + Theme.Px(18), rect.Width, Theme.Px(16)), StringAlignment.Center);
            Theme.Text(g, value, Theme.N(15f, true), color,
                new RectangleF(rect.X, rect.Y + Theme.Px(38), rect.Width, Theme.Px(26)), StringAlignment.Center);
        }

        private float _pulse;
        private int _tickCount;

        public override void Tick()
        {
            if (C.Phase == TunnelPhase.Starting || C.Phase == TunnelPhase.Stopping)
            {
                _tickCount++;
                _pulse = (_pulse + 0.045f) % 1f;
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.0") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.0") + " MB";
            return (mb / 1024.0).ToString("0.00") + " GB";
        }

        protected override void OnClick(Hot hot)
        {
            if (hot.Id == "node.switch")
            {
                C.RequestNavigate("nodes");
                return;
            }
            if (hot.Id == "mode.smart")
            {
                C.SetSmartMode(true);
                return;
            }
            if (hot.Id == "mode.global")
            {
                C.SetSmartMode(false);
                return;
            }
            if (hot.Id == "elevate")
            {
                Prompt.Elevate();
                return;
            }
            if (hot.Id == "power")
            {
                if (!Tunnel.IsElevated && !AppController.ProxyMode)
                {
                    Prompt.Elevate();
                    return;
                }
                if (!Engine.Installed || !Engine.WarpInstalled)
                {
                    var result = MessageBox.Show(
                        "还没有装好连接内核（mihomo + 免费线路组件），是否现在下载？\r\n共约 34 MB。",
                        "花意加速器", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
                    if (result == DialogResult.OK) Prompt.InstallKernel();
                    return;
                }
                C.Toggle();
            }
        }
    }
}
