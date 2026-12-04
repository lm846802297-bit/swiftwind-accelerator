using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Huayi.Core;

namespace Huayi.Ui
{
    public class MainForm : Form
    {
        private readonly AppController _controller;
        private readonly View[] _views;
        private int _active;
        private readonly Timer _anim;
        private string _hover;
        private readonly NotifyIcon _tray;
        private bool _exiting;
        private bool _trayHintShown;
        private float _pulse;
        private RectangleF _railArea;
        private RectangleF _contentArea;

        public const int BaseWidth = 1080;
        public const int BaseHeight = 760;
        private const int TitleHeight = 54;
        private const int RailWidth = 196;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        public MainForm(AppController controller)
        {
            _controller = controller;
            _controller.Changed += OnControllerChanged;

            Text = "花意加速器";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Ink;
            DoubleBuffered = true;
            KeyPreview = true;
            MaximizeBox = false;
            MinimumSize = Size.Empty;

            float dpi = 96f;
            try { dpi = CreateGraphics().DpiX; } catch { }
            Theme.Init(dpi / 96f);

            ClientSize = new Size((int)Theme.Px(BaseWidth), (int)Theme.Px(BaseHeight));
            _views = new View[]
            {
                new HomeView(controller),
                new NodesView(controller),
                new SettingsView(controller)
            };

            _railArea = new RectangleF(0, Theme.Px(TitleHeight), Theme.Px(RailWidth), ClientSize.Height - Theme.Px(TitleHeight));
            _contentArea = new RectangleF(Theme.Px(RailWidth), Theme.Px(TitleHeight),
                ClientSize.Width - Theme.Px(RailWidth), ClientSize.Height - Theme.Px(TitleHeight));

            foreach (var view in _views) view.Bounds = Rectangle.Round(_contentArea);

            _anim = new Timer();
            _anim.Interval = 60;
            _anim.Tick += (s, e) => OnAnimTick();
            _anim.Start();

            _tray = BuildTray();
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _controller.Load();
            _controller.SyncWithSystem();
            _controller.EnsureNodesAsync();
            _controller.Notify();
        }

        private void OnControllerChanged()
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(Invalidate));
            }
            catch
            {
                // 窗口正在销毁
            }
        }

        private void OnAnimTick()
        {
            var view = _views[_active];
            view.Tick();
            if (_controller.Phase == TunnelPhase.Starting || _controller.Phase == TunnelPhase.Stopping)
            {
                _pulse = (_pulse + 0.06f) % 1f;
            }
            Invalidate();
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            Theme.PaintBackdrop(g, ClientRectangle, false);

            // 轨道区域按当前客户区实时计算（窗口尺寸在启动后会变，缓存值会把页脚画到窗外）
            _railArea = new RectangleF(0, Theme.Px(TitleHeight), Theme.Px(RailWidth),
                ClientSize.Height - Theme.Px(TitleHeight));

            // 左侧轨道
            using (var brush = new SolidBrush(Color.FromArgb(0x66, 0x12, 0x08, 0x18)))
            {
                g.FillRectangle(brush, _railArea);
            }
            using (var pen = new Pen(Color.FromArgb(0x33, 0xFF, 0xC1, 0xDC)))
            {
                g.DrawLine(pen, _railArea.Right, _railArea.Top, _railArea.Right, _railArea.Bottom);
            }

            PaintChrome(g);
            PaintRail(g);

            var state = g.Save();
            g.TranslateTransform(_contentArea.X, _contentArea.Y);
            try
            {
                _views[_active].Paint(g);
            }
            finally
            {
                g.Restore(state);
            }
        }

        private void PaintChrome(Graphics g)
        {
            var iconRect = new RectangleF(Theme.Px(22), Theme.Px(13), Theme.Px(28), Theme.Px(28));
            using (var brush = new LinearGradientBrush(iconRect, Theme.Pink, Theme.PinkDeep, 45f))
            {
                Theme.FillRound(g, brush, iconRect, Theme.Px(9f));
            }
            PaintFlower(g, new PointF(iconRect.X + iconRect.Width / 2, iconRect.Y + iconRect.Height / 2),
                Theme.Px(7f), Color.FromArgb(0x2A, 0x0B, 0x1B));

            Theme.Text(g, "花意加速器", Theme.F(13.5f, true), Theme.TextPri,
                new RectangleF(Theme.Px(60), Theme.Px(9), Theme.Px(240), Theme.Px(20)));
            Theme.Text(g, "HUAYI · STAGE", Theme.F(8f, false), Color.FromArgb(0x99, 0xB8, 0x9B, 0xAD),
                new RectangleF(Theme.Px(60), Theme.Px(28), Theme.Px(240), Theme.Px(16)));

            // 状态徽标
            string status = _controller.Phase == TunnelPhase.Up ? "已连接"
                : _controller.Phase == TunnelPhase.Starting ? "连接中"
                : _controller.Phase == TunnelPhase.Stopping ? "断开中"
                : "未连接";
            Color statusColor = _controller.Phase == TunnelPhase.Up ? Theme.Mint : Theme.TextSec;
            var font = Theme.F(10f, true);
            float textWidth = Theme.Measure(g, status, font);
            float pillWidth = textWidth + Theme.Px(30);
            var pill = new RectangleF(ClientSize.Width - Theme.Px(150) - pillWidth, Theme.Px(17), pillWidth, Theme.Px(22));
            Theme.FillRound(g, Color.FromArgb(0x26, statusColor.R, statusColor.G, statusColor.B), pill, pill.Height / 2);
            using (var brush = new SolidBrush(statusColor))
            {
                g.FillEllipse(brush, pill.X + Theme.Px(10), pill.Y + pill.Height / 2 - Theme.Px(2.5f), Theme.Px(5), Theme.Px(5));
            }
            Theme.Text(g, status, font, statusColor, pill, StringAlignment.Center);

            // 窗口按钮
            PaintChromeButton(g, new RectangleF(ClientSize.Width - Theme.Px(88), Theme.Px(9), Theme.Px(34), Theme.Px(30)), "min", _hover == "chrome.min");
            PaintChromeButton(g, new RectangleF(ClientSize.Width - Theme.Px(46), Theme.Px(9), Theme.Px(34), Theme.Px(30)), "close", _hover == "chrome.close");
        }

        private void PaintChromeButton(Graphics g, RectangleF rect, string kind, bool hover)
        {
            if (hover)
            {
                Theme.FillRound(g, Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF), rect, Theme.Px(8f));
            }
            using (var pen = new Pen(hover ? Theme.TextPri : Theme.TextSec, Math.Max(1f, Theme.Px(1.4f))))
            {
                float cx = rect.X + rect.Width / 2;
                float cy = rect.Y + rect.Height / 2;
                if (kind == "min")
                {
                    g.DrawLine(pen, cx - Theme.Px(6), cy, cx + Theme.Px(6), cy);
                }
                else
                {
                    float s = Theme.Px(5f);
                    g.DrawLine(pen, cx - s, cy - s, cx + s, cy + s);
                    g.DrawLine(pen, cx - s, cy + s, cx + s, cy - s);
                }
            }
        }

        private void PaintRail(Graphics g)
        {
            var items = new[] { "首页", "节点", "设置" };
            var ids = new[] { "nav.home", "nav.nodes", "nav.settings" };
            float y = _railArea.Top + Theme.Px(24);

            for (int i = 0; i < items.Length; i++)
            {
                var rect = new RectangleF(Theme.Px(16), y, Theme.Px(RailWidth - 32), Theme.Px(44));
                bool active = i == _active;
                bool hover = _hover == ids[i];

                if (active)
                {
                    using (var brush = new LinearGradientBrush(rect,
                        Color.FromArgb(0x55, 0xFF, 0x83, 0xBA), Color.FromArgb(0x14, 0xFF, 0x83, 0xBA), 30f))
                    {
                        Theme.FillRound(g, brush, rect, Theme.Px(12f));
                    }
                    Theme.StrokeRound(g, Color.FromArgb(0x66, 0xFF, 0x83, 0xBA), Theme.Px(1f), rect, Theme.Px(12f));
                }
                else if (hover)
                {
                    Theme.FillRound(g, Color.FromArgb(0x1E, 0xFF, 0xC1, 0xDC), rect, Theme.Px(12f));
                }

                Color color = active ? Theme.TextPri : Theme.TextSec;
                var iconRect = new RectangleF(rect.X + Theme.Px(14), rect.Y + Theme.Px(12), Theme.Px(20), Theme.Px(20));
                PaintNavIcon(g, iconRect, i, active ? Theme.Pink : color);

                Theme.Text(g, items[i], Theme.F(12.5f, active), color,
                    new RectangleF(iconRect.Right + Theme.Px(10), rect.Y, Theme.Px(100), rect.Height));

                y += Theme.Px(52);
            }

            // 底部信息（页脚贴轨道底部，随窗口高度实时定位）
            string foot = AppController.ProxyMode ? "免费线路 · 系统代理" : "订阅节点 · mihomo";
            Theme.Text(g, foot, Theme.F(9.5f, false), Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD),
                new RectangleF(Theme.Px(16), _railArea.Bottom - Theme.Px(74), Theme.Px(160), Theme.Px(18)));
            Theme.Text(g, "v" + Program.Version, Theme.F(9.5f, false), Color.FromArgb(0x88, 0xB8, 0x9B, 0xAD),
                new RectangleF(Theme.Px(16), _railArea.Bottom - Theme.Px(56), Theme.Px(160), Theme.Px(18)));
        }

        private void PaintNavIcon(Graphics g, RectangleF rect, int index, Color color)
        {
            using (var pen = new Pen(color, Math.Max(1f, Theme.Px(1.5f))))
            {
                float cx = rect.X + rect.Width / 2;
                float cy = rect.Y + rect.Height / 2;
                float s = Theme.Px(7f);
                if (index == 0)
                {
                    var path = new GraphicsPath();
                    path.StartFigure();
                    path.AddLine(cx, cy - s, cx + s, cy - Theme.Px(1));
                    path.AddLine(cx + s, cy - Theme.Px(1), cx + s, cy + s);
                    path.AddLine(cx + s, cy + s, cx - s, cy + s);
                    path.AddLine(cx - s, cy + s, cx - s, cy - Theme.Px(1));
                    path.CloseFigure();
                    g.DrawPath(pen, path);
                    path.Dispose();
                }
                else if (index == 1)
                {
                    g.DrawEllipse(pen, cx - s, cy - s, s * 2, s * 2);
                    g.DrawEllipse(pen, cx - s * 0.42f, cy - s, s * 0.84f, s * 2);
                    g.DrawLine(pen, cx - s, cy, cx + s, cy);
                }
                else
                {
                    g.DrawEllipse(pen, cx - s * 0.55f, cy - s * 0.55f, s * 1.1f, s * 1.1f);
                    for (int i = 0; i < 4; i++)
                    {
                        double angle = Math.PI / 4 + i * Math.PI / 2;
                        float x1 = cx + (float)Math.Cos(angle) * s * 0.75f;
                        float y1 = cy + (float)Math.Sin(angle) * s * 0.75f;
                        float x2 = cx + (float)Math.Cos(angle) * s;
                        float y2 = cy + (float)Math.Sin(angle) * s;
                        g.DrawLine(pen, x1, y1, x2, y2);
                    }
                }
            }
        }

        private static void PaintFlower(Graphics g, PointF center, float radius, Color color)
        {
            using (var brush = new SolidBrush(color))
            {
                for (int i = 0; i < 5; i++)
                {
                    double angle = -Math.PI / 2 + i * Math.PI * 2 / 5;
                    float x = center.X + (float)Math.Cos(angle) * radius * 0.55f;
                    float y = center.Y + (float)Math.Sin(angle) * radius * 0.55f;
                    g.FillEllipse(brush, x - radius * 0.44f, y - radius * 0.44f, radius * 0.88f, radius * 0.88f);
                }
            }
        }

        // ---------------- 交互 ----------------

        private string HitTestChrome(Point point)
        {
            if (point.Y < Theme.Px(TitleHeight))
            {
                if (new RectangleF(ClientSize.Width - Theme.Px(88), Theme.Px(9), Theme.Px(34), Theme.Px(30)).Contains(point)) return "chrome.min";
                if (new RectangleF(ClientSize.Width - Theme.Px(46), Theme.Px(9), Theme.Px(34), Theme.Px(30)).Contains(point)) return "chrome.close";
                return "chrome.drag";
            }

            if (point.X < Theme.Px(RailWidth))
            {
                float y = _railArea.Top + Theme.Px(24);
                var ids = new[] { "nav.home", "nav.nodes", "nav.settings" };
                for (int i = 0; i < 3; i++)
                {
                    var rect = new RectangleF(Theme.Px(16), y, Theme.Px(RailWidth - 32), Theme.Px(44));
                    if (rect.Contains(point)) return ids[i];
                    y += Theme.Px(52);
                }
                return null;
            }

            var local = new Point(point.X - (int)_contentArea.X, point.Y - (int)_contentArea.Y);
            var hot = _views[_active].HitTest(local);
            return hot == null ? null : hot.Id;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string id = HitTestChrome(e.Location);

            if (id != null && id.StartsWith("chrome."))
            {
                if (_hover != id) { _hover = id == "chrome.drag" ? null : id; Invalidate(); }
                _views[_active].MouseMove(new Point(-1, -1));
                Cursor = id == "chrome.drag" ? Cursors.Default : Cursors.Hand;
                return;
            }

            if (id != null && id.StartsWith("nav."))
            {
                if (_hover != id) { _hover = id; Invalidate(); }
                _views[_active].MouseMove(new Point(-1, -1));
                Cursor = Cursors.Hand;
                return;
            }

            if (_hover != null) { _hover = null; Invalidate(); }
            var local = new Point(e.X - (int)_contentArea.X, e.Y - (int)_contentArea.Y);
            _views[_active].MouseMove(local);
            Cursor = _views[_active].CursorFor(local);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = null;
            _views[_active].MouseMove(new Point(-1, -1));
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            string id = HitTestChrome(e.Location);

            if (id == "chrome.drag")
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, 0x2, 0);
                return;
            }
            if (id == "chrome.close")
            {
                Close();
                return;
            }
            if (id == "chrome.min")
            {
                WindowState = FormWindowState.Minimized;
                return;
            }
            if (id != null && id.StartsWith("nav."))
            {
                ShowPage(id == "nav.home" ? "home" : id == "nav.nodes" ? "nodes" : "settings");
                return;
            }

            var local = new Point(e.X - (int)_contentArea.X, e.Y - (int)_contentArea.Y);
            _views[_active].MouseDown(local);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Y < Theme.Px(TitleHeight) || e.X < Theme.Px(RailWidth)) return;
            var local = new Point(e.X - (int)_contentArea.X, e.Y - (int)_contentArea.Y);
            _views[_active].MouseUp(local);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.X < Theme.Px(RailWidth)) return;
            var local = new Point(e.X - (int)_contentArea.X, e.Y - (int)_contentArea.Y);
            if (_views[_active].MouseWheel(e.Delta)) Invalidate();
        }

        // ---------------- 托盘 ----------------

        private NotifyIcon BuildTray()
        {
            var icon = Program.AppIcon;
            var tray = new NotifyIcon();
            tray.Icon = icon ?? SystemIcons.Application;
            tray.Text = "花意加速器";
            tray.Visible = true;

            var menu = new ContextMenuStrip();
            menu.Items.Add("显示主界面", null, (s, e) => ShowFromTray());
            menu.Items.Add("连接 / 断开", null, (s, e) => { _controller.Toggle(); ShowFromTray(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, (s, e) => ExitApp());
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => ShowFromTray();
            return tray;
        }

        private void ShowFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        public void ShowPage(string page)
        {
            int index = page == "nodes" ? 1 : page == "settings" ? 2 : 0;
            if (index == _active) return;
            _views[_active].OnLeave();
            _active = index;
            _views[_active].OnEnter();
            if (!Visible) ShowFromTray();
            Invalidate();
        }

        public void ExitApp()
        {
            _exiting = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!_trayHintShown)
                {
                    _trayHintShown = true;
                    try
                    {
                        _tray.ShowBalloonTip(2000, "花意加速器", "已最小化到托盘，双击图标可恢复。", ToolTipIcon.Info);
                    }
                    catch { }
                }
                return;
            }

            _tray.Visible = false;
            _tray.Dispose();
            _controller.Shutdown();
            base.OnFormClosing(e);
        }
    }
}
