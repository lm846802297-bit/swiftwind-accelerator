using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Huayi.Core;

namespace Huayi.Ui
{
    public class NodesView : View
    {
        private float _scroll;
        private const float RowHeight = 74f;
        private const float RowGap = 8f;
        private RectangleF _listArea;

        public NodesView(AppController controller) : base(controller) { }

        public override void Paint(Graphics g)
        {
            Clear();
            float w = Bounds.Width;
            float h = Bounds.Height;
            float pad = Theme.Px(28);

            Theme.Text(g, "线路", Theme.F(19f, true), Theme.TextPri,
                new RectangleF(pad, Theme.Px(12), Theme.Px(240), Theme.Px(30)));
            Theme.Text(g, "WARP 免费节点 · 体检按延迟与丢包打分", Theme.F(9.5f, false),
                Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(pad, Theme.Px(40), Theme.Px(420), Theme.Px(18)));

            float bw = Theme.Px(98);
            float bh = Theme.Px(32);
            float by = Theme.Px(18);
            float gap = Theme.Px(10);
            var probe = new RectangleF(w - pad - bw, by, bw, bh);
            var refresh = new RectangleF(probe.X - gap - bw, by, bw, bh);
            var import = new RectangleF(refresh.X - gap - bw, by, bw, bh);

            Draw.GhostButton(g, import, "导入配置", HoverId == "node.import", false);
            Draw.GhostButton(g, refresh, "重新获取", HoverId == "node.refresh", false);
            Draw.GhostButton(g, probe, C.Probing ? "取消体检" : "一键体检", HoverId == "node.probe", C.Probing);
            Add("node.import", import);
            Add("node.refresh", refresh);
            Add("node.probe", probe);

            // 进度文案
            string progress = C.BusyText;
            if (string.IsNullOrEmpty(progress) && C.Probing)
            {
                int percent = C.ProbeTotal > 0 ? (int)Math.Round(C.ProbeDone * 100.0 / C.ProbeTotal) : 0;
                progress = "体检中 " + C.ProbeDone + "/" + C.ProbeTotal + " · " + percent + "%";
            }
            if (string.IsNullOrEmpty(progress)) progress = C.ProbeText;
            if (!string.IsNullOrEmpty(progress))
            {
                Theme.Text(g, progress, Theme.F(9.5f, false), C.Probing ? Theme.Gold : Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                    new RectangleF(pad, Theme.Px(64), w - pad * 2, Theme.Px(18)));
            }

            _listArea = new RectangleF(pad, Theme.Px(90), w - pad * 2, h - Theme.Px(90) - Theme.Px(12));

            var nodes = C.Nodes;
            if (nodes.Count == 0)
            {
                Draw.Card(g, _listArea, false, 16f);
                Theme.Text(g, "还没有线路", Theme.F(13f, true), Theme.TextPri,
                    new RectangleF(_listArea.X, _listArea.Y + _listArea.Height / 2 - Theme.Px(24), _listArea.Width, Theme.Px(24)), StringAlignment.Center);
                Theme.Text(g, "点击「重新获取」拉取 Cloudflare WARP 免费节点", Theme.F(10f, false),
                    Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                    new RectangleF(_listArea.X, _listArea.Y + _listArea.Height / 2 + Theme.Px(4), _listArea.Width, Theme.Px(20)), StringAlignment.Center);
                return;
            }

            float rowH = Theme.Px(RowHeight);
            float rowGap = Theme.Px(RowGap);
            float total = nodes.Count * (rowH + rowGap) - rowGap;
            float maxScroll = Math.Max(0, total - _listArea.Height);
            _scroll = Math.Max(0, Math.Min(_scroll, maxScroll));

            var clip = g.Clip;
            g.SetClip(_listArea);
            float y = _listArea.Y - _scroll;
            for (int i = 0; i < nodes.Count; i++)
            {
                var row = new RectangleF(_listArea.X, y, _listArea.Width, rowH);
                if (row.Bottom >= _listArea.Y - 4 && row.Y <= _listArea.Bottom + 4)
                {
                    PaintRow(g, row, nodes[i], i);
                }
                y += rowH + rowGap;
            }
            g.Clip = clip;

            if (maxScroll > 1)
            {
                float trackH = _listArea.Height;
                float thumbH = Math.Max(Theme.Px(36), trackH * trackH / total);
                float thumbY = _listArea.Y + (trackH - thumbH) * (_scroll / maxScroll);
                var track = new RectangleF(_listArea.Right + Theme.Px(4), _listArea.Y, Theme.Px(4), trackH);
                Theme.FillRound(g, Color.FromArgb(0x22, 0xFF, 0xC1, 0xDC), track, Theme.Px(2f));
                Theme.FillRound(g, Color.FromArgb(0x88, 0xFF, 0x83, 0xBA),
                    new RectangleF(track.X, thumbY, track.Width, thumbH), Theme.Px(2f));
            }
        }

        private void PaintRow(Graphics g, RectangleF row, Node node, int index)
        {
            bool selected = node.Id == C.SelectedId;
            bool hover = HoverId == "row:" + node.Id;
            Draw.Card(g, row, selected || hover, 14f);

            if (selected)
            {
                Theme.FillRound(g, Theme.Pink, new RectangleF(row.X, row.Y + Theme.Px(16), Theme.Px(3), row.Height - Theme.Px(32)), Theme.Px(1.5f));
            }

            Theme.Text(g, node.Name, Theme.F(13f, true), selected ? Theme.TextPri : Theme.TextPri,
                new RectangleF(row.X + Theme.Px(18), row.Y + Theme.Px(10), row.Width - Theme.Px(180), Theme.Px(22)));

            Theme.Text(g, node.Endpoint, Theme.N(9.5f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(row.X + Theme.Px(18), row.Y + Theme.Px(32), row.Width - Theme.Px(180), Theme.Px(18)));

            string third;
            Color thirdColor = Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD);
            if (!string.IsNullOrEmpty(node.RegionCode))
            {
                third = RegionMap.Describe(node.RegionCode, node.RegionDetail);
                if (node.LatencyMs > 0) third += " · " + node.LatencyMs + " ms";
                if ((DateTime.Now - node.RegionCheckedAt).TotalMinutes < 10) thirdColor = Theme.Rose;
            }
            else if (node.HasProbe && node.Reachable)
            {
                third = "延迟 " + node.LatencyMs + " ms · 抖动 " + node.JitterMs + " ms";
            }
            else if (node.HasProbe)
            {
                third = "探测不可达 · 仍可尝试连接";
                thirdColor = Theme.Danger;
            }
            else
            {
                third = "未体检";
            }
            Theme.Text(g, third, Theme.F(9.5f, false), thirdColor,
                new RectangleF(row.X + Theme.Px(18), row.Y + Theme.Px(50), row.Width - Theme.Px(180), Theme.Px(18)));

            // 分数徽章
            var badge = new RectangleF(row.Right - Theme.Px(112), row.Y + Theme.Px(12), Theme.Px(46), Theme.Px(22));
            Draw.ScoreBadge(g, badge, node);

            // 延迟
            if (node.HasProbe && node.Reachable)
            {
                Theme.Text(g, node.LatencyMs + " ms", Theme.F(9.5f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                    new RectangleF(badge.X - Theme.Px(90), badge.Y + Theme.Px(2), Theme.Px(84), Theme.Px(18)), StringAlignment.Far);
            }

            // 当前标记 / 删除
            var tail = new RectangleF(row.Right - Theme.Px(58), row.Y + Theme.Px(42), Theme.Px(46), Theme.Px(20));
            if (node.Source == NodeSource.Import)
            {
                Theme.Text(g, "删除", Theme.F(9.5f, false), HoverId == "del:" + node.Id ? Theme.Danger : Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD),
                    new RectangleF(row.Right - Theme.Px(24), row.Y + Theme.Px(44), Theme.Px(40), Theme.Px(18)), StringAlignment.Far);
                Add("del:" + node.Id, new RectangleF(row.Right - Theme.Px(46), row.Y + Theme.Px(38), Theme.Px(40), Theme.Px(26)));
            }
            else if (selected)
            {
                Theme.Text(g, "当前", Theme.F(9.5f, true), Theme.Pink,
                    tail, StringAlignment.Far);
            }

            Add("row:" + node.Id, row);
        }

        public override void OnEnter()
        {
            _scroll = 0;
        }

        public override bool MouseWheel(int delta)
        {
            if (delta == 0) return false;
            float rowH = Theme.Px(RowHeight + RowGap);
            float total = C.Nodes.Count * rowH;
            float maxScroll = Math.Max(0, total - _listArea.Height);
            if (maxScroll <= 0) return false;
            _scroll = Math.Max(0, Math.Min(_scroll - delta / 120f * rowH * 1.5f, maxScroll));
            return true;
        }

        protected override void OnClick(Hot hot)
        {
            if (hot.Id == "node.probe")
            {
                C.ProbeAllAsync();
                return;
            }
            if (hot.Id == "node.refresh")
            {
                if (C.Probing) return;
                var confirm = MessageBox.Show("重新获取会替换现有 WARP 线路（导入的线路保留），确定继续？",
                    "花意加速器", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
                if (confirm == DialogResult.OK) C.RefreshNodesAsync();
                return;
            }
            if (hot.Id == "node.import")
            {
                using (var dialog = new OpenFileDialog())
                {
                    dialog.Title = "导入 WireGuard 配置";
                    dialog.Filter = "WireGuard 配置 (*.conf)|*.conf|所有文件 (*.*)|*.*";
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        C.ImportConfig(dialog.FileName);
                    }
                }
                return;
            }
            if (hot.Id.StartsWith("del:"))
            {
                string id = hot.Id.Substring(4);
                var node = C.Nodes.Find(n => n.Id == id);
                if (node == null) return;
                if (MessageBox.Show("确定删除线路「" + node.Name + "」？", "花意加速器",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                {
                    C.DeleteNode(id);
                }
                return;
            }
            if (hot.Id.StartsWith("row:"))
            {
                string id = hot.Id.Substring(4);
                if (id == C.SelectedId) return;
                C.SelectNode(id);
                if (C.Phase == TunnelPhase.Up)
                {
                    if (MessageBox.Show("已切换到新线路，是否立即重连？", "花意加速器",
                            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                    {
                        C.Reconnect();
                    }
                }
            }
        }
    }
}
