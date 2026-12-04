using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace Huayi.Core
{
    public enum TunnelPhase
    {
        Down,
        Starting,
        Up,
        Stopping
    }

    public static class Tunnel
    {
        public const string Name = "Huayi";
        public static readonly string ServiceName = "WireGuardTunnel$" + Name;

        private static readonly string[] WireGuardCandidates =
        {
            @"C:\Program Files\WireGuard\wireguard.exe",
            @"C:\Program Files (x86)\WireGuard\wireguard.exe"
        };

        public static string WireGuardPath
        {
            get
            {
                foreach (var path in WireGuardCandidates)
                {
                    if (File.Exists(path)) return path;
                }
                return null;
            }
        }

        public static bool KernelInstalled
        {
            get { return WireGuardPath != null; }
        }

        public static bool IsElevated
        {
            get
            {
                try
                {
                    using (var identity = WindowsIdentity.GetCurrent())
                    {
                        var principal = new WindowsPrincipal(identity);
                        return principal.IsInRole(WindowsBuiltInRole.Administrator);
                    }
                }
                catch
                {
                    return false;
                }
            }
        }

        public static bool ServiceExists
        {
            get
            {
                try
                {
                    using (var controller = new ServiceController(ServiceName))
                    {
                        // 构造成功即说明服务已注册，状态由 ServiceRunning 单独判断
                        var ignored = controller.Status;
                        return true;
                    }
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
                catch
                {
                    return false;
                }
            }
        }

        public static bool ServiceRunning
        {
            get
            {
                try
                {
                    using (var controller = new ServiceController(ServiceName))
                    {
                        return controller.Status == ServiceControllerStatus.Running;
                    }
                }
                catch
                {
                    return false;
                }
            }
        }

        public static bool Install(string configText)
        {
            if (!KernelInstalled)
                throw new InvalidOperationException("未安装 WireGuard 内核");
            if (!IsElevated)
                throw new InvalidOperationException("建立隧道需要管理员权限");

            UninstallSilently();

            Directory.CreateDirectory(Paths.ProgramDataDir);
            File.WriteAllText(Paths.ConfPath, configText.Replace("\r\n", "\n"), new UTF8Encoding(false));

            var result = Run(WireGuardPath, "/installtunnelservice \"" + Paths.ConfPath + "\"", 20000);
            Log.Info("安装隧道 " + Paths.ConfPath + " exit=" + result.ExitCode + " " + result.Output.Trim());

            for (int i = 0; i < 40; i++)
            {
                if (ServiceRunning) return true;
                Thread.Sleep(100);
            }
            return ServiceRunning;
        }

        public static void Uninstall()
        {
            if (!KernelInstalled) return;
            var result = Run(WireGuardPath, "/uninstalltunnelservice " + Name, 20000);
            Log.Info("卸载隧道 exit=" + result.ExitCode + " " + result.Output.Trim());
            for (int i = 0; i < 30; i++)
            {
                if (!ServiceExists) return;
                Thread.Sleep(100);
            }
        }

        public static void UninstallSilently()
        {
            try
            {
                if (ServiceExists) Uninstall();
            }
            catch (Exception ex)
            {
                Log.Warn("清理旧隧道失败 :: " + ex.Message);
            }
        }

        public static bool Elevate()
        {
            try
            {
                var info = new ProcessStartInfo();
                info.FileName = Process.GetCurrentProcess().MainModule.FileName;
                info.UseShellExecute = true;
                info.Verb = "runas";
                Process.Start(info);
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("提权失败 :: " + ex.Message);
                return false;
            }
        }

        public class RunResult
        {
            public int ExitCode;
            public string Output;
        }

        public static RunResult Run(string fileName, string arguments, int timeoutMs)
        {
            var result = new RunResult();
            try
            {
                var info = new ProcessStartInfo(fileName, arguments);
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.RedirectStandardOutput = true;
                info.RedirectStandardError = true;
                using (var process = new Process())
                {
                    process.StartInfo = info;
                    process.Start();
                    var output = new StringBuilder();
                    output.Append(process.StandardOutput.ReadToEnd());
                    output.Append(process.StandardError.ReadToEnd());
                    if (!process.WaitForExit(timeoutMs))
                    {
                        try { process.Kill(); } catch { }
                        result.ExitCode = -1;
                        result.Output = output.ToString();
                        return result;
                    }
                    result.ExitCode = process.ExitCode;
                    result.Output = output.ToString();
                }
            }
            catch (Exception ex)
            {
                result.ExitCode = -2;
                result.Output = ex.Message;
            }
            return result;
        }

        public class AdapterStats
        {
            public bool Present;
            public long Received;
            public long Sent;
        }

        public static AdapterStats ReadStats()
        {
            var stats = new AdapterStats();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    bool match = string.Equals(nic.Name, Name, StringComparison.OrdinalIgnoreCase);
                    if (!match)
                    {
                        var description = nic.Description ?? "";
                        match = description.IndexOf("Wintun", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                    if (!match) continue;

                    var ip = nic.GetIPStatistics();
                    stats.Present = nic.OperationalStatus == OperationalStatus.Up;
                    stats.Received = ip.BytesReceived;
                    stats.Sent = ip.BytesSent;
                    return stats;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("读取网卡统计失败 :: " + ex.Message);
            }
            return stats;
        }

        public static string BuildConfigForMode(string config, bool smart, string templateName)
        {
            if (!smart) return config;

            var routes = SplitRoutes.Routes();
            var allowed = new StringBuilder();
            foreach (var route in routes)
            {
                allowed.Append(route).Append(", ");
            }
            allowed.Append("2000::/3, 1.1.1.1/32");

            var lines = config.Replace("\r\n", "\n").Split('\n');
            var output = new List<string>();
            bool inPeer = false;
            bool replaced = false;
            int peerIndex = -1;

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    inPeer = trimmed.Equals("[Peer]", StringComparison.OrdinalIgnoreCase);
                    if (inPeer && peerIndex < 0) peerIndex = output.Count;
                }
                if (inPeer && trimmed.StartsWith("AllowedIPs", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("="))
                {
                    output.Add("AllowedIPs = " + allowed);
                    replaced = true;
                    continue;
                }
                if (trimmed.StartsWith("DNS", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("="))
                {
                    output.Add("DNS = 223.5.5.5");
                    continue;
                }
                output.Add(lines[i]);
            }

            if (!replaced && peerIndex >= 0)
            {
                output.Insert(peerIndex + 1, "AllowedIPs = " + allowed);
            }
            else if (!replaced)
            {
                throw new InvalidOperationException("配置缺少 [Peer] 段，无法应用智能分流");
            }

            Log.Info("智能分流 " + templateName + " routes=" + routes.Length + " chars=" + allowed.Length);
            return string.Join("\n", output.ToArray());
        }
    }

    public static class SplitRoutes
    {
        private static string[] _cached;

        public static string[] Routes()
        {
            if (_cached != null) return _cached;

            var list = new List<string>();
            try
            {
                var assembly = typeof(SplitRoutes).Assembly;
                using (var stream = assembly.GetManifestResourceStream("ForeignIpv4.txt"))
                {
                    if (stream != null)
                    {
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            while (!reader.EndOfStream)
                            {
                                string line = reader.ReadLine();
                                if (line == null) break;
                                line = line.Trim();
                                if (line.Length == 0 || line.StartsWith("#")) continue;
                                list.Add(line);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("读取分流表失败 :: " + ex.Message);
            }

            if (list.Count == 0)
            {
                // 兜底：至少保证常见海外地址走隧道，绝不静默变成全局代理。
                list.AddRange(new[]
                {
                    "1.0.0.0/8", "8.0.0.0/7", "11.0.0.0/8", "12.0.0.0/6",
                    "16.0.0.0/4", "32.0.0.0/3", "64.0.0.0/3", "128.0.0.0/2",
                    "192.0.0.0/9", "192.128.0.0/11", "192.160.0.0/13", "192.169.0.0/16",
                    "192.170.0.0/15", "192.172.0.0/14", "192.176.0.0/12", "192.192.0.0/10",
                    "193.0.0.0/8", "194.0.0.0/7", "196.0.0.0/6", "200.0.0.0/5",
                    "208.0.0.0/4"
                });
                Log.Warn("分流表为空，使用兜底网段");
            }

            _cached = list.ToArray();
            return _cached;
        }
    }

    public static class Kernel
    {
        public const string IndexUrl = "https://download.wireguard.com/windows-client/";
        public const string FallbackMsiUrl = "https://download.wireguard.com/windows-client/wireguard-amd64-1.1.1.msi";

        /// <summary>
        /// 直接装官方 MSI。官方那个 86 KB 的 wireguard-installer.exe 是自解压引导器，
        /// 静默参数 /S 不生效（会静默退出但不安装），所以这里自己解析目录、下 MSI、走 msiexec。
        /// </summary>
        public static bool TryInstall(Action<string> progress)
        {
            if (Tunnel.KernelInstalled) return true;
            if (!Tunnel.IsElevated) throw new InvalidOperationException("安装内核需要管理员权限");

            string target = Path.Combine(Path.GetTempPath(), "wireguard-amd64.msi");
            if (progress != null) progress("正在下载 WireGuard 内核（约 3 MB）…");
            Download(ResolveMsiUrl(), target);

            if (progress != null) progress("正在安装 WireGuard 内核…");
            string msiexec = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe");
            var info = new ProcessStartInfo(msiexec, "/i \"" + target + "\" /qn /norestart");
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            using (var process = Process.Start(info))
            {
                if (process != null) process.WaitForExit(300000);
            }

            for (int i = 0; i < 120; i++)
            {
                if (Tunnel.KernelInstalled) return true;
                Thread.Sleep(500);
            }
            return Tunnel.KernelInstalled;
        }

        /// <summary>从官方目录页取最新的 amd64 MSI，取不到就退回已知版本。</summary>
        public static string ResolveMsiUrl()
        {
            try
            {
                string html = NetText.Get(IndexUrl, 15000);
                var match = System.Text.RegularExpressions.Regex.Match(html, @"wireguard-amd64-[0-9][0-9.]*\.msi");
                if (match.Success) return IndexUrl + match.Value;
            }
            catch (Exception ex)
            {
                Log.Warn("解析 WireGuard 目录失败 :: " + ex.Message);
            }
            return FallbackMsiUrl;
        }

        private static void Download(string url, string target)
        {
            Exception first = null;
            try
            {
                DownloadWith(url, target, null);
                return;
            }
            catch (Exception ex)
            {
                first = ex;
            }

            // 直连失败时退回系统代理再试一次（部分网络只能走代理出网）
            try
            {
                DownloadWith(url, target, System.Net.WebRequest.DefaultWebProxy);
            }
            catch
            {
                throw first;
            }
        }

        private static void DownloadWith(string url, string target, System.Net.IWebProxy proxy)
        {
            using (var client = new System.Net.WebClient())
            {
                client.Proxy = proxy;
                client.Headers.Add("User-Agent", "HuayiAccelerator/1.0 (Windows)");
                client.DownloadFile(url, target);
            }
        }
    }
}
