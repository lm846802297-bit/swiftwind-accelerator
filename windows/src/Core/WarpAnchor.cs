using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Huayi.Core
{
    /// <summary>
    /// usque 的 socks 是“按需建隧道”：隧道一空闲就拆掉，下一次请求再握手 2–4 秒，
    /// 这期间 mihomo 的拨号（默认 5 秒超时）会大面积 context deadline exceeded。
    /// 真机对比：每 2 秒来一次短请求做“锚点”，youtube 连续 6 次全 200、4 路并发全通。
    /// 每个入口（端口）各自一条锚点线程。
    /// </summary>
    internal static class WarpAnchor
    {
        private sealed class Runner
        {
            public volatile bool Stop;
            public Thread Thread;
        }

        private static readonly Dictionary<int, Runner> Runners = new Dictionary<int, Runner>();

        public static void Start(int socksPort)
        {
            Stop(socksPort);
            var runner = new Runner();
            runner.Thread = new Thread(() => Loop(socksPort, runner));
            runner.Thread.IsBackground = true;
            runner.Thread.Name = "warp-anchor-" + socksPort;
            lock (Runners) Runners[socksPort] = runner;
            runner.Thread.Start();
        }

        public static void Stop(int socksPort)
        {
            Runner runner;
            lock (Runners)
            {
                if (!Runners.TryGetValue(socksPort, out runner)) return;
                Runners.Remove(socksPort);
            }
            runner.Stop = true;
            try { runner.Thread.Join(1200); } catch { }
        }

        public static void StopAll()
        {
            List<int> ports;
            lock (Runners) ports = new List<int>(Runners.Keys);
            foreach (int port in ports) Stop(port);
        }

        private static void Loop(int port, Runner runner)
        {
            var payload = Encoding.ASCII.GetBytes(
                "GET /generate_204 HTTP/1.1\r\nHost: cp.cloudflare.com\r\nConnection: close\r\n\r\n");

            while (!runner.Stop)
            {
                TcpClient tcp = null;
                try
                {
                    tcp = new TcpClient();
                    tcp.Connect("127.0.0.1", port);
                    tcp.ReceiveTimeout = 1500;
                    tcp.SendTimeout = 2000;

                    var stream = tcp.GetStream();

                    stream.Write(new byte[] { 5, 1, 0 }, 0, 3);
                    var greet = ReadExact(stream, 2);
                    if (greet == null || greet[0] != 5 || greet[1] != 0)
                        throw new InvalidOperationException("SOCKS5 握手失败");

                    byte[] host = Encoding.ASCII.GetBytes("cp.cloudflare.com");
                    var req = new byte[5 + host.Length + 2];
                    req[0] = 5; req[1] = 1; req[2] = 0; req[3] = 3; req[4] = (byte)host.Length;
                    Buffer.BlockCopy(host, 0, req, 5, host.Length);
                    req[5 + host.Length] = 0;
                    req[6 + host.Length] = 80;
                    stream.Write(req, 0, req.Length);

                    var head = ReadExact(stream, 4);
                    if (head == null || head[0] != 5 || head[1] != 0)
                        throw new InvalidOperationException("SOCKS5 CONNECT 被拒绝");
                    if (head[3] == 1) ReadExact(stream, 4);
                    else if (head[3] == 4) ReadExact(stream, 16);
                    else
                    {
                        var lenBuf = ReadExact(stream, 1);
                        if (lenBuf == null) throw new InvalidOperationException("SOCKS5 响应截断");
                        ReadExact(stream, lenBuf[0]);
                    }
                    ReadExact(stream, 2);

                    stream.Write(payload, 0, payload.Length);
                    try { stream.Read(new byte[256], 0, 256); } catch { }
                }
                catch
                {
                    // 隧道重建期间忽略错误，继续下一次
                }
                finally
                {
                    try { if (tcp != null) tcp.Close(); } catch { }
                }

                for (int i = 0; i < 20 && !runner.Stop; i++) Thread.Sleep(100);
            }
        }

        private static byte[] ReadExact(NetworkStream stream, int count)
        {
            var buf = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buf, read, count - read);
                if (n <= 0) return null;
                read += n;
            }
            return buf;
        }
    }
}
