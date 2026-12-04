using System;
using System.Drawing;
using System.Windows.Forms;
using Huayi.Core;

namespace Huayi.Ui
{
    public class SettingsView : View
    {
        private float _scroll;
        private RectangleF _area;

        public SettingsView(AppController controller) : base(controller) { }

        public override void Paint(Graphics g)
        {
            Clear();
            float w = Bounds.Width;
            float h = Bounds.Height;
            float pad = Theme.Px(28);

            Theme.Text(g, "设置", Theme.F(19f, true), Theme.TextPri,
                new RectangleF(pad, Theme.Px(12), Theme.Px(240), Theme.Px(30)));
            Theme.Text(g, "连接方式、内核与隐私", Theme.F(9.5f, false),
                Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(pad, Theme.Px(40), Theme.Px(320), Theme.Px(18)));

            _area = new RectangleF(pad, Theme.Px(74), w - pad * 2, h - Theme.Px(74) - Theme.Px(12));

            var clip = g.Clip;
            g.SetClip(_area);
            float y = _area.Y - _scroll;
            float rowW = _area.Width;

            // 线路来源
            y = Group(g, "线路来源", y);
            bool warpActive = Engine.CurrentBackend == Engine.Backend.Warp;
            y = ActionRow(g, new RectangleF(_area.X, y, rowW, Theme.Px(64)),
                "免费线路 · WARP",
                !Engine.WarpInstalled
                    ? "自带免费线路，不需要订阅（MASQUE over TCP）"
                    : (warpActive ? "使用中 · 无需订阅 · 延迟偏高但国内可用" : "已就绪 · 点右侧切换过来"),
                !Engine.WarpInstalled ? "安装" : (warpActive ? "使用中" : "切换"),
                warpActive, "set.warp");
            y += Theme.Px(8);
            bool subActive = Engine.CurrentBackend == Engine.Backend.Subscription;
            y = ActionRow(g, new RectangleF(_area.X, y, rowW, Theme.Px(64)), "我的订阅",
                Engine.HasSubscription
                    ? "已导入 " + Engine.NodeCount + " 个节点 · " +
                      (Engine.SubscriptionFromFile ? "本地 YAML" : Tidy(Engine.SubscriptionUrl))
                    : "有服务商的话，粘贴 Clash 订阅链接或 YAML",
                Engine.HasSubscription ? "更换" : "填入链接", subActive && Engine.HasSubscription, "set.sub");
            y += Theme.Px(8);
            y = ActionRow(g, new RectangleF(_area.X, y, rowW, Theme.Px(64)), "刷新线路",
                "重新拉取订阅 / 重连内核，刷新节点列表", "立即刷新", false, "set.subrefresh");
            y += Theme.Px(14);

            // 连接方式
            y = Group(g, "连接方式", y);
            y = ChoiceRow(g, new RectangleF(_area.X, y, rowW, Theme.Px(56)), "智能连接",
                AppController.ProxyMode ? "国内直连，海外走代理" : "国内站点直连，海外站点走 VPN", C.SmartMode, "set.smart");
            y += Theme.Px(8);
            y = ChoiceRow(g, new RectangleF(_area.X, y, rowW, Theme.Px(56)), "全局连接",
                AppController.ProxyMode ? "所有请求都交给代理，系统层不拦流量" : "全部应用流量都走系统 VPN", !C.SmartMode, "set.global");
            y += Theme.Px(14);

            // 稳定性
            y = Group(g, "稳定性", y);
            y = ToggleRow(g, new RectangleF(_area.X, y, rowW, Theme.Px(56)), "自动换线",
                C.AutoSwitch ? "连接失效或掉线时自动切换到下一条线路" : "关闭后掉线只提示，不自动切换",
                C.AutoSwitch, "set.autoswitch");
            y += Theme.Px(14);

            // 内核
            y = Group(g, "连接内核", y);
            y = ActionRow(g, new RectangleF(_area.X, y, rowW, Theme.Px(64)), "连接内核",
                Engine.Installed && Engine.WarpInstalled
                    ? "mihomo v1.19.34 · usque v4.2.1（MASQUE）"
                    : "未安装完整，连接前需要先安装（约 34 MB）",
                Engine.Installed && Engine.WarpInstalled ? "已就绪" : "安装内核",
                Engine.Installed && Engine.WarpInstalled, "set.kernel");
            y += Theme.Px(14);

            // 权限
            bool needAdmin = !AppController.ProxyMode;
            string adminSub = Tunnel.IsElevated
                ? "已获得，可以创建和关闭 TUN 虚拟网卡"
                : (needAdmin ? "全局接管（TUN）需要管理员" : "免费线路走系统代理，不需要管理员");
            y = Group(g, "系统权限", y);
            y = ActionRow(g, new RectangleF(_area.X, y, rowW, Theme.Px(64)), "管理员权限",
                adminSub,
                Tunnel.IsElevated ? "已获得" : (needAdmin ? "以管理员重启" : "不需要"),
                Tunnel.IsElevated, "set.elevate");
            y += Theme.Px(14);

            // 关于
            y = Group(g, "关于与隐私", y);
            y = InfoCard(g, new RectangleF(_area.X, y, rowW, Theme.Px(145)), new[]
            {
                new[] { "版本", "v" + Program.Version + " · mihomo 内核", "set.version" },
                new[] { "数据目录", Paths.DataDir, "set.data" },
                new[] { "运行日志", "huayi.log · core.log · 仅本地", "set.log" },
                new[] { "隐私说明", "不收集任何用户数据", "set.privacy" },
                new[] { "项目主页", "github.com/lm846802297-bit/swiftwind-accelerator", "set.repo" }
            });

            float contentHeight = (y + _scroll) - _area.Y;
            g.Clip = clip;

            float maxScroll = Math.Max(0, contentHeight - _area.Height + Theme.Px(10));
            _scroll = Math.Max(0, Math.Min(_scroll, maxScroll));
            if (maxScroll > Theme.Px(20))
            {
                float thumbH = Math.Max(Theme.Px(36), _area.Height * _area.Height / (contentHeight + Theme.Px(10)));
                float thumbY = _area.Y + (_area.Height - thumbH) * (_scroll / maxScroll);
                Theme.FillRound(g, Color.FromArgb(0x22, 0xFF, 0xC1, 0xDC),
                    new RectangleF(_area.Right + Theme.Px(4), _area.Y, Theme.Px(4), _area.Height), Theme.Px(2f));
                Theme.FillRound(g, Color.FromArgb(0x88, 0xFF, 0x83, 0xBA),
                    new RectangleF(_area.Right + Theme.Px(4), thumbY, Theme.Px(4), thumbH), Theme.Px(2f));
            }
        }

        private float Group(Graphics g, string title, float y)
        {
            Theme.Text(g, title, Theme.F(9.5f, true), Color.FromArgb(0xAA, 0xFF, 0x83, 0xBA),
                new RectangleF(_area.X + Theme.Px(2), y, _area.Width, Theme.Px(20)));
            return y + Theme.Px(22);
        }

        private float InfoCard(Graphics g, RectangleF rect, string[][] rows)
        {
            Draw.Card(g, rect, false, 14f);
            float rowH = rect.Height / rows.Length;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = new RectangleF(rect.X, rect.Y + i * rowH, rect.Width, rowH);
                string id = rows[i][2];
                bool hover = HoverId == id;
                if (hover)
                {
                    Theme.FillRound(g, Color.FromArgb(0x1C, 0xFF, 0xC1, 0xDC),
                        new RectangleF(row.X + Theme.Px(4), row.Y + Theme.Px(1), row.Width - Theme.Px(8), row.Height - Theme.Px(2)),
                        Theme.Px(8f));
                }
                Theme.Text(g, rows[i][0], Theme.F(10.5f, false), Theme.TextPri,
                    new RectangleF(row.X + Theme.Px(18), row.Y, Theme.Px(120), row.Height));
                Theme.Text(g, rows[i][1], Theme.F(9.5f, false), hover ? Theme.Rose : Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD),
                    new RectangleF(row.X + Theme.Px(120), row.Y, row.Width - Theme.Px(140), row.Height), StringAlignment.Far);
                Add(id, row);
            }
            return rect.Bottom;
        }

        private float ChoiceRow(Graphics g, RectangleF rect, string title, string desc, bool selected, string id)
        {
            bool hover = HoverId == id;
            Draw.Card(g, rect, hover, 14f);
            var dot = new RectangleF(rect.X + Theme.Px(18), rect.Y + rect.Height / 2 - Theme.Px(8), Theme.Px(16), Theme.Px(16));
            using (var pen = new Pen(selected ? Theme.Pink : Color.FromArgb(0x66, 0xFF, 0xC1, 0xDC), Theme.Px(1.4f)))
            {
                g.DrawEllipse(pen, dot);
            }
            if (selected)
            {
                using (var brush = new SolidBrush(Theme.Pink))
                {
                    g.FillEllipse(brush, dot.X + Theme.Px(4), dot.Y + Theme.Px(4), Theme.Px(8), Theme.Px(8));
                }
            }
            Theme.Text(g, title, Theme.F(12f, true), Theme.TextPri,
                new RectangleF(dot.Right + Theme.Px(14), rect.Y + Theme.Px(10), rect.Width - Theme.Px(120), Theme.Px(20)));
            Theme.Text(g, desc, Theme.F(9.5f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(dot.Right + Theme.Px(14), rect.Y + Theme.Px(30), rect.Width - Theme.Px(120), Theme.Px(18)));
            Add(id, rect);
            return rect.Bottom;
        }

        private float ToggleRow(Graphics g, RectangleF rect, string title, string desc, bool on, string id)
        {
            bool hover = HoverId == id;
            Draw.Card(g, rect, hover, 14f);
            Theme.Text(g, title, Theme.F(12f, true), Theme.TextPri,
                new RectangleF(rect.X + Theme.Px(18), rect.Y + Theme.Px(10), rect.Width - Theme.Px(120), Theme.Px(20)));
            Theme.Text(g, desc, Theme.F(9.5f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(rect.X + Theme.Px(18), rect.Y + Theme.Px(30), rect.Width - Theme.Px(120), Theme.Px(18)));
            Draw.Toggle(g, new RectangleF(rect.Right - Theme.Px(64), rect.Y + rect.Height / 2 - Theme.Px(11), Theme.Px(44), Theme.Px(22)), on, hover);
            Add(id, rect);
            return rect.Bottom;
        }

        private float ActionRow(Graphics g, RectangleF rect, string title, string desc, string action, bool done, string id)
        {
            bool hover = HoverId == id;
            Draw.Card(g, rect, hover, 14f);
            Theme.Text(g, title, Theme.F(12f, true), Theme.TextPri,
                new RectangleF(rect.X + Theme.Px(18), rect.Y + Theme.Px(12), rect.Width - Theme.Px(200), Theme.Px(20)));
            Theme.Text(g, desc, Theme.F(9.5f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(rect.X + Theme.Px(18), rect.Y + Theme.Px(34), rect.Width - Theme.Px(200), Theme.Px(18)));

            float bw = Theme.Px(112);
            var button = new RectangleF(rect.Right - Theme.Px(16) - bw, rect.Y + rect.Height / 2 - Theme.Px(15), bw, Theme.Px(30));
            if (done)
            {
                Theme.Text(g, action, Theme.F(10f, true), Theme.Mint, button, StringAlignment.Far);
            }
            else
            {
                Draw.GhostButton(g, button, action, hover || HoverId == id + ".btn", true);
            }
            Add(id, rect);
            return rect.Bottom;
        }

        private float LinkRow(Graphics g, RectangleF rect, string title, string value, string id)
        {
            bool hover = HoverId == id;
            if (hover)
            {
                Theme.FillRound(g, Color.FromArgb(0x1C, 0xFF, 0xC1, 0xDC), rect, Theme.Px(10f));
            }
            Theme.Text(g, title, Theme.F(10.5f, false), Theme.TextPri,
                new RectangleF(rect.X + Theme.Px(10), rect.Y, Theme.Px(120), rect.Height));
            Theme.Text(g, value, Theme.F(9.5f, false), hover ? Theme.Rose : Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD),
                new RectangleF(rect.X + Theme.Px(120), rect.Y, rect.Width - Theme.Px(140), rect.Height), StringAlignment.Far);
            Add(id, rect);
            return rect.Bottom;
        }

        // 说明：关于区已改为单卡多行（InfoCard），保留 LinkRow 供后续扩展。

        private static string Tidy(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace("\r", " ").Replace("\n", " ");
            return text.Length > 28 ? text.Substring(0, 28) + "…" : text;
        }

        public override bool MouseWheel(int delta)
        {
            _scroll = Math.Max(0, _scroll - delta / 120f * Theme.Px(60));
            return true;
        }

        protected override void OnClick(Hot hot)
        {
            if (hot.Id == "set.smart") { C.SetSmartMode(true); return; }
            if (hot.Id == "set.global") { C.SetSmartMode(false); return; }
            if (hot.Id == "set.autoswitch") { C.AutoSwitch = !C.AutoSwitch; C.Save(); C.Notify(); return; }
            if (hot.Id == "set.warp")
            {
                if (!Engine.WarpInstalled) { Prompt.InstallKernel(); return; }
                if (Engine.CurrentBackend == Engine.Backend.Warp) return;
                Engine.UseWarp();
                C.RefreshSubscriptionAsync();
                return;
            }
            if (hot.Id == "set.sub")
            {
                string text = Prompt.AskSubscription(Engine.SubscriptionFromFile ? "" : Engine.SubscriptionUrl);
                if (text == null) return;
                if (text.Length == 0) { Engine.ClearSubscription(); C.Notify(); return; }
                string result = C.ImportSubscription(text);
                MessageBox.Show(result, "订阅", MessageBoxButtons.OK,
                    result.StartsWith("导入失败", StringComparison.Ordinal) ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                return;
            }
            if (hot.Id == "set.subrefresh") { C.RefreshSubscriptionAsync(); return; }
            if (hot.Id == "set.kernel")
            {
                if (Engine.Installed && Engine.WarpInstalled)
                {
                    Prompt.OpenFolder(Engine.Dir);
                }
                else
                {
                    Prompt.InstallKernel();
                }
                return;
            }
            if (hot.Id == "set.elevate")
            {
                if (!Tunnel.IsElevated) Prompt.Elevate();
                return;
            }
            if (hot.Id == "set.data") { Prompt.OpenFolder(Paths.DataDir); return; }
            if (hot.Id == "set.log")
            {
                try
                {
                    if (System.IO.File.Exists(Paths.LogPath))
                    {
                        System.Diagnostics.Process.Start("notepad.exe", "\"" + Paths.LogPath + "\"");
                    }
                    else
                    {
                        Prompt.OpenFolder(Paths.DataDir);
                    }
                }
                catch (Exception ex) { Log.Warn("打开日志失败 :: " + ex.Message); }
                return;
            }
            if (hot.Id == "set.privacy")
            {
                MessageBox.Show(
                    "花意加速器不收集、不上传任何用户数据。\r\n\r\n" +
                    "· 订阅配置只保存在本机 " + Paths.DataDir + "\r\n" +
                    "· 出口地区通过 cloudflare.com/cdn-cgi/trace 查询\r\n" +
                    "· 隧道由 mihomo 内核在本机建立，日志只写本地文件\r\n" +
                    "· 本程序不含任何统计上报代码",
                    "隐私说明", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (hot.Id == "set.repo")
            {
                Prompt.OpenUrl("https://github.com/lm846802297-bit/swiftwind-accelerator");
                return;
            }
        }
    }
}
