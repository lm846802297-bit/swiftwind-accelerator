using System;
using System.IO;
using System.Text;
using Huayi.Core;

internal static class WarpProbeMain
{
    private static int Main(string[] args)
    {
        try
        {
            var account = WarpClient.Register();
            var sb = new StringBuilder();
            sb.AppendLine("[Interface]");
            sb.AppendLine("PrivateKey = " + account.PrivateKey);
            sb.AppendLine("Address = " + account.AddressV4 + "/32");
            sb.AppendLine("MTU = 1280");
            sb.AppendLine();
            sb.AppendLine("[Peer]");
            sb.AppendLine("PublicKey = " + account.PeerPublicKey);
            sb.AppendLine("AllowedIPs = 1.1.1.1/32");
            sb.AppendLine("Endpoint = 162.159.193.1:2408");
            sb.AppendLine("PersistentKeepalive = 25");

            string path = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "warptest.conf");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine("OK id=" + account.ClientId);
            Console.WriteLine("v4=" + account.AddressV4);
            Console.WriteLine("peer=" + account.PeerPublicKey);
            Console.WriteLine("conf=" + path);
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL " + ex.Message);
            return 1;
        }
    }
}
