using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace PacCollector.MockDevice.Emulation;

// DEJA CONFIGURADO EL PROGRAMA QUE SE VA A PROBAR, por su API, para no tener que cargar
// a mano cada equipo emulado:
//
//   1. prende la consulta, la recepcion de impresiones y el puerto de impresion en crudo
//   2. da de alta cada equipo emulado (tipo, nombre, forma de conexion, direccion y puerto)
//   3. le pone a cada uno su carpeta de salida
//   4. arranca las tres recepciones
//
// Esta pensado para una copia de prueba del programa. No se usa contra el instalado.
internal static class CollectorSetup
{
    public static async Task<bool> RunAsync(Lab lab, string apiUrl, string? emulatorIp, string exportRoot, CancellationToken ct = default)
    {
        const string who = "programa";
        var log = lab.Log;
        using var http = new HttpClient { BaseAddress = new Uri(apiUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) };

        // el programa puede tardar unos segundos en arrancar
        var ready = false;
        for (var attempt = 0; attempt < 60 && !ready; attempt++)
        {
            try
            {
                using var health = await http.GetAsync("api/health", ct);
                ready = health.IsSuccessStatusCode;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
            if (!ready) await Task.Delay(1000, ct);
        }
        if (!ready)
        {
            log.Add(who, $"no se pudo configurar: el programa no responde en {apiUrl}");
            return false;
        }

        emulatorIp ??= await LocalAddressTowardsAsync(lab.Config.CollectorHost, ct);
        log.Add(who, $"configurando el programa en {apiUrl}. Los equipos emulados estan en {emulatorIp}");
        var ok = true;

        // 1. configuracion general
        var config = JsonNode.Parse(await http.GetStringAsync("api/config", ct))!.AsObject();
        var general = config["general"]!.AsObject();
        general["pollEnabled"] = true;
        general["printServerEnabled"] = true;
        general["printExtraPorts"] = new JsonArray(lab.Config.RawPrintPort);
        ok &= await SendAsync(http, HttpMethod.Post, "api/config", config, log, "configuracion general", ct);

        // 2 y 3. cada equipo
        foreach (var instrument in lab.Instruments)
        {
            var poll = instrument as PollInstrument;
            var body = new JsonObject
            {
                ["analyzerType"] = instrument.AnalyzerType,
                ["alias"] = instrument.Name,
                ["enabled"] = true,
                ["connection"] = instrument switch { PollInstrument => "poll", PrintInstrument => "print", _ => "lims_ethernet" },
                ["notes"] = "Equipo emulado (pac-mock)",
                ["ip"] = emulatorIp,
            };
            if (poll is not null)
            {
                body["pollPort"] = poll.Port;
                body["pollIntervalMs"] = 1000;
                body["pollReadResults"] = true;
                // el OptiFlash necesita que se le confirme cada resultado
                body["pollAckResults"] = poll.NeedsAck;
            }
            var serial = Uri.EscapeDataString(instrument.Serial);
            ok &= await SendAsync(http, HttpMethod.Put, $"api/instruments/{serial}", body, log, $"alta del equipo {instrument.Serial}", ct);

            var route = new JsonObject
            {
                // El formato "lims_ethernet" (el archivo para el LIMS) solo escribe ensayos de
                // destilacion. A los demas equipos se les pone CSV, para que todos dejen un archivo.
                ["hotFolderFormat"] = instrument.AnalyzerType is "OptiDist" or "OptiPMD" ? "lims_ethernet" : "csv_all",
                ["hotFolderDir"] = $"{exportRoot.TrimEnd('/')}/{instrument.AnalyzerType}-{instrument.Serial}",
            };
            ok &= await SendAsync(http, HttpMethod.Patch, $"api/instruments/{serial}/route", route, log, $"carpeta del equipo {instrument.Serial}", ct);
        }

        // 4. las recepciones. Si ya estaban andando el programa contesta con un error que no importa.
        foreach (var path in new[] { "api/listeners/start", "api/print-listener/start", "api/poll-listener/start" })
        {
            try
            {
                using var response = await http.PostAsync(path, null, ct);
            }
            catch (HttpRequestException ex)
            {
                log.Add(who, $"no se pudo arrancar {path}: {ex.Message}");
                ok = false;
            }
        }

        log.Add(who, ok ? "el programa quedo configurado con todos los equipos emulados" : "la configuracion del programa termino CON ERRORES");
        return ok;
    }

    private static async Task<bool> SendAsync(HttpClient http, HttpMethod method, string path, JsonNode body, EmulatorLog log, string what, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return true;
            var detail = await response.Content.ReadAsStringAsync(ct);
            log.Add("programa", $"FALLO {what}: {(int)response.StatusCode} {detail}");
            return false;
        }
        catch (HttpRequestException ex)
        {
            log.Add("programa", $"FALLO {what}: {ex.Message}");
            return false;
        }
    }

    // la direccion con la que este proceso sale hacia el programa: es la que el programa
    // tiene que usar para consultar a los equipos emulados
    public static async Task<string> LocalAddressTowardsAsync(string host, CancellationToken ct = default)
    {
        var target = await LimsClient.ResolveAsync(host, ct);
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Connect(new IPEndPoint(target, 9));
        return ((IPEndPoint)socket.LocalEndPoint!).Address.ToString();
    }
}
