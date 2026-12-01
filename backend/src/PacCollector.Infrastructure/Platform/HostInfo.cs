using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Platform;

// le pregunta al sistema operativo por la plataforma y las placas de red
public sealed class HostInfo : IHostInfo
{
    public string OsPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return "windows";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return "macos";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return "linux";
        return "unknown";
    }

    public IReadOnlyList<string> ListLocalIps()
    {
        var ips = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    ips.Add(addr.Address.ToString());
                }
            }
        }
        catch { /* best-effort */ }
        return ips;
    }

    public IReadOnlyList<NetInterface> ListInterfaces()
    {
        var result = new List<NetInterface>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;

                    var prefix = addr.PrefixLength;
                    result.Add(new NetInterface(
                        Name: nic.Name,
                        Ip: addr.Address.ToString(),
                        Netmask: PrefixToNetmask(prefix),
                        PrefixLen: prefix,
                        IsLinkLocal: IsLinkLocalIPv4(addr.Address)));
                }
            }
        }
        catch { /* best-effort */ }
        return result;
    }

    // convierte prefix length a netmask dotted-decimal (ej. 24 -> 255.255.255.0)
    private static string PrefixToNetmask(int prefixLen)
    {
        if (prefixLen <= 0) return "0.0.0.0";
        if (prefixLen >= 32) return "255.255.255.255";
        uint mask = 0xFFFFFFFFu << (32 - prefixLen);
        return $"{(mask >> 24) & 0xFF}.{(mask >> 16) & 0xFF}.{(mask >> 8) & 0xFF}.{mask & 0xFF}";
    }

    // RFC 3927: 169.254.0.0/16 es link-local IPv4 (APIPA / auto-config)
    private static bool IsLinkLocalIPv4(IPAddress addr)
    {
        var bytes = addr.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254;
    }
}
