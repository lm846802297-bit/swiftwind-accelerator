using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Huayi.Core;

namespace Huayi.Ui
{
    public static class Prompt
    {
        public static void Elevate()
        {
            var result = MessageBox.Show(
                "建立和关闭 VPN 隧道需要管理员权限。\r\n是否以管理员身份重新启动花意加速器？",
                "需要管理员权限", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (result != DialogResult.Yes) return;

            if (Tunnel.Elevate())
            {
                Application.Exit();
            }
            else
            {
                MessageBox.Show("提权被取消或失败，隧道功能不可用。", "花意加速器",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public static void InstallKernel()
        {
            if (Engine.Installed && Engine.WarpInstalled)
            {
                MessageBox.Show("mihomo 内核与免费线路都已安装。", "花意加速器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!Engine.IsElevated)
            {
                Elevate();
                return;
            }

            Exception error = null;
            bool ok = false;
            using (var dialog = new ProgressDialog("正在下载并安装内核", "mihomo 约 21 MB，免费线路组件约 13 MB"))
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        ok = Engine.TryInstall(message => dialog.SetMessage(message))
                             && Engine.TryInstallWarp(message => dialog.SetMessage(message));
                        if (ok)
                        {
                            Engine.EnsureWarpAccount(message => dialog.SetMessage(message));
                            Engine.UseWarp();
                        }
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                        Log.Error("安装内核失败", ex);
                    }
                    finally
                    {
                        try { dialog.BeginInvoke(new Action(dialog.Close)); } catch { }
                    }
                });
                thread.IsBackground = true;
                thread.Start();
                dialog.ShowDialog();
            }

            if (ok)
            {
                MessageBox.Show("内核安装完成，免费线路已就绪。\r\n" +
                                "点「以管理员重启」后即可连接；也可以到设置页填入自己的订阅。", "花意加速器",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show("内核安装未完成：" + (error == null ? "请检查网络后重试" : error.Message),
                    "花意加速器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>订阅链接 / YAML 的输入框。返回 null 表示用户取消。</summary>
        public static string AskSubscription(string current)
        {
            using (var form = new Form())
            {
                form.Text = "填入订阅";
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterScreen;
                form.BackColor = Theme.Surface;
                form.ForeColor = Theme.TextPri;
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ShowInTaskbar = false;
                form.TopMost = true;
                form.ClientSize = new Size((int)Theme.Px(560), (int)Theme.Px(220));

                var label = new Label
                {
                    Text = "粘贴 Clash 订阅链接，或直接粘贴订阅 YAML：",
                    ForeColor = Theme.TextSec,
                    Font = Theme.F(9.5f, false),
                    Bounds = new Rectangle((int)Theme.Px(20), (int)Theme.Px(16), (int)Theme.Px(520), (int)Theme.Px(20))
                };

                var box = new TextBox
                {
                    Text = current ?? "",
                    Multiline = true,
                    ScrollBars = ScrollBars.Vertical,
                    Font = Theme.F(9.5f, false),
                    Bounds = new Rectangle((int)Theme.Px(20), (int)Theme.Px(42), (int)Theme.Px(520), (int)Theme.Px(110))
                };

                var ok = new Button
                {
                    Text = "保存",
                    DialogResult = DialogResult.OK,
                    Bounds = new Rectangle((int)Theme.Px(376), (int)Theme.Px(168), (int)Theme.Px(76), (int)Theme.Px(30))
                };
                var cancel = new Button
                {
                    Text = "取消",
                    DialogResult = DialogResult.Cancel,
                    Bounds = new Rectangle((int)Theme.Px(464), (int)Theme.Px(168), (int)Theme.Px(76), (int)Theme.Px(30))
                };

                form.Controls.Add(label);
                form.Controls.Add(box);
                form.Controls.Add(ok);
                form.Controls.Add(cancel);
                form.AcceptButton = ok;
                form.CancelButton = cancel;

                return form.ShowDialog() == DialogResult.OK ? box.Text.Trim() : null;
            }
        }

        public static void OpenFolder(string path)
        {
            try
            {
                System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                Log.Warn("打开目录失败 :: " + ex.Message);
            }
        }

        public static void OpenUrl(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception ex)
            {
                Log.Warn("打开链接失败 :: " + ex.Message);
            }
        }
    }

    /// <summary>深色极简进度窗，用于下载内核这类无法瞬时完成的操作。</summary>
    public class ProgressDialog : Form
    {
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly System.Windows.Forms.Timer _timer;
        private int _dots;

        public ProgressDialog(string title, string subtitle)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Surface;
            Size = new Size((int)Theme.Px(400), (int)Theme.Px(120));
            ShowInTaskbar = false;
            TopMost = true;

            _title = new Label();
            _title.Text = title;
            _title.ForeColor = Theme.TextPri;
            _title.Font = Theme.F(12f, true);
            _title.AutoSize = false;
            _title.Bounds = new Rectangle((int)Theme.Px(24), (int)Theme.Px(24), (int)Theme.Px(352), (int)Theme.Px(24));
            Controls.Add(_title);

            _subtitle = new Label();
            _subtitle.Text = subtitle;
            _subtitle.ForeColor = Theme.TextSec;
            _subtitle.Font = Theme.F(9.5f, false);
            _subtitle.AutoSize = false;
            _subtitle.Bounds = new Rectangle((int)Theme.Px(24), (int)Theme.Px(58), (int)Theme.Px(352), (int)Theme.Px(40));
            Controls.Add(_subtitle);

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 350;
            _timer.Tick += (s, e) =>
            {
                _dots = (_dots + 1) % 4;
                _title.Text = title + new string('.', _dots);
            };
            _timer.Start();
        }

        public void SetMessage(string message)
        {
            try
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    if (!IsDisposed) _subtitle.Text = message;
                }));
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.FromArgb(0x66, 0xFF, 0x83, 0xBA), Theme.Px(1f)))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _timer.Stop();
            _timer.Dispose();
            base.OnFormClosed(e);
        }
    }
}
