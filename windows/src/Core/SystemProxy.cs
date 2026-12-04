using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Huayi.Core
{
    /// <summary>
    /// Windows 系统代理（WinINET）开关。
    /// 免费线路走代理模式：不建 TUN、不改路由，网络最坏情况只是“没加速”，不会断网。
    /// </summary>
    public static class SystemProxy
    {
        private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        private const string Applied = "127.0.0.1:";

        private static string BackupPath { get { return Path.Combine(Paths.DataDir, "proxy.backup"); } }

        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int option, IntPtr buffer, int length);

        private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
        private const int INTERNET_OPTION_REFRESH = 37;

        public static bool Enabled
        {
            get
            {
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(KeyPath))
                    {
                        if (key == null) return false;
                        object v = key.GetValue("ProxyEnable");
                        return v != null && Convert.ToInt32(v) == 1;
                    }
                }
                catch { return false; }
            }
        }

        public static string CurrentServer
        {
            get
            {
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(KeyPath))
                    {
                        return key == null ? null : Convert.ToString(key.GetValue("ProxyServer"));
                    }
                }
                catch { return null; }
            }
        }

        /// <summary>记录原始设置并把系统代理指向本机 mihomo。</summary>
        public static void Enable(int port)
        {
            try
            {
                string enabled, server, over;
                using (var key = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    enabled = key == null ? "0" : Convert.ToString(key.GetValue("ProxyEnable", 0));
                    server = key == null ? "" : Convert.ToString(key.GetValue("ProxyServer", ""));
                    over = key == null ? "" : Convert.ToString(key.GetValue("ProxyOverride", ""));
                }

                File.WriteAllText(BackupPath,
                    enabled + "\n" + server + "\n" + over + "\n" + Applied + port,
                    new UTF8Encoding(false));

                Apply(1, Applied + port, over);
                Log.Info("系统代理已指向 127.0.0.1:" + port);
            }
            catch (Exception ex)
            {
                Log.Error("设置系统代理失败", ex);
                throw new InvalidOperationException("设置系统代理失败：" + ex.Message);
            }
        }

        /// <summary>还原到开启前的状态。</summary>
        public static void Disable()
        {
            try
            {
                if (!File.Exists(BackupPath)) return;

                var lines = File.ReadAllLines(BackupPath);
                int enable = 0;
                string server = "";
                string over = "";
                string ours = Applied + "7890";
                if (lines.Length >= 1) int.TryParse(lines[0].Trim(), out enable);
                if (lines.Length >= 2) server = lines[1];
                if (lines.Length >= 3) over = lines[2];
                if (lines.Length >= 4) ours = lines[3].Trim();

                // 只有在系统代理仍然是我们设的那个时才还原，避免踩掉用户后来自己加的代理。
                string current = CurrentServer;
                bool stillOurs = current != null && current.Trim() == ours;

                if (stillOurs)
                {
                    Apply(enable, server, over);
                    Log.Info("系统代理已还原 enable=" + enable + " server=" + server);
                }
                else
                {
                    Log.Warn("系统代理已被其他程序改动，跳过还原 server=" + (current ?? "null"));
                }

                File.Delete(BackupPath);
            }
            catch (Exception ex)
            {
                Log.Error("还原系统代理失败", ex);
            }
        }

        /// <summary>上次异常退出留下的代理指向自己时，启动阶段先清掉，避免整个系统没网。</summary>
        public static void RestoreLeftover()
        {
            try
            {
                if (File.Exists(BackupPath))
                {
                    Disable();
                    return;
                }

                // 备份被清掉但代理还指着本机内核（进程被强杀的情况）：也要救回来。
                string current = CurrentServer;
                if (current != null && current.Trim().StartsWith(Applied, StringComparison.Ordinal))
                {
                    Apply(0, "", "");
                    Log.Warn("发现残留系统代理（无备份），已强制关闭 server=" + current);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("清理残留系统代理失败 :: " + ex.Message);
            }
        }

        private static void Apply(int enable, string server, string over)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                if (key == null) throw new InvalidOperationException("无法写入 Internet Settings");
                if (string.IsNullOrEmpty(server))
                {
                    key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                    try { key.DeleteValue("ProxyServer", false); } catch { }
                }
                else
                {
                    key.SetValue("ProxyServer", server, RegistryValueKind.String);
                    key.SetValue("ProxyEnable", enable, RegistryValueKind.DWord);
                    key.SetValue("ProxyOverride", string.IsNullOrEmpty(over) ? "<local>" : over, RegistryValueKind.String);
                }
            }
            InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
        }
    }
}
