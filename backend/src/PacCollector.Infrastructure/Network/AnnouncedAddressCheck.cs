using System.Net;

namespace PacCollector.Infrastructure.Network;

// La direccion que el programa le anuncia a cada equipo, para que el equipo le
// mande ahi sus resultados. Si esa direccion esta mal, el equipo intenta
// conectarse a un lugar equivocado y del lado del programa no se nota nada.
internal static class AnnouncedAddressCheck
{
    // que direccion anunciarle a un equipo, o null si no hay ninguna que le sirva.
    //   configured: la elegida a mano en la configuracion (puede no haber)
    //   localForRemote: la direccion de esta maquina por la que se llega al equipo
    //   remote: la direccion del equipo
    public static string? Choose(string? configured, IPAddress? localForRemote, IPAddress remote)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        if (localForRemote is null) return null;

        // 127.0.0.1 solo sirve si el "equipo" esta en esta misma maquina (el simulador)
        if (IPAddress.IsLoopback(localForRemote) && !IPAddress.IsLoopback(remote)) return null;
        return localForRemote.ToString();
    }

    // revisa la direccion elegida a mano contra las de esta maquina. Devuelve un
    // aviso, o null si no hay nada que avisar. No bloquea: dentro de un contenedor
    // de Docker la direccion correcta es la de la PC, que no es una de las del
    // contenedor.
    public static string? Check(string? configured, IReadOnlyList<string> localIps)
    {
        if (string.IsNullOrWhiteSpace(configured)) return null;
        var ip = configured.Trim();

        if (!IPAddress.TryParse(ip, out var parsed))
            return $"la dirección que se anuncia a los equipos ({ip}) no es una dirección válida";
        if (IPAddress.IsLoopback(parsed))
            return $"se anuncia a los equipos la dirección {ip}, que solo sirve para un simulador en esta misma máquina";
        if (localIps.Contains(ip, StringComparer.Ordinal)) return null;

        return $"la dirección que se anuncia a los equipos ({ip}) no es de esta máquina " +
               $"(tiene: {(localIps.Count == 0 ? "ninguna" : string.Join(", ", localIps))}). " +
               "Es correcto si el programa corre en Docker y esa es la dirección de la PC; si no, los equipos no van a poder conectarse";
    }
}
