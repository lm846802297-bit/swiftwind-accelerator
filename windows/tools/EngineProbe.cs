using System;
using System.IO;
using Huayi.Core;

internal static class EngineProbeMain
{
    private static int Main(string[] args)
    {
        try
        {
            string sub = args.Length > 0 ? args[0] : null;
            Engine.KillOrphans();
            Engine.LoadMeta();

            if (!string.IsNullOrEmpty(sub) && sub == "warp")
            {
                Engine.UseWarp();
            }
            else if (sub != null && File.Exists(sub))
            {
                int n = Engine.ImportSubscription(File.ReadAllText(sub));
                Console.WriteLine("imported=" + n);
            }

            Console.WriteLine("backend=" + Engine.CurrentBackend + " source=" + Engine.HasSource);
            Console.WriteLine("installed=" + Engine.Installed + " warpInstalled=" + Engine.WarpInstalled);
            Console.WriteLine("elevated=" + Engine.IsElevated);

            bool tun = args.Length > 1 && args[1] == "tun";
            Engine.Start(tun, false, null);
            Console.WriteLine("running=" + Engine.Running + " warpRunning=" + Engine.WarpRunning + " tun=" + tun);

            var list = Engine.ListProxies();
            Console.WriteLine("proxies=" + list.Count);
            foreach (var node in list) Console.WriteLine("  - " + node.Name + " [" + node.Endpoint + "]");

            if (tun)
            {
                System.Threading.Thread.Sleep(2000);
                Console.WriteLine("tunAdapter=" + Engine.TunAdapterExists());
                var totals = Engine.Traffic();
                Console.WriteLine("traffic=" + (totals == null ? "null" : totals[0] + "/" + totals[1]));
                foreach (var node in list)
                {
                    int delay = Engine.Delay(node.Id, 20000);
                    Console.WriteLine("delay " + node.Name + " = " + delay + " ms");
                }

                // TUN 在跑的时候，这个请求走的就是整条隧道。
                try
                {
                    string trace = NetText.Get("https://www.cloudflare.com/cdn-cgi/trace", 20000);
                    if (trace != null)
                    {
                        foreach (var line in trace.Replace("\r", "").Split('\n'))
                        {
                            if (line.StartsWith("ip=") || line.StartsWith("warp=") || line.StartsWith("colo=") || line.StartsWith("loc="))
                                Console.WriteLine("trace " + line);
                        }
                    }
                    else Console.WriteLine("trace null");
                }
                catch (Exception ex) { Console.WriteLine("trace FAIL " + ex.Message); }
            }

            int keep = 0;
            if (args.Length > 2 && args[2].StartsWith("keep", StringComparison.OrdinalIgnoreCase))
            {
                int.TryParse(args[2].Substring(4), out keep);
            }
            if (keep > 0)
            {
                Console.WriteLine("KEEP " + keep + "s");
                System.Threading.Thread.Sleep(keep * 1000);
            }

            Engine.Stop();
            System.Threading.Thread.Sleep(800);
            Console.WriteLine("stopped=" + (!Engine.Running) + " warpStopped=" + (!Engine.WarpRunning));
            Console.WriteLine("tunGone=" + (!Engine.TunAdapterExists()));
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL " + ex.GetType().Name + " " + ex.Message);
            try { Engine.Stop(); } catch { }
            return 1;
        }
    }
}
