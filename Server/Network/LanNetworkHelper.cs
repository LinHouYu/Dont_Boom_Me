using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DontBoomMe.Server.Network;

/// <summary>
/// 跨平台局域网 IPv4 地址检测工具（兼容 Windows / Linux / macOS / ARM64）。
/// </summary>
public static class LanNetworkHelper
{
    public static IReadOnlyList<string> GetLocalLanIpv4Addresses()
    {
        var results = new List<string>();

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var props = ni.GetIPProperties();
                foreach (var unicast in props.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    if (IPAddress.IsLoopback(unicast.Address))
                    {
                        continue;
                    }

                    var ipStr = unicast.Address.ToString();
                    if (ipStr.StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!results.Contains(ipStr, StringComparer.Ordinal))
                    {
                        results.Add(ipStr);
                    }
                }
            }
        }
        catch
        {
            // 忽略网卡枚举异常，回退到本地环回地址
        }

        if (results.Count == 0)
        {
            results.Add("127.0.0.1");
        }

        return results;
    }
}
