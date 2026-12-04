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

    public bool InContainer()
        => string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
           || File.Exists("/.dockerenv");

    // La carpeta compartida con la PC es /export (asi la monta docker-compose.yml). Se
    // puede cambiar con la variable PAC_COLLECTOR_EXPORT_DIR.
    public string? SharedFolder()
    {
        if (!InContainer()) return null;
        var configured = Environment.GetEnvironmentVariable("PAC_COLLECTOR_EXPORT_DIR")?.Trim();
        if (string.IsNullOrEmpty(configured)) return "/export";
        var folder = configured.TrimEnd('/');
        return folder.Length == 0 ? "/" : folder;
    }

    // las puertas de enlace de esta maquina. Dentro de un contenedor no cambian: se leen una vez.
    private readonly Lazy<HashSet<string>> _gateways = new(ReadGateways);

    public bool IsSharedSourceAddress(string? ip)
        => !string.IsNullOrWhiteSpace(ip) && InContainer() && _gateways.Value.Contains(ip.Trim());

    private static HashSet<string> ReadGateways()
    {
        var gateways = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var gw in nic.GetIPProperties().GatewayAddresses)
                    if (gw.Address.AddressFamily == AddressFamily.InterNetwork && !gw.Address.Equals(IPAddress.Any))
                        gateways.Add(gw.Address.ToString());
            }
        }
        catch { /* best-effort */ }

        // en Linux, por si lo anterior no trae nada: la tabla de rutas del sistema.
        // Columnas: placa, destino, puerta de enlace (en hexadecimal, al reves), ...
        try
        {
            if (gateways.Count == 0 && File.Exists("/proc/net/route"))
            {
                foreach (var line in File.ReadLines("/proc/net/route").Skip(1))
                {
                    var cols = line.Split((char)9, StringSplitOptions.RemoveEmptyEntries);   // separadas por tabulaciones
                    if (cols.Length < 3 || cols[1] != "00000000" || cols[2].Length != 8) continue;
                    var raw = Convert.ToUInt32(cols[2], 16);
                    if (raw == 0) continue;
                    gateways.Add($"{raw & 0xFF}.{(raw >> 8) & 0xFF}.{(raw >> 16) & 0xFF}.{(raw >> 24) & 0xFF}");
                }
            }
        }
        catch { /* best-effort */ }
        return gateways;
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
