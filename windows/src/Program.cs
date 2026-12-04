using System;
using System.Drawing;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using Huayi.Core;
using Huayi.Ui;

namespace Huayi
{
    internal static class Program
    {
        public const string Version = "2.3.0";
        private static Mutex _mutex;
        public static Icon AppIcon;

        [STAThread]
        private static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 16;
            ServicePointManager.Expect100Continue = false;

            if (args.Length > 0 && (args[0] == "--version" || args[0] == "-v"))
            {
                MessageBox.Show("花意加速器 Windows v" + Version, "花意加速器",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool created;
            _mutex = new Mutex(true, "HuayiAccelerator.SingleInstance", out created);
            if (!created)
            {
                MessageBox.Show("花意加速器已经在运行了，请在系统托盘查看。", "花意加速器",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Application.ThreadException += (s, e) =>
            {
                Log.Error("UI 线程异常", e.Exception);
                MessageBox.Show("出现了一个异常：\r\n" + e.Exception.Message + "\r\n\r\n详细信息已写入日志。",
                    "花意加速器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var ex = e.ExceptionObject as Exception;
                if (ex != null) Log.Error("未处理异常", ex);
                try { SystemProxy.Disable(); } catch { }
            };
            // 进程退出兜底：无论正常关闭、崩溃还是被注销，都把系统代理还原，绝不留给用户一个死代理。
            AppDomain.CurrentDomain.ProcessExit += (s, e) =>
            {
                try { SystemProxy.Disable(); } catch { }
            };

            Log.Info("===== 花意加速器 Windows v" + Version + " 启动 =====");
            Log.Info("管理员=" + Tunnel.IsElevated + " ; 内核=" + Tunnel.KernelInstalled + " ; 目录=" + Paths.DataDir);

            var controller = new AppController();
            using (var form = new MainForm(controller))
            {
                controller.NavigateRequested += page => form.ShowPage(page);
                Application.Run(form);
            }

            Log.Info("===== 退出 =====");
            GC.KeepAlive(_mutex);
        }
    }
}
