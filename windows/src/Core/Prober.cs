using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Huayi.Core
{
    public class TraceInfo
    {
        public string Ip;
        public string Loc;
        public string Colo;
        public string Warp;
        public string Raw;
    }

    public static class RegionMap
    {
        private static readonly Dictionary<string, string[]> Edge = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "LAX", new[] { "US", "洛杉矶" } },
            { "SJC", new[] { "US", "圣何塞" } },
            { "SFO", new[] { "US", "旧金山" } },
            { "SEA", new[] { "US", "西雅图" } },
            { "PDX", new[] { "US", "波特兰" } },
            { "DEN", new[] { "US", "丹佛" } },
            { "DFW", new[] { "US", "达拉斯" } },
            { "ORD", new[] { "US", "芝加哥" } },
            { "ATL", new[] { "US", "亚特兰大" } },
            { "MIA", new[] { "US", "迈阿密" } },
            { "IAD", new[] { "US", "华盛顿" } },
            { "EWR", new[] { "US", "纽瓦克" } },
            { "BOS", new[] { "US", "波士顿" } },
            { "PHX", new[] { "US", "凤凰城" } },
            { "LAS", new[] { "US", "拉斯维加斯" } },
            { "SNA", new[] { "US", "橙县" } },
            { "OAK", new[] { "US", "奥克兰" } },
            { "SAN", new[] { "US", "圣迭戈" } },
            { "MSP", new[] { "US", "明尼阿波利斯" } },
            { "DTW", new[] { "US", "底特律" } },
            { "PHL", new[] { "US", "费城" } },
            { "CLT", new[] { "US", "夏洛特" } },
            { "MCO", new[] { "US", "奥兰多" } },
            { "TPA", new[] { "US", "坦帕" } },
            { "AUS", new[] { "US", "奥斯汀" } },
            { "IAH", new[] { "US", "休斯敦" } },
            { "BNA", new[] { "US", "纳什维尔" } },
            { "STL", new[] { "US", "圣路易斯" } },
            { "PIT", new[] { "US", "匹兹堡" } },
            { "CLE", new[] { "US", "克利夫兰" } },
            { "CMH", new[] { "US", "哥伦布" } },
            { "IND", new[] { "US", "印第安纳波利斯" } },
            { "CVG", new[] { "US", "辛辛那提" } },
            { "MCI", new[] { "US", "堪萨斯城" } },
            { "OMA", new[] { "US", "奥马哈" } },
            { "ANC", new[] { "US", "安克雷奇" } },
            { "HNL", new[] { "US", "檀香山" } },
            { "YYZ", new[] { "CA", "多伦多" } },
            { "YVR", new[] { "CA", "温哥华" } },
            { "HKG", new[] { "HK", "香港" } },
            { "TPE", new[] { "TW", "台北" } },
            { "NRT", new[] { "JP", "东京" } },
            { "KIX", new[] { "JP", "大阪" } },
            { "ICN", new[] { "KR", "首尔" } },
            { "SIN", new[] { "SG", "新加坡" } },
            { "BKK", new[] { "TH", "曼谷" } },
            { "KUL", new[] { "MY", "吉隆坡" } },
            { "SYD", new[] { "AU", "悉尼" } },
            { "MEL", new[] { "AU", "墨尔本" } },
            { "AKL", new[] { "NZ", "奥克兰" } },
            { "LHR", new[] { "GB", "伦敦" } },
            { "MAN", new[] { "GB", "曼彻斯特" } },
            { "CDG", new[] { "FR", "巴黎" } },
            { "FRA", new[] { "DE", "法兰克福" } },
            { "AMS", new[] { "NL", "阿姆斯特丹" } },
            { "MAD", new[] { "ES", "马德里" } },
            { "FCO", new[] { "IT", "罗马" } },
            { "WAW", new[] { "PL", "华沙" } },
            { "IST", new[] { "TR", "伊斯坦布尔" } },
            { "DXB", new[] { "AE", "迪拜" } },
            { "BOM", new[] { "IN", "孟买" } },
            { "DEL", new[] { "IN", "德里" } },
            { "GRU", new[] { "BR", "圣保罗" } },
            { "EZE", new[] { "AR", "布宜诺斯艾利斯" } },
            { "JNB", new[] { "ZA", "约翰内斯堡" } }
        };

        private static readonly Dictionary<string, string> CountryNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "US", "美国" }, { "JP", "日本" }, { "KR", "韩国" }, { "SG", "新加坡" },
            { "HK", "中国香港" }, { "TW", "中国台湾" }, { "MO", "中国澳门" }, { "CN", "中国大陆" },
            { "GB", "英国" }, { "DE", "德国" }, { "FR", "法国" }, { "NL", "荷兰" },
            { "CA", "加拿大" }, { "AU", "澳大利亚" }, { "NZ", "新西兰" }, { "IN", "印度" },
            { "BR", "巴西" }, { "RU", "俄罗斯" }, { "TR", "土耳其" }, { "AE", "阿联酋" },
            { "MY", "马来西亚" }, { "TH", "泰国" }, { "VN", "越南" }, { "PH", "菲律宾" },
            { "ID", "印度尼西亚" }, { "IT", "意大利" }, { "ES", "西班牙" }, { "PL", "波兰" },
            { "SE", "瑞典" }, { "CH", "瑞士" }, { "AT", "奥地利" }, { "BE", "比利时" },
            { "DK", "丹麦" }, { "NO", "挪威" }, { "FI", "芬兰" }, { "IE", "爱尔兰" },
            { "PT", "葡萄牙" }, { "CZ", "捷克" }, { "HU", "匈牙利" }, { "RO", "罗马尼亚" },
            { "GR", "希腊" }, { "UA", "乌克兰" }, { "ZA", "南非" }, { "MX", "墨西哥" },
            { "AR", "阿根廷" }, { "CL", "智利" }, { "CO", "哥伦比亚" }, { "PE", "秘鲁" }
        };

        public static string CountryName(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            string name;
            return CountryNames.TryGetValue(code, out name) ? name : code.ToUpperInvariant();
        }

        public static bool TryEdge(string colo, out string country, out string city)
        {
            country = null;
            city = null;
            string[] value;
            if (string.IsNullOrEmpty(colo) || !Edge.TryGetValue(colo, out value)) return false;
            country = value[0];
            city = value[1];
            return true;
        }

        public static string Describe(string countryCode, string detail)
        {
            var country = CountryName(countryCode);
            if (country == null) return detail;
            if (countryCode == "HK" || countryCode == "TW" || countryCode == "MO") return country;
            if (!string.IsNullOrEmpty(detail) && detail != country) return country + " · " + detail;
            return country;
        }
    }

    public static class Prober
    {
        /// <summary>
        /// WARP 入口是 UDP anycast，Windows 上无法在不建立隧道的前提下做 WireGuard 握手。
        /// 因此这里测的是到该入口的 ICMP 往返（失败时退回 TCP 443），
        /// 只作为线路质量的参考分；真正可用性由连接时的数据面校验确认。
        /// </summary>
        public static void Probe(Node node)
        {
            var result = new ProbeOutcome();
            try
            {
                string host = WarpEndpoints.HostOf(node.Endpoint);
                int port = ParsePort(node.Endpoint);
                if (string.IsNullOrEmpty(host)) throw new InvalidOperationException("Endpoint 主机为空");

                IPAddress address = Resolve(host);
                var ping = PingHost(address, 3, 1200);
                if (ping.Reachable)
                {
                    result.Reachable = true;
                    result.Latency = ping.Min;
                    result.Jitter = ping.Jitter;
                }
                else
                {
                    int tcp = TcpConnect(address, port > 0 ? 443 : 443, 1400);
                    if (tcp >= 0)
                    {
                        result.Reachable = true;
                        result.Latency = tcp;
                        result.Jitter = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("体检失败 " + node.Endpoint + " :: " + ex.Message);
            }

            node.ProbedAt = DateTime.Now;
            node.Reachable = result.Reachable;
            node.LatencyMs = result.Reachable ? result.Latency : -1;
            node.JitterMs = result.Jitter;
            node.Score = result.Reachable ? ScoreOf(result.Latency, result.Jitter) : 0;
        }

        public static int ScoreOf(int latency, int jitter)
        {
            if (latency < 0) return 0;
            double score = 100.0 - Math.Min(70.0, latency / 3.2) - Math.Min(20.0, jitter * 1.6);
            if (score < 1) score = 1;
            if (score > 100) score = 100;
            return (int)Math.Round(score);
        }

        private class ProbeOutcome
        {
            public bool Reachable;
            public int Latency = -1;
            public int Jitter;
        }

        private class PingOutcome
        {
            public bool Reachable;
            public int Min;
            public int Jitter;
        }

        private static PingOutcome PingHost(IPAddress address, int attempts, int timeoutMs)
        {
            var outcome = new PingOutcome();
            var samples = new List<int>();
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    using (var ping = new Ping())
                    {
                        var reply = ping.Send(address, timeoutMs);
                        if (reply != null && reply.Status == IPStatus.Success)
                            samples.Add((int)reply.RoundtripTime);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("Ping 异常 " + address + " :: " + ex.Message);
                    break;
                }
                Thread.Sleep(60);
            }
            if (samples.Count == 0) return outcome;

            outcome.Reachable = true;
            outcome.Min = int.MaxValue;
            foreach (int sample in samples) if (sample < outcome.Min) outcome.Min = sample;
            if (samples.Count > 1)
            {
                int max = 0;
                foreach (int sample in samples) if (sample > max) max = sample;
                outcome.Jitter = max - outcome.Min;
            }
            return outcome;
        }

        private static int TcpConnect(IPAddress address, int port, int timeoutMs)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                using (var client = new TcpClient(address.AddressFamily))
                {
                    var task = client.ConnectAsync(address, port);
                    if (!task.Wait(timeoutMs)) return -1;
                    if (!client.Connected) return -1;
                    watch.Stop();
                    return (int)watch.ElapsedMilliseconds;
                }
            }
            catch
            {
                return -1;
            }
        }

        private static IPAddress Resolve(string host)
        {
            host = host.Trim().Trim('[', ']');
            IPAddress parsed;
            if (IPAddress.TryParse(host, out parsed)) return parsed;

            IPAddress result = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var addresses = Dns.GetHostAddresses(host);
                    foreach (var candidate in addresses)
                    {
                        if (candidate.AddressFamily == AddressFamily.InterNetwork)
                        {
                            result = candidate;
                            return;
                        }
                    }
                    if (addresses.Length > 0) result = addresses[0];
                }
                catch (Exception ex)
                {
                    Log.Warn("解析失败 " + host + " :: " + ex.Message);
                }
            });
            thread.IsBackground = true;
            thread.Start();
            thread.Join(3000);
            if (result == null) throw new InvalidOperationException("无法解析 " + host);
            return result;
        }

        public static int ParsePort(string endpoint)
        {
            if (string.IsNullOrEmpty(endpoint)) return 2408;
            int colon = endpoint.LastIndexOf(':');
            if (colon < 0) return 2408;
            int port;
            if (int.TryParse(endpoint.Substring(colon + 1), out port)) return port;
            return 2408;
        }
    }

    public static class Trace
    {
        public const string Url = "https://www.cloudflare.com/cdn-cgi/trace";

        /// <summary>通过真实请求读取出口信息。Proxy 必须置空，否则会被本机代理干扰。</summary>
        public static TraceInfo Fetch(int timeoutMs)
        {
            string text = NetText.Get(Url, timeoutMs);
            return Parse(text);
        }

        /// <summary>经本地 mihomo 的混合端口查出口（代理模式下用它判断是否真的走了隧道）。</summary>
        public static TraceInfo FetchVia(int port, int timeoutMs)
        {
            string text = null;
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(Url);
                request.Proxy = new WebProxy("http://127.0.0.1:" + port);
                request.Timeout = timeoutMs;
                request.ReadWriteTimeout = timeoutMs;
                request.KeepAlive = false;
                request.UserAgent = "HuayiAccelerator/2.1 (Windows)";
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var stream = response.GetResponseStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    text = reader.ReadToEnd();
                }
            }
            catch
            {
                return null;
            }
            return Parse(text);
        }

        private static TraceInfo Parse(string text)
        {
            var info = new TraceInfo { Raw = text };
            if (string.IsNullOrEmpty(text)) return info;
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();
                if (key == "ip") info.Ip = value;
                else if (key == "loc") info.Loc = value;
                else if (key == "colo") info.Colo = value;
                else if (key == "warp") info.Warp = value;
            }
            return info;
        }

        public static void Apply(Node node, TraceInfo info)
        {
            if (info == null) return;
            string country = null;
            string city = null;
            if (!string.IsNullOrEmpty(info.Colo) && RegionMap.TryEdge(info.Colo, out country, out city))
            {
                node.RegionCode = country;
                node.RegionDetail = city;
            }
            else if (!string.IsNullOrEmpty(info.Loc))
            {
                node.RegionCode = info.Loc.ToUpperInvariant();
                node.RegionDetail = info.Colo;
            }
            node.RegionCheckedAt = DateTime.Now;
        }
    }
}
