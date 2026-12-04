using System;
using System.Collections.Generic;
using System.IO;
using Huayi.Core;

internal static class EngineProbeMain
{
    private static int Main(string[] args)
    {
        try
        {
            string sub = args.Length > 0 ? args[0] : null;
            if (sub != null && File.Exists(sub))
            {
                int n = Engine.ImportSubscription(File.ReadAllText(sub));
                Console.WriteLine("imported=" + n);
            }

            Console.WriteLine("installed=" + Engine.Installed);
            Console.WriteLine("elevated=" + Engine.IsElevated);

            bool tun = args.Length > 1 && args[1] == "tun";
            Engine.Start(tun, false, null);
            Console.WriteLine("running=" + Engine.Running + " tun=" + tun);
            if (tun)
            {
                System.Threading.Thread.Sleep(2000);
                Console.WriteLine("tunAdapter=" + Engine.TunAdapterExists());
                var totals = Engine.Traffic();
                Console.WriteLine("traffic=" + (totals == null ? "null" : totals[0] + "/" + totals[1]));
            }

            var list = Engine.ListProxies();
            Console.WriteLine("proxies=" + list.Count);
            foreach (var node in list) Console.WriteLine("  - " + node.Name + " [" + node.Endpoint + "]");

            Engine.Stop();
            Console.WriteLine("stopped=" + (!Engine.Running));
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL " + ex.GetType().Name + " " + ex.Message);
            return 1;
        }
    }
}
