using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Huayi.Core
{
    public enum NodeSource
    {
        Warp,
        Import,
        /// <summary>mihomo 订阅里的节点。</summary>
        Subscription
    }

    public class Node
    {
        public string Id;
        public string Name;
        public string Endpoint;
        public NodeSource Source;
        public string Config;
        /// <summary>导入的配置保留原始 AllowedIPs，不参与智能/全局改写。</summary>
        public bool PreserveAllowedIps;

        public string RegionCode;
        public string RegionDetail;
        public DateTime RegionCheckedAt = DateTime.MinValue;

        public DateTime ProbedAt = DateTime.MinValue;
        public bool Reachable;
        public int LatencyMs = -1;
        public int JitterMs;
        public int Score = -1;

        public bool HasProbe { get { return ProbedAt != DateTime.MinValue; } }
        public bool ProbeFresh
        {
            get { return HasProbe && (DateTime.Now - ProbedAt).TotalMinutes < 10; }
        }
    }

    public class WarpAccount
    {
        public string PrivateKey;
        public string PublicKey;
        public string PeerPublicKey;
        public string AddressV4;
        public string AddressV6;
        public string HostEndpoint;
        public string V4Host;
        public string V6Host;
        public List<int> Ports = new List<int>();
        public string ClientId;
        public string Token;
    }

    public static class WarpEndpoints
    {
        /// <summary>
        /// Cloudflare WARP 的 anycast 入口。入口随时段、运营商和地区波动，
        /// 这里只扩大候选范围，实际可用性和延迟以 App 内体检与真实连接为准。
        /// </summary>
        public static readonly string[] Preferred =
        {
            "188.114.97.1:2408",
            "162.159.195.1:2408",
            "188.114.99.1:2408",
            "188.114.98.1:500",
            "188.114.96.1:2408",
            "162.159.192.1:2408",
            "162.159.193.1:2408",
            "162.159.194.1:2408",
            "188.114.97.1:500",
            "162.159.195.1:500"
        };

        public static string HostOf(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            raw = raw.Trim();
            if (raw.StartsWith("["))
            {
                int end = raw.IndexOf(']');
                return end > 0 ? raw.Substring(0, end + 1) : null;
            }
            int colon = raw.IndexOf(':');
            return colon >= 0 ? raw.Substring(0, colon) : raw;
        }

        public static List<Node> Build(WarpAccount account)
        {
            var result = new List<Node>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var endpoint in Preferred)
            {
                if (!seen.Add(endpoint)) continue;
                result.Add(MakeNode(account, endpoint, "WARP 优选" + result.Count));
            }

            if (!string.IsNullOrEmpty(account.V4Host))
            {
                var ports = account.Ports.Count > 0 ? account.Ports : new List<int> { 2408 };
                foreach (int port in ports)
                {
                    if (port <= 0) continue;
                    string endpoint = account.V4Host + ":" + port;
                    if (!seen.Add(endpoint)) continue;
                    result.Add(MakeNode(account, endpoint, "WARP 注册" + port));
                }
            }

            if (!string.IsNullOrEmpty(account.V6Host))
            {
                int port = account.Ports.Count > 0 ? account.Ports[0] : 2408;
                string endpoint = account.V6Host + ":" + port;
                if (seen.Add(endpoint)) result.Add(MakeNode(account, endpoint, "WARP IPv6"));
            }

            if (!string.IsNullOrEmpty(account.HostEndpoint))
            {
                if (seen.Add(account.HostEndpoint)) result.Add(MakeNode(account, account.HostEndpoint, "WARP 域名"));
            }

            return result;
        }

        private static Node MakeNode(WarpAccount account, string endpoint, string name)
        {
            return new Node
            {
                Id = "warp:" + endpoint,
                Name = name,
                Endpoint = endpoint,
                Source = NodeSource.Warp,
                Config = BuildConfig(account, endpoint)
            };
        }

        public static string BuildConfig(WarpAccount account, string endpoint)
        {
            var address = new List<string>();
            if (!string.IsNullOrEmpty(account.AddressV4)) address.Add(account.AddressV4 + "/32");
            if (!string.IsNullOrEmpty(account.AddressV6)) address.Add(account.AddressV6 + "/128");

            var sb = new StringBuilder();
            sb.AppendLine("[Interface]");
            sb.AppendLine("PrivateKey = " + account.PrivateKey);
            sb.AppendLine("Address = " + string.Join(", ", address.ToArray()));
            sb.AppendLine("DNS = 1.1.1.1, 1.0.0.1");
            sb.AppendLine("MTU = 1280");
            sb.AppendLine();
            sb.AppendLine("[Peer]");
            sb.AppendLine("PublicKey = " + account.PeerPublicKey);
            sb.AppendLine("AllowedIPs = 0.0.0.0/0, ::/0");
            sb.AppendLine("Endpoint = " + endpoint);
            return sb.ToString().TrimEnd();
        }

        public static string ReplaceEndpoint(string config, string endpoint)
        {
            var lines = config.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("Endpoint", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = "Endpoint = " + endpoint;
                }
            }
            return string.Join("\n", lines);
        }
    }

    public static class WarpClient
    {
        private static readonly string[] RegisterEndpoints =
        {
            "https://api.cloudflareclient.com/v0a5641/reg",
            "https://api.cloudflareclient.com/v0a2158/reg"
        };

        public static WarpAccount Register()
        {
            Exception last = null;
            foreach (var endpoint in RegisterEndpoints)
            {
                try
                {
                    return RegisterAt(endpoint);
                }
                catch (Exception ex)
                {
                    last = ex;
                    Log.Warn("WARP 注册失败 " + endpoint + " :: " + ex.Message);
                }
            }
            throw new InvalidOperationException(
                "WARP 注册失败：" + (last == null ? "未知错误" : last.Message), last);
        }

        private static WarpAccount RegisterAt(string endpoint)
        {
            var privateKey = X25519.NewPrivateKey();
            var publicKey = X25519.PublicFromPrivate(privateKey);

            var body = new StringBuilder();
            body.Append('{');
            body.Append("\"key\":").Append(Json.Escape(KeyCodec.Encode(publicKey))).Append(',');
            body.Append("\"install_id\":\"\",\"fcm_token\":\"\",");
            body.Append("\"tos\":").Append(Json.Escape(
                DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture))).Append(',');
            body.Append("\"model\":\"PC\",\"type\":\"Windows\",\"locale\":\"zh_CN\",");
            body.Append("\"serial_number\":\"\",\"os_version\":\"10.0\"");
            body.Append('}');

            var headers = new Dictionary<string, string>
            {
                { "CF-Client-Version", "a-6.38.9-5641" },
                { "User-Agent", "1.1.1.1/6.38.9-5641 (Windows 10.0)" }
            };

            string text = NetText.PostJson(endpoint, body.ToString(), headers, 20000);
            var root = Json.ParseObject(text);
            var config = Json.ObjAt(root, "config");
            if (config == null) throw new FormatException("WARP 返回缺少 config");

            var peers = Json.ArrAt(config, "peers");
            if (peers == null || peers.Count == 0) throw new FormatException("WARP 返回缺少 peers");
            var peer = peers[0] as Dictionary<string, object>;
            if (peer == null) throw new FormatException("WARP peers 格式异常");

            var iface = Json.ObjAt(config, "interface");
            var addresses = iface == null ? null : Json.ObjAt(iface, "addresses");

            var endpointInfo = Json.ObjAt(peer, "endpoint");
            var account = new WarpAccount
            {
                PrivateKey = KeyCodec.Encode(privateKey),
                PublicKey = KeyCodec.Encode(publicKey),
                PeerPublicKey = Json.Str(peer, "public_key"),
                AddressV4 = addresses == null ? null : Json.Str(addresses, "v4"),
                AddressV6 = addresses == null ? null : Json.Str(addresses, "v6"),
                HostEndpoint = endpointInfo == null ? null : Json.Str(endpointInfo, "host"),
                V4Host = endpointInfo == null ? null : WarpEndpoints.HostOf(Json.Str(endpointInfo, "v4")),
                V6Host = endpointInfo == null ? null : WarpEndpoints.HostOf(Json.Str(endpointInfo, "v6")),
                ClientId = Json.Str(root, "id"),
                Token = Json.Str(root, "token")
            };

            var ports = endpointInfo == null ? null : Json.ArrAt(endpointInfo, "ports");
            if (ports != null)
            {
                foreach (var port in ports)
                {
                    if (port is long) account.Ports.Add((int)(long)port);
                }
            }
            if (account.Ports.Count == 0) account.Ports.Add(2408);

            if (string.IsNullOrEmpty(account.PeerPublicKey))
                throw new FormatException("WARP 返回缺少 peer public_key");
            if (string.IsNullOrEmpty(account.AddressV4) && string.IsNullOrEmpty(account.AddressV6))
                throw new FormatException("WARP 返回缺少接口地址");

            TryEnableWarp(endpoint, account);

            Log.Info("WARP 注册成功 client=" + account.ClientId + " v4=" + account.AddressV4);
            return account;
        }

        /// <summary>
        /// 官方客户端注册后的第二步：PATCH /reg/{id} 把设备标记为已开通 WARP。
        /// 缺这一步时账号虽然注册成功，但边缘不会为该设备建立 WARP 会话，
        /// WireGuard 握手包会被静默丢弃（表现为 wg show 只有 sent、0 B received）。
        /// </summary>
        private static void TryEnableWarp(string registerUrl, WarpAccount account)
        {
            if (string.IsNullOrEmpty(account.ClientId) || string.IsNullOrEmpty(account.Token))
            {
                Log.Warn("WARP 缺少 id/token，跳过 warp_enabled");
                return;
            }

            try
            {
                var headers = new Dictionary<string, string>
                {
                    { "CF-Client-Version", "a-6.38.9-5641" },
                    { "User-Agent", "1.1.1.1/6.38.9-5641 (Windows 10.0)" },
                    { "Authorization", "Bearer " + account.Token }
                };
                string text = NetText.PatchJson(
                    registerUrl + "/" + account.ClientId,
                    "{\"warp_enabled\":true}",
                    headers,
                    20000);
                var root = Json.ParseObject(text);
                Log.Info("WARP 设备已开通 warp_enabled=" + Json.Bool(root, "warp_enabled", true));
            }
            catch (Exception ex)
            {
                Log.Warn("WARP 开通失败 :: " + ex.Message);
            }
        }
    }
}
