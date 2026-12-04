using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading;

namespace Huayi.Core
{
    /// <summary>
    /// mihomo 内核的下载、启动与 API 封装。
    /// WARP 的 WireGuard 入口在国内被整段阻断（2026-12-04 实测五个入口全部 0 字节回包），
    /// 所以连接层换成 mihomo：订阅节点 + TUN，国内网络可用。
    /// </summary>
    public static class Engine
    {
        public const int ApiPort = 9097;
        public const int MixPort = 7890;
        public const string GroupName = "节点选择";
        public const string AutoGroupName = "自动选择";

        /// <summary>免费线路：WARP over MASQUE（TCP 443），不需要订阅。</summary>
        public const string WarpProxyName = "WARP 免费线路";
        public const int WarpSocksPort = 18086;

        /// <summary>实测可用的 MASQUE 入口（2026-12-04 逐个体检：198.2 / 199.2 通，198.3/198.4/199.3/200.2/204.2 全超时）。
        /// 每个入口跑一个独立 usque 实例、独立本地端口，在节点页就是一条独立线路，可单选也可交给「自动选择」测速。</summary>
        public static readonly string[] WarpEntryIps = { "162.159.198.2", "162.159.199.2" };

        public static string WarpEntryName(int index)
        {
            return WarpProxyName + " · 入口 " + (index + 1).ToString("00");
        }

        public static int WarpEntryPort(int index)
        {
            return WarpSocksPort + index;
        }

        public enum Backend
        {
            Warp,
            Subscription
        }

        public static Backend CurrentBackend { get; private set; }

        public static string Dir
        {
            get
            {
                var dir = Path.Combine(Paths.DataDir, "mihomo");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string CorePath { get { return Path.Combine(Dir, "mihomo.exe"); } }
        public static string WintunPath { get { return Path.Combine(Dir, "wintun.dll"); } }
        public static string ConfigPath { get { return Path.Combine(Dir, "config.yaml"); } }
        public static string SubPath { get { return Path.Combine(Dir, "sub.yaml"); } }
        public static string GeoPath { get { return Path.Combine(Dir, "geoip.metadb"); } }
        public static string CoreLogPath { get { return Path.Combine(Dir, "core.log"); } }
        public static string MetaPath { get { return Path.Combine(Dir, "engine.txt"); } }

        public static string WarpDir
        {
            get
            {
                var dir = Path.Combine(Paths.DataDir, "usque");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string UsquePath { get { return Path.Combine(WarpDir, "usque.exe"); } }
        public static string UsqueConfigPath { get { return Path.Combine(WarpDir, "config.json"); } }
        public static string UsqueLogPath { get { return Path.Combine(WarpDir, "usque.log"); } }
        public static bool WarpInstalled { get { return File.Exists(UsquePath); } }

        public static bool Installed { get { return File.Exists(CorePath) && File.Exists(WintunPath); } }
        public static bool IsElevated { get { return Tunnel.IsElevated; } }

        private static readonly object Gate = new object();
        private static Process _process;

        public static bool Running
        {
            get
            {
                lock (Gate)
                {
                    try { return _process != null && !_process.HasExited; }
                    catch { return false; }
                }
            }
        }

        // ---------------- 订阅 ----------------

        public static string SubscriptionUrl { get; private set; }
        public static bool SubscriptionFromFile { get; private set; }
        public static int NodeCount { get; private set; }

        public static bool HasSubscription
        {
            get { return !string.IsNullOrEmpty(SubscriptionUrl) && File.Exists(SubPath); }
        }

        public static void LoadMeta()
        {
            try
            {
                CurrentBackend = File.Exists(SubPath) ? Backend.Subscription : Backend.Warp;
                if (!File.Exists(MetaPath)) return;
                var lines = File.ReadAllLines(MetaPath);
                if (lines.Length >= 1)
                {
                    string head = lines[0].Trim();
                    CurrentBackend = head == "warp" ? Backend.Warp : Backend.Subscription;
                    SubscriptionFromFile = head == "file";
                }
                if (lines.Length >= 2)
                {
                    SubscriptionUrl = lines[1].Trim();
                }
                if (File.Exists(SubPath))
                {
                    string block = ExtractProxies(File.ReadAllText(SubPath));
                    NodeCount = block == null ? 0 : CountNodes(block);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("读取引擎配置失败 :: " + ex.Message);
            }
        }

        /// <summary>切到免费线路（不需要订阅）。</summary>
        public static void UseWarp()
        {
            CurrentBackend = Backend.Warp;
            SaveMeta();
            Log.Info("线路来源切换为 WARP 免费线路");
        }

        public static void UseSubscription()
        {
            CurrentBackend = Backend.Subscription;
            SaveMeta();
        }

        private static void SaveMeta()
        {
            try
            {
                string head = CurrentBackend == Backend.Warp
                    ? "warp"
                    : (SubscriptionFromFile ? "file" : "url");
                File.WriteAllText(MetaPath,
                    head + Environment.NewLine + (SubscriptionUrl ?? "") + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Warn("保存引擎配置失败 :: " + ex.Message);
            }
        }

        /// <summary>当前有没有可用的节点来源。</summary>
        public static bool HasSource
        {
            get { return CurrentBackend == Backend.Warp ? WarpInstalled : HasSubscription; }
        }

        /// <summary>
        /// 导入订阅：http(s) 链接会先抓下来存成 sub.yaml，粘贴的 YAML 直接落盘。
        /// 只接受 Clash 格式（含 proxies:），其他格式会明确报错而不是静默空列表。
        /// </summary>
        public static int ImportSubscription(string textOrUrl)
        {
            if (string.IsNullOrEmpty(textOrUrl)) throw new InvalidOperationException("订阅内容为空");
            string raw = textOrUrl.Trim();

            bool isUrl = raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                         raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

            string yaml;
            if (isUrl)
            {
                yaml = NetText.Get(raw, 30000);
            }
            else
            {
                yaml = raw;
            }

            if (yaml == null || yaml.IndexOf("proxies:", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("订阅不是 Clash 格式（缺少 proxies 段）");

            Directory.CreateDirectory(Dir);
            File.WriteAllText(SubPath, yaml, new UTF8Encoding(false));

            SubscriptionUrl = raw;
            SubscriptionFromFile = !isUrl;
            string block = ExtractProxies(yaml);
            if (block == null) throw new InvalidOperationException("订阅里没有可解析的 proxies 段");
            NodeCount = CountNodes(block);
            CurrentBackend = Backend.Subscription;
            SaveMeta();

            Log.Info("导入订阅 节点数=" + NodeCount + " 来源=" + (isUrl ? "链接" : "粘贴"));
            return NodeCount;
        }

        /// <summary>
        /// 只取订阅的 proxies 段原文：节点定义原样搬运，避免自己写 YAML 解析器把
        /// 引号、emoji、转义这些东西弄坏。
        /// </summary>
        private static string ExtractProxies(string yaml)
        {
            if (string.IsNullOrEmpty(yaml)) return null;
            var lines = yaml.Replace("\r\n", "\n").Split('\n');

            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].TrimEnd();
                if (trimmed == "proxies:" || trimmed.StartsWith("proxies: ", StringComparison.Ordinal))
                {
                    start = i;
                    break;
                }
            }
            if (start < 0) return null;

            var sb = new StringBuilder();
            var first = lines[start];
            string inline = first.Substring(first.IndexOf(':') + 1).Trim();
            if (inline.Length > 0 && inline != "[]") sb.AppendLine(inline);

            for (int i = start + 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Trim().Length == 0) { sb.AppendLine(); continue; }
                char c = line[0];
                // 顶格开始 = 换到下一个顶级键，proxies 段结束
                if (c != ' ' && c != '\t' && c != '-') break;
                sb.AppendLine(line);
            }

            string text = sb.ToString().TrimEnd();
            return text.Length == 0 ? null : text;
        }

        private static int CountNodes(string proxyBlock)
        {
            int count = 0;
            foreach (var line in proxyBlock.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.TrimStart().StartsWith("- name:", StringComparison.OrdinalIgnoreCase)) count++;
            }
            return count;
        }

        public static void ClearSubscription()
        {
            try { if (File.Exists(SubPath)) File.Delete(SubPath); } catch { }
            SubscriptionUrl = null;
            NodeCount = 0;
            SaveMeta();
        }

        // ---------------- 安装 ----------------

        /// <summary>清掉上次异常退出留下的内核进程（只认我们自己目录里的那一份）。</summary>
        public static void KillOrphans()
        {
            KillOrphanByPath("mihomo", CorePath);
            KillOrphanByPath("usque", UsquePath);
        }

        private static void KillOrphanByPath(string name, string expected)
        {
            try
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    try
                    {
                        string path = process.MainModule == null ? null : process.MainModule.FileName;
                        if (!string.Equals(path, expected, StringComparison.OrdinalIgnoreCase)) continue;
                        process.Kill();
                        process.WaitForExit(3000);
                        Log.Info("清理残留进程 " + name + " pid=" + process.Id);
                    }
                    catch { }
                    finally { try { process.Dispose(); } catch { } }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("清理残留进程失败 :: " + ex.Message);
            }
        }

        private static readonly string[] MirrorPrefixes =
        {
            "",
            "https://ghfast.top/",
            "https://gh-proxy.com/"
        };

        public static bool TryInstall(Action<string> progress)
        {
            if (Installed) return true;
            if (!IsElevated) throw new InvalidOperationException("安装内核需要管理员权限");

            Directory.CreateDirectory(Dir);
            string zip = Path.Combine(Path.GetTempPath(), "mihomo.zip");
            string wz = Path.Combine(Path.GetTempPath(), "wintun.zip");

            if (progress != null) progress("正在下载 mihomo 内核（约 21 MB）…");
            DownloadFromMirrors(
                "https://github.com/MetaCubeX/mihomo/releases/download/v1.19.34/mihomo-windows-amd64-v1.19.34.zip",
                zip);

            if (progress != null) progress("正在解压内核…");
            ExtractSingle(zip, ".exe", CorePath);

            if (!File.Exists(WintunPath))
            {
                if (progress != null) progress("正在下载 TUN 驱动（wintun）…");
                DownloadFromMirrors("https://www.wintun.net/builds/wintun-0.14.1.zip", wz);
                ExtractSingle(wz, "wintun.dll", WintunPath, "amd64");
            }

            if (progress != null) progress("正在准备分流规则库…");
            TryInstallGeo();

            try { File.Delete(zip); } catch { }
            try { File.Delete(wz); } catch { }

            Log.Info("mihomo 安装完成 core=" + Installed);
            return Installed;
        }

        private static void TryInstallGeo()
        {
            if (File.Exists(GeoPath)) return;
            try
            {
                DownloadFromMirrors(
                    "https://github.com/MetaCubeX/meta-rules-dat/releases/download/latest/geoip.metadb",
                    GeoPath);
                if (new FileInfo(GeoPath).Length < 1024 * 1024)
                {
                    File.Delete(GeoPath);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("规则库下载失败（智能分流将退化为全局）:: " + ex.Message);
                try { if (File.Exists(GeoPath)) File.Delete(GeoPath); } catch { }
            }
        }

        private static void DownloadFromMirrors(string url, string target)
        {
            Exception last = null;
            foreach (var prefix in MirrorPrefixes)
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        Download(prefix + url, target);
                        var info = new FileInfo(target);
                        if (info.Exists && info.Length > 100 * 1024) return;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        Log.Warn("下载失败 " + prefix + " :: " + ex.Message);
                    }
                }
            }
            throw new InvalidOperationException("内核下载失败：" + (last == null ? "未知错误" : last.Message), last);
        }

        private static void Download(string url, string target)
        {
            using (var client = new WebClient())
            {
                client.Proxy = null;
                client.Headers.Add("User-Agent", "HuayiAccelerator/1.0 (Windows)");
                client.DownloadFile(url, target);
            }
        }

        private static void ExtractSingle(string zipPath, string match, string target, string preferFolder = null)
        {
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry best = null;
                foreach (var entry in archive.Entries)
                {
                    if (entry.FullName.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (preferFolder != null &&
                        entry.FullName.IndexOf(preferFolder, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    best = entry;
                }
                if (best == null) throw new InvalidOperationException("压缩包里找不到 " + match);
                if (File.Exists(target)) File.Delete(target);
                best.ExtractToFile(target);
            }
        }

        // ---------------- 免费线路（WARP over MASQUE） ----------------

        private static readonly List<Process> _usque = new List<Process>();
        private static Thread _watchdog;
        private static volatile bool _watchdogStop;

        public static bool WarpRunning
        {
            get
            {
                lock (Gate)
                {
                    foreach (var p in _usque)
                    {
                        try { if (p != null && !p.HasExited) return true; } catch { }
                    }
                    return false;
                }
            }
        }

        /// <summary>
        /// 下载 usque（单文件 MASQUE 客户端）。WARP 的 WireGuard UDP 入口被墙，
        /// 但同一套 WARP 体系还能走 TCP 443 上的 MASQUE，这条路在国内是通的。
        /// </summary>
        public static bool TryInstallWarp(Action<string> progress)
        {
            if (WarpInstalled) return true;
            if (!IsElevated) throw new InvalidOperationException("安装免费线路需要管理员权限");

            if (progress != null) progress("正在下载免费线路组件（约 13 MB）…");
            string zip = Path.Combine(Path.GetTempPath(), "usque.zip");
            DownloadFromMirrors(
                "https://github.com/Diniboy1123/usque/releases/download/v4.2.1/usque_4.2.1_windows_amd64.zip",
                zip);

            if (progress != null) progress("正在解压…");
            ExtractSingle(zip, "usque.exe", UsquePath);
            try { File.Delete(zip); } catch { }

            Log.Info("usque 安装完成 installed=" + WarpInstalled);
            return WarpInstalled;
        }

        /// <summary>首次使用前注册一个 WARP 免费设备（写 config.json）。</summary>
        public static void EnsureWarpAccount(Action<string> progress)
        {
            if (File.Exists(UsqueConfigPath)) return;
            if (!WarpInstalled) throw new InvalidOperationException("未安装免费线路组件");

            if (progress != null) progress("正在注册 WARP 免费账号…");
            var psi = new ProcessStartInfo(UsquePath, "register --accept-tos -c \"" + UsqueConfigPath + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = WarpDir;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            ClearProxyEnv(psi);

            string output;
            using (var p = Process.Start(psi))
            {
                output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                if (!p.WaitForExit(60000))
                {
                    try { p.Kill(); } catch { }
                    throw new InvalidOperationException("WARP 账号注册超时");
                }
            }
            AppendUsqueLog(output);

            if (!File.Exists(UsqueConfigPath))
                throw new InvalidOperationException("WARP 账号注册失败" + (string.IsNullOrEmpty(output) ? "" : "：" + Tail(output, 120)));
            Log.Info("WARP 免费账号已注册");
        }

        private static void StartWarp()
        {
            if (!WarpInstalled) throw new InvalidOperationException("未安装免费线路组件");
            EnsureWarpAccount(null);
            StopWarp();

            int ready = 0;
            for (int i = 0; i < WarpEntryIps.Length; i++)
            {
                try
                {
                    SpawnUsque(i);
                    if (!WaitPort(WarpEntryPort(i), 20000))
                    {
                        Log.Warn("入口未就绪 " + WarpEntryIps[i]);
                        continue;
                    }
                    // 常驻锚点：usque 空闲即拆隧道，没有锚点的话每次浏览都要重新握手、并发全超时。
                    WarpAnchor.Start(WarpEntryPort(i));
                    ready++;
                }
                catch (Exception ex)
                {
                    Log.Warn("入口启动失败 " + WarpEntryIps[i] + " :: " + ex.Message);
                }
            }

            if (ready == 0)
            {
                StopWarp();
                throw new InvalidOperationException("免费线路启动失败（没有可用入口）");
            }

            StartWatchdog();
            Log.Info("usque 已启动 " + ready + "/" + WarpEntryIps.Length + " 个入口");
        }

        /// <summary>每个入口一份 usque 配置（只改 endpoint_v4）＋ 一个独立进程。</summary>
        private static void SpawnUsque(int index)
        {
            string endpoint = WarpEntryIps[index];
            string config = Path.Combine(WarpDir, "config-" + index + ".json");
            try
            {
                string text = File.ReadAllText(UsqueConfigPath);
                text = System.Text.RegularExpressions.Regex.Replace(
                    text, "\"endpoint_v4\"\\s*:\\s*\"[^\"]*\"", "\"endpoint_v4\": \"" + endpoint + "\"");
                File.WriteAllText(config, text, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("写入口配置失败（" + endpoint + "）：" + ex.Message);
            }

            var psi = new ProcessStartInfo(UsquePath,
                "socks --always-reconnect -k 15s -p " + WarpEntryPort(index) + " -c \"" + config + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = WarpDir;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            ClearProxyEnv(psi);

            var process = new Process();
            process.StartInfo = psi;
            process.OutputDataReceived += (s, e) => AppendUsqueLog(e.Data);
            process.ErrorDataReceived += (s, e) => AppendUsqueLog(e.Data);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            lock (Gate)
            {
                while (_usque.Count <= index) _usque.Add(null);
                _usque[index] = process;
            }
        }

        // ---------------- 隧道看门狗 ----------------
        // 实测 WARP 的 MASQUE 会话会“静默失活”：usque 进程还在、端口还在，但隧道已经不通，
        // 心跳 20 秒才发一次，用户会白等 40 秒。这里 10 秒打一次真实穿透，连续 2 次不通就重启 usque。

        private static void StartWatchdog()
        {
            StopWatchdog();
            _watchdogStop = false;
            _watchdog = new Thread(WatchdogLoop);
            _watchdog.IsBackground = true;
            _watchdog.Name = "warp-watchdog";
            _watchdog.Start();
        }

        private static void StopWatchdog()
        {
            _watchdogStop = true;
            var thread = _watchdog;
            _watchdog = null;
            if (thread == null) return;
            try { thread.Join(1500); } catch { }
        }

        private static void WatchdogLoop()
        {
            int[] failures = new int[WarpEntryIps.Length];
            while (!_watchdogStop)
            {
                for (int i = 0; i < 10 && !_watchdogStop; i++) Thread.Sleep(1000);
                if (_watchdogStop) break;

                for (int index = 0; index < WarpEntryIps.Length; index++)
                {
                    if (_watchdogStop) break;
                    if (!EntryRunning(index)) continue;

                    if (SocksTunnelAlive(WarpEntryPort(index), 4000))
                    {
                        failures[index] = 0;
                        continue;
                    }

                    failures[index]++;
                    Log.Warn("入口探活失败 " + WarpEntryIps[index] + " " + failures[index] + "/3");
                    if (failures[index] < 3) continue;

                    failures[index] = 0;
                    try { RestartUsque(index); }
                    catch (Exception ex) { Log.Warn("重启入口失败 " + WarpEntryIps[index] + " :: " + ex.Message); }
                }
            }
        }

        private static bool EntryRunning(int index)
        {
            lock (Gate)
            {
                if (index >= _usque.Count) return false;
                var p = _usque[index];
                try { return p != null && !p.HasExited; }
                catch { return false; }
            }
        }

        /// <summary>真正穿一次 SOCKS5（CONNECT + HTTP 请求），能拿到响应才算隧道活着。</summary>
        private static bool SocksTunnelAlive(int port, int timeoutMs)
        {
            try
            {
                using (var tcp = new System.Net.Sockets.TcpClient())
                {
                    var connect = tcp.ConnectAsync("127.0.0.1", port);
                    if (!connect.Wait(timeoutMs) || !tcp.Connected) return false;

                    tcp.ReceiveTimeout = timeoutMs;
                    tcp.SendTimeout = timeoutMs;
                    var stream = tcp.GetStream();

                    stream.Write(new byte[] { 5, 1, 0 }, 0, 3);
                    var greet = new byte[2];
                    if (stream.Read(greet, 0, 2) != 2 || greet[0] != 5) return false;

                    byte[] host = Encoding.ASCII.GetBytes("cp.cloudflare.com");
                    var req = new byte[5 + host.Length + 2];
                    req[0] = 5; req[1] = 1; req[2] = 0; req[3] = 3; req[4] = (byte)host.Length;
                    Buffer.BlockCopy(host, 0, req, 5, host.Length);
                    req[5 + host.Length] = 0;
                    req[6 + host.Length] = 80;
                    stream.Write(req, 0, req.Length);

                    var head = new byte[4];
                    if (stream.Read(head, 0, 4) != 4 || head[0] != 5 || head[1] != 0) return false;
                    int skip = head[3] == 1 ? 4 : head[3] == 4 ? 16 : 1;
                    var rest = new byte[Math.Max(skip, 1)];
                    stream.Read(rest, 0, rest.Length);
                    if (head[3] == 3) stream.Read(new byte[rest[0]], 0, rest[0]);
                    stream.Read(new byte[2], 0, 2);

                    // CONNECT 成功（reply=0）就认为隧道活着：别再额外发 HTTP，
                    // 否则 WARP 对 80 端口时好时坏会被误判成“隧道死了”，触发无谓重启。
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>就地重启某个入口的 usque（不经过 StopWarp，避免看门狗线程 join 自己）。</summary>
        private static void RestartUsque(int index)
        {
            Log.Warn("入口隧道失活，正在重启 " + WarpEntryIps[index] + " …");
            Process process = null;
            lock (Gate)
            {
                if (index < _usque.Count)
                {
                    process = _usque[index];
                    _usque[index] = null;
                }
            }
            try
            {
                if (process != null && !process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(4000);
                }
            }
            catch { }

            SpawnUsque(index);
            if (!WaitPort(WarpEntryPort(index), 20000))
            {
                Log.Warn("入口重启后端口未就绪 " + WarpEntryIps[index]);
                return;
            }
            WarpAnchor.Start(WarpEntryPort(index));
            Log.Info("入口已重启 " + WarpEntryIps[index] + " port=" + WarpEntryPort(index));
        }

        public static void StopWarp()
        {
            try { StopWatchdog(); } catch { }
            List<Process> processes;
            lock (Gate)
            {
                processes = new List<Process>(_usque);
                _usque.Clear();
            }
            foreach (var process in processes)
            {
                try
                {
                    if (process != null && !process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit(6000);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("停止免费线路失败 :: " + ex.Message);
                }
            }
            try { WarpAnchor.StopAll(); } catch { }
            if (processes.Count > 0) Log.Info("usque 已停止（" + processes.Count + " 个入口）");
        }

        private static bool WaitPort(int port, int timeoutMs)
        {
            var deadline = DateTime.Now.AddMilliseconds(timeoutMs);
            while (DateTime.Now < deadline)
            {
                try
                {
                    using (var client = new System.Net.Sockets.TcpClient())
                    {
                        var task = client.ConnectAsync("127.0.0.1", port);
                        if (task.Wait(500) && client.Connected) return true;
                    }
                }
                catch { }
                Thread.Sleep(300);
            }
            return false;
        }

        private static void ClearProxyEnv(ProcessStartInfo psi)
        {
            try { psi.EnvironmentVariables.Remove("HTTP_PROXY"); } catch { }
            try { psi.EnvironmentVariables.Remove("HTTPS_PROXY"); } catch { }
            try { psi.EnvironmentVariables.Remove("ALL_PROXY"); } catch { }
            try { psi.EnvironmentVariables.Remove("http_proxy"); } catch { }
            try { psi.EnvironmentVariables.Remove("https_proxy"); } catch { }
        }

        private static void AppendUsqueLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            try
            {
                var info = new FileInfo(UsqueLogPath);
                if (info.Exists && info.Length > 256 * 1024) File.WriteAllText(UsqueLogPath, "");
                File.AppendAllText(UsqueLogPath,
                    DateTime.Now.ToString("HH:mm:ss") + "  " + line + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private static string Tail(string text, int max)
        {
            text = (text ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
            return text.Length <= max ? text : text.Substring(text.Length - max);
        }

        // ---------------- 配置 ----------------

        /// <summary>
        /// 生成 mihomo 配置。订阅统一按本地文件 provider 引用，
        /// 节点名不写进配置，避免中文/特殊字符把 YAML 弄坏。
        /// </summary>
        public static void WriteConfig(bool tun, bool global, string selected)
        {
            var sb = new StringBuilder();
            sb.AppendLine("mixed-port: " + MixPort);
            sb.AppendLine("allow-lan: false");
            // 永远 rule 模式：mihomo 的 global 模式会无视 rules、把全部流量交给 GLOBAL 组，
            // 实测直接连出去（warp=off、dial i/o timeout），是「连上反而断网」的根源。
            // 「全局连接」用配置文件里的 MATCH,节点选择 表达。
            sb.AppendLine("mode: rule");
            sb.AppendLine("log-level: warning");
            sb.AppendLine("ipv6: false");
            sb.AppendLine("external-controller: 127.0.0.1:" + ApiPort);
            sb.AppendLine("secret: \"" + Secret() + "\"");
            sb.AppendLine("unified-delay: true");
            sb.AppendLine("tcp-concurrent: true");
            sb.AppendLine("find-process-mode: off");
            sb.AppendLine("profile:");
            sb.AppendLine("  store-selected: true");
            sb.AppendLine("  store-fake-ip: false");
            sb.AppendLine();
            sb.AppendLine("tun:");
            sb.AppendLine("  enable: " + (tun ? "true" : "false"));
            sb.AppendLine("  stack: mixed");
            sb.AppendLine("  device: Huayi");
            sb.AppendLine("  auto-route: true");
            sb.AppendLine("  auto-detect-interface: true");
            sb.AppendLine("  strict-route: false");
            sb.AppendLine("  dns-hijack:");
            sb.AppendLine("    - any:53");
            sb.AppendLine();
            sb.AppendLine("dns:");
            sb.AppendLine("  enable: true");
            sb.AppendLine("  ipv6: false");
            sb.AppendLine("  listen: 127.0.0.1:1053");
            sb.AppendLine("  enhanced-mode: fake-ip");
            sb.AppendLine("  fake-ip-range: 198.18.0.1/16");
            sb.AppendLine("  default-nameserver:");
            sb.AppendLine("    - 223.5.5.5");
            sb.AppendLine("    - 119.29.29.29");
            sb.AppendLine("  nameserver:");
            sb.AppendLine("    - 223.5.5.5");
            sb.AppendLine("    - 119.29.29.29");
            sb.AppendLine("  fallback:");
            sb.AppendLine("    - https://1.1.1.1/dns-query");
            sb.AppendLine("    - https://dns.alidns.com/dns-query");
            sb.AppendLine();
            sb.AppendLine("proxy-groups:");
            sb.AppendLine("  - name: " + GroupName);
            sb.AppendLine("    type: select");
            if (CurrentBackend == Backend.Warp)
            {
                sb.AppendLine("    proxies:");
                for (int i = 0; i < WarpEntryIps.Length; i++)
                    sb.AppendLine("      - \"" + WarpEntryName(i) + "\"");
            }
            else
            {
                sb.AppendLine("    include-all: true");
            }
            sb.AppendLine("  - name: " + AutoGroupName);
            sb.AppendLine("    type: url-test");
            if (CurrentBackend == Backend.Warp)
            {
                sb.AppendLine("    proxies:");
                for (int i = 0; i < WarpEntryIps.Length; i++)
                    sb.AppendLine("      - \"" + WarpEntryName(i) + "\"");
                sb.AppendLine("    url: http://cp.cloudflare.com/generate_204");
            }
            else
            {
                sb.AppendLine("    include-all: true");
                sb.AppendLine("    url: http://www.gstatic.com/generate_204");
            }
            sb.AppendLine("    interval: 300");
            sb.AppendLine();

            if (CurrentBackend == Backend.Warp)
            {
                // 免费线路：每个入口一条本地 socks5（各自一个 usque 进程），在界面上就是一条独立线路。
                sb.AppendLine("proxies:");
                for (int i = 0; i < WarpEntryIps.Length; i++)
                {
                    sb.AppendLine("  - name: \"" + WarpEntryName(i) + "\"");
                    sb.AppendLine("    type: socks5");
                    sb.AppendLine("    server: 127.0.0.1");
                    sb.AppendLine("    port: " + WarpEntryPort(i));
                    sb.AppendLine("    udp: false");
                }
                sb.AppendLine();
            }
            else
            {
                string proxies = null;
                try
                {
                    if (File.Exists(SubPath)) proxies = ExtractProxies(File.ReadAllText(SubPath));
                }
                catch (Exception ex)
                {
                    Log.Warn("读取订阅失败 :: " + ex.Message);
                }
                if (string.IsNullOrEmpty(proxies))
                    throw new InvalidOperationException("订阅里没有可用节点，请重新导入");

                sb.AppendLine("proxies:");
                sb.AppendLine(proxies);
                sb.AppendLine();
            }
            sb.AppendLine("rules:");
            // 内网/回环永远直连：TUN 一开，局域网设备（10.x / 192.168.x）也会被吸进隧道。
            sb.AppendLine("  - IP-CIDR,10.0.0.0/8,DIRECT,no-resolve");
            sb.AppendLine("  - IP-CIDR,172.16.0.0/12,DIRECT,no-resolve");
            sb.AppendLine("  - IP-CIDR,192.168.0.0/16,DIRECT,no-resolve");
            sb.AppendLine("  - IP-CIDR,127.0.0.0/8,DIRECT,no-resolve");
            sb.AppendLine("  - IP-CIDR,100.64.0.0/10,DIRECT,no-resolve");
            if (CurrentBackend == Backend.Warp)
            {
                // usque 自己要连 MASQUE 入口，而入口是公网 IP。TUN 一开，这条连接也会被
                // 抓回 mihomo → socks5 → usque，绕成死循环（实测表现为延迟 -1、trace 超时）。
                // 所以入口 IP 必须先直连。
                foreach (var ip in WarpEndpoints())
                {
                    string cidr = ip.IndexOf(':') >= 0
                        ? "IP-CIDR6," + ip + "/128"
                        : "IP-CIDR," + ip + "/32";
                    sb.AppendLine("  - " + cidr + ",DIRECT,no-resolve");
                }
            }
            if (!global && File.Exists(GeoPath))
            {
                // fake-ip 模式下 no-resolve 的 GEOIP 永远命中不了，国内站会被全扔进隧道（实测百度 3s+）。
                // 这里改用常见国内域名 + 解析后 GEOIP，保证国内直连。
                foreach (var domain in CnDomains())
                    sb.AppendLine("  - DOMAIN-SUFFIX," + domain + ",DIRECT");
                sb.AppendLine("  - GEOIP,CN,DIRECT");
            }
            sb.AppendLine("  - MATCH," + GroupName);

            File.WriteAllText(ConfigPath, sb.ToString(), new UTF8Encoding(false));
        }

        /// <summary>常见国内域名，直接判直连（不依赖 GeoSite.dat）。</summary>
        private static IEnumerable<string> CnDomains()
        {
            return new[]
            {
                "cn", "baidu.com", "bdstatic.com", "qq.com", "qpic.cn", "qlogo.cn", "gtimg.cn",
                "weixin.qq.com", "wechat.com", "tencent.com", "alipay.com", "taobao.com", "tmall.com",
                "alicdn.com", "aliyun.com", "alibaba.com", "jd.com", "360buyimg.com", "bilibili.com",
                "hdslb.com", "bilivideo.com", "douyin.com", "doubao.com", "feishu.cn", "feishu.net",
                "zijieapi.com", "bytedance.com", "zhihu.com", "zhimg.com", "163.com", "126.net",
                "sina.com.cn", "weibo.com", "weibo.cn", "xiaomi.com", "mi.com", "huawei.com",
                "hicloud.com", "csdn.net", "gitee.com", "kuaishou.com", "meituan.com", "dianping.com",
                "pinduoduo.com", "yangkeduo.com", "ctrip.com", "12306.cn", "amap.com", "autonavi.com"
            };
        }
        /// <summary>MASQUE 入口 IP（注册时写进 usque config.json），用来生成直连规则。</summary>
        private static List<string> WarpEndpoints()
        {
            var list = new List<string>();
            try
            {
                if (File.Exists(UsqueConfigPath))
                {
                    var root = Json.ParseObject(File.ReadAllText(UsqueConfigPath));
                    string v4 = Json.Str(root, "endpoint_v4");
                    string v6 = Json.Str(root, "endpoint_v6");
                    if (!string.IsNullOrEmpty(v4)) list.Add(v4);
                    if (!string.IsNullOrEmpty(v6)) list.Add(v6);
                    foreach (var ip in WarpEntryIps)
                        if (!list.Contains(ip)) list.Add(ip);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("读取 MASQUE 入口失败 :: " + ex.Message);
            }
            if (list.Count == 0) list.Add("162.159.198.2");
            return list;
        }

        private static string Secret()        {
            string path = Path.Combine(Dir, "secret.txt");
            try
            {
                if (File.Exists(path)) return File.ReadAllText(path).Trim();
                string s = Guid.NewGuid().ToString("N");
                File.WriteAllText(path, s, new UTF8Encoding(false));
                return s;
            }
            catch
            {
                return "huayi";
            }
        }

        // ---------------- 进程 ----------------

        public static void Start(bool tun, bool global, string selected)
        {
            if (!Installed) throw new InvalidOperationException("未安装 mihomo 内核");
            if (tun && !IsElevated) throw new InvalidOperationException("创建 TUN 需要管理员权限");
            if (!HasSource)
                throw new InvalidOperationException(CurrentBackend == Backend.Warp
                    ? "免费线路组件未安装，请到设置页点「安装内核」"
                    : "还没有导入订阅");

            Stop();
            try
            {
                if (CurrentBackend == Backend.Warp) StartWarp();
                WriteConfig(tun, global, selected);

                var psi = new ProcessStartInfo(CorePath, "-d \"" + Dir + "\" -f \"" + ConfigPath + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = Dir;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                ClearProxyEnv(psi);

                var process = new Process();
                process.StartInfo = psi;
                process.OutputDataReceived += (s, e) => AppendCoreLog(e.Data);
                process.ErrorDataReceived += (s, e) => AppendCoreLog(e.Data);
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                lock (Gate) _process = process;

                if (!WaitReady(20000))
                {
                    string tail = ReadCoreLogTail();
                    throw new InvalidOperationException("内核启动失败" + (string.IsNullOrEmpty(tail) ? "" : "：" + tail));
                }
            }
            catch
            {
                Stop();
                throw;
            }

            if (!string.IsNullOrEmpty(selected))
            {
                try { SelectProxy(selected); } catch { }
            }
            Log.Info("mihomo 启动 tun=" + tun + " rules=" + (global ? "all-proxy" : "smart") + " backend=" + CurrentBackend);
        }

        public static void Stop()
        {
            Process process;
            lock (Gate)
            {
                process = _process;
                _process = null;
            }
            if (process != null)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit(6000);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("停止内核失败 :: " + ex.Message);
                }
                Log.Info("mihomo 已停止");
            }
            StopWarp();
        }

        public static void RestartIfRunning(bool tun, bool global, string selected)
        {
            if (!Running) return;
            try { Start(tun, global, selected); } catch (Exception ex) { Log.Warn("重启内核失败 :: " + ex.Message); }
        }

        private static void AppendCoreLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            try
            {
                var info = new FileInfo(CoreLogPath);
                if (info.Exists && info.Length > 512 * 1024) File.WriteAllText(CoreLogPath, "");
                File.AppendAllText(CoreLogPath, DateTime.Now.ToString("HH:mm:ss") + "  " + line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }

        private static string ReadCoreLogTail()
        {
            try
            {
                if (!File.Exists(CoreLogPath)) return null;
                var lines = File.ReadAllLines(CoreLogPath);
                int start = Math.Max(0, lines.Length - 3);
                var sb = new StringBuilder();
                for (int i = start; i < lines.Length; i++) sb.Append(lines[i]).Append(' ');
                string text = sb.ToString().Trim();
                return text.Length > 120 ? text.Substring(text.Length - 120) : text;
            }
            catch { return null; }
        }

        private static bool WaitReady(int timeoutMs)
        {
            var deadline = DateTime.Now.AddMilliseconds(timeoutMs);
            while (DateTime.Now < deadline)
            {
                if (!Running) return false;
                try
                {
                    string text = Api("GET", "/version", null);
                    if (!string.IsNullOrEmpty(text)) return true;
                }
                catch { }
                Thread.Sleep(300);
            }
            return false;
        }

        // ---------------- API ----------------

        private static string Api(string method, string path, string body)
        {
            var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + ApiPort + path);
            request.Method = method;
            request.Proxy = null;
            request.Timeout = 8000;
            request.ReadWriteTimeout = 8000;
            request.KeepAlive = false;
            request.Headers["Authorization"] = "Bearer " + Secret();
            if (body != null)
            {
                request.ContentType = "application/json";
                var bytes = Encoding.UTF8.GetBytes(body);
                request.ContentLength = bytes.Length;
                using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            }
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        /// <summary>订阅里的真实节点（过滤掉选择组、直连、拒绝这些内置项）。</summary>
        public static List<Node> ListProxies()
        {
            var result = new List<Node>();
            string text = Api("GET", "/proxies", null);
            if (string.IsNullOrEmpty(text)) return result;

            var root = ParseLoose(text);
            var proxies = root == null ? null : Json.ObjAt(root, "proxies");
            if (proxies == null) return result;

            foreach (var pair in proxies)
            {
                var item = pair.Value as Dictionary<string, object>;
                if (item == null) continue;
                string type = Json.Str(item, "type");
                if (IsGroupType(type)) continue;

                bool isWarp = CurrentBackend == Backend.Warp &&
                              pair.Key.StartsWith(WarpProxyName, StringComparison.Ordinal);
                result.Add(new Node
                {
                    Id = "sub:" + pair.Key,
                    Name = pair.Key,
                    Endpoint = isWarp ? "免费 · MASQUE" : (string.IsNullOrEmpty(type) ? "订阅节点" : "订阅 · " + type),
                    Source = isWarp ? NodeSource.Warp : NodeSource.Subscription
                });
            }

            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        private static bool IsGroupType(string type)
        {
            if (string.IsNullOrEmpty(type)) return true;
            switch (type)
            {
                case "Selector":
                case "URLTest":
                case "Fallback":
                case "LoadBalance":
                case "Relay":
                case "Compatible":
                case "Pass":
                case "PassRule":
                case "Reject":
                case "RejectDrop":
                case "Direct":
                case "Dns":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>通过内核测真实延迟；失败返回 -1。</summary>
        public static int Delay(string nodeName, int timeoutMs)
        {
            if (!Running) return -1;
            string name = nodeName.StartsWith("sub:", StringComparison.Ordinal)
                ? nodeName.Substring(4)
                : nodeName;
            try
            {
                string path = "/proxies/" + Uri.EscapeDataString(name) +
                              "/delay?timeout=" + timeoutMs + "&url=" +
                              Uri.EscapeDataString("http://www.gstatic.com/generate_204");
                string text = Api("GET", path, null);
                var root = ParseLoose(text);
                if (root == null) return -1;
                long delay = Json.Long(root, "delay", -1);
                return delay <= 0 || delay > 60000 ? -1 : (int)delay;
            }
            catch
            {
                return -1;
            }
        }

        public static void SelectProxy(string nodeName)
        {
            string name = nodeName.StartsWith("sub:", StringComparison.Ordinal)
                ? nodeName.Substring(4)
                : nodeName;
            string body = "{\"name\":" + Json.Escape(name) + "}";
            Api("PUT", "/proxies/" + Uri.EscapeDataString(GroupName), body);
        }

        public static void SetMode(bool global)
        {
            // 不再热切 mode：mihomo 的 global 模式绕过规则直连，等于把流量丢出隧道。
            // 智能/全局只由配置里的规则表达，切换时重写配置并重启内核（见 AppController）。
            Log.Info("模式变更交给配置重写：global=" + global + "（忽略热切换）");
        }

        /// <summary>累计上下行字节（内核启动至今）。</summary>
        public static long[] Traffic()
        {
            if (!Running) return null;
            try
            {
                string text = Api("GET", "/connections", null);
                var root = ParseLoose(text);
                if (root == null) return null;
                return new[] { Json.Long(root, "downloadTotal", 0), Json.Long(root, "uploadTotal", 0) };
            }
            catch
            {
                return null;
            }
        }

        public static bool TunAdapterExists()
        {
            try
            {
                foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (string.Equals(nic.Name, "Huayi", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        private static Dictionary<string, object> ParseLoose(string text)
        {
            try { return Json.ParseObject(text); }
            catch (Exception ex)
            {
                Log.Warn("解析内核响应失败 :: " + ex.Message);
                return null;
            }
        }
    }
}
