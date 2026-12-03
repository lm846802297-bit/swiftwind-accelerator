using System;
using System.Collections.Generic;
using System.Text;
using Huayi.Core;

namespace Huayi
{
    /// <summary>无 UI 的内核自检：crypto 向量、WARP 注册、体检、配置生成。</summary>
    public static class SelfTest
    {
        public static int Main(string[] args)
        {
            int failures = 0;
            Console.OutputEncoding = Encoding.UTF8;

            Console.WriteLine("== X25519 ==");
            try
            {
                failures += Check("RFC7748 测试向量 1",
                    KeyCodec.Hex(X25519.Scalarmult(
                        KeyCodec.FromHex("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4"),
                        KeyCodec.FromHex("e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c"))),
                    "c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552");
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine("  向量1异常: " + ex.GetType().FullName + " :: " + ex.Message);
                Console.WriteLine("  stack: " + ex.StackTrace);
            }

            var alice = KeyCodec.FromHex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
            var alicePub = X25519.PublicFromPrivate(alice);
            failures += Check("RFC7748 公钥推导", KeyCodec.Hex(alicePub),
                "8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a");

            var bob = KeyCodec.FromHex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
            var bobPub = X25519.PublicFromPrivate(bob);
            failures += Check("Bob 公钥", KeyCodec.Hex(bobPub),
                "de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f");
            failures += Check("DH 共享密钥",
                KeyCodec.Hex(X25519.Scalarmult(alice, bobPub)),
                "4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742");
            failures += Check("双方协商一致",
                KeyCodec.Hex(X25519.Scalarmult(alice, bobPub)),
                KeyCodec.Hex(X25519.Scalarmult(bob, alicePub)));

            Console.WriteLine();
            Console.WriteLine("== WARP 注册 ==");
            WarpAccount account = null;
            try
            {
                account = WarpClient.Register();
                Console.WriteLine("  clientId = " + account.ClientId);
                Console.WriteLine("  v4       = " + account.AddressV4);
                Console.WriteLine("  v6       = " + account.AddressV6);
                Console.WriteLine("  peerKey  = " + account.PeerPublicKey);
                Console.WriteLine("  ports    = " + string.Join(",", account.Ports.ConvertAll(p => p.ToString()).ToArray()));
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine("  注册失败: " + ex.Message);
            }

            if (account != null)
            {
                var nodes = WarpEndpoints.Build(account);
                Console.WriteLine("  线路数   = " + nodes.Count);
                foreach (var node in nodes) Console.WriteLine("    " + node.Name + "  " + node.Endpoint);

                Console.WriteLine();
                Console.WriteLine("== 线路体检 ==");
                foreach (var node in nodes)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    Prober.Probe(node);
                    watch.Stop();
                    Console.WriteLine(string.Format("  {0,-14} {1,-24} reachable={2,-5} {3,4}ms jitter={4,3} score={5,3}  ({6}ms)",
                        node.Name, node.Endpoint, node.Reachable, node.LatencyMs, node.JitterMs, node.Score, watch.ElapsedMilliseconds));
                }

                Console.WriteLine();
                Console.WriteLine("== 分流配置 ==");
                var smart = Tunnel.BuildConfigForMode(nodes[0].Config, true, nodes[0].Name);
                var global = Tunnel.BuildConfigForMode(nodes[0].Config, false, nodes[0].Name);
                Console.WriteLine("  智能配置长度 = " + smart.Length + " 字符，路由 " + SplitRoutes.Routes().Length + " 条");
                Console.WriteLine("  全局配置长度 = " + global.Length + " 字符");
                Console.WriteLine("  智能首行 = " + FirstAllowed(smart));
                Console.WriteLine("  全局首行 = " + FirstAllowed(global));
            }

            Console.WriteLine();
            Console.WriteLine("== 环境 ==");
            Console.WriteLine("  WireGuard 内核 = " + (Tunnel.KernelInstalled ? Tunnel.WireGuardPath : "未安装"));
            Console.WriteLine("  管理员权限     = " + Tunnel.IsElevated);
            Console.WriteLine("  数据目录       = " + Paths.DataDir);

            Console.WriteLine();
            Console.WriteLine(failures == 0 ? "SELFTEST PASS" : "SELFTEST FAIL (" + failures + ")");
            return failures == 0 ? 0 : 1;
        }

        private static string FirstAllowed(string config)
        {
            foreach (var line in config.Split('\n'))
            {
                if (line.TrimStart().StartsWith("AllowedIPs", StringComparison.OrdinalIgnoreCase))
                {
                    var text = line.Trim();
                    return text.Length > 120 ? text.Substring(0, 120) + "…" : text;
                }
            }
            return "(无)";
        }

        private static int Check(string name, string actual, string expected)
        {
            bool ok = string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
            Console.WriteLine((ok ? "  [PASS] " : "  [FAIL] ") + name);
            if (!ok)
            {
                Console.WriteLine("         actual   = " + actual);
                Console.WriteLine("         expected = " + expected);
            }
            return ok ? 0 : 1;
        }
    }
}
