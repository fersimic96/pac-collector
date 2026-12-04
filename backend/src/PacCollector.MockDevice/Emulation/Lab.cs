using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PacCollector.MockDevice.Emulation;

// LA CONFIGURACION DEL LABORATORIO EMULADO: a que programa le habla y que equipos tiene.
// Se puede escribir en un archivo JSON (--config). Sin archivo se usa Default().
internal sealed class LabConfig
{
    // donde esta PAC Collector, visto desde el emulador
    public string CollectorHost { get; set; } = "127.0.0.1";
    // puerto del aviso UDP de los equipos que envian solos
    public int LimsUdpPort { get; set; } = 3000;
    // puertos de impresion del programa: el de los equipos que imprimen por IPP y el de los
    // que imprimen "en crudo" (el OptiDist)
    public int PrintPort { get; set; } = 631;
    public int RawPrintPort { get; set; } = 9100;
    // puerto del panel del emulador. 0 = sin panel.
    public int ControlPort { get; set; } = 5185;
    // direccion donde atienden los equipos por consulta
    public string Bind { get; set; } = "0.0.0.0";
    // operador que figura en los ensayos
    public string Operator { get; set; } = "EMULADOR";
    // como empiezan los nombres de muestra que arma el emulador: EMU-0001, EMU-0002...
    public string SamplePrefix { get; set; } = "EMU-";
    public List<LabInstrumentConfig> Instruments { get; set; } = new();

    // un equipo de cada tipo que el programa sabe recibir
    public static LabConfig Default() => new()
    {
        Instruments =
        {
            new() { Serial = "90101", Model = "optidist", Name = "OptiDist emulado", Port = 8825 },
            new() { Serial = "90201", Model = "optiflash", Name = "OptiFlash emulado", Port = 8826 },
            new() { Serial = "90301", Model = "optifuel", Name = "OptiFuel emulado" },
            new() { Serial = "90401", Model = "optipmd", Name = "OptiPMD emulado" },
            new() { Serial = "90402", Model = "opticpp", Name = "OptiCPP emulado" },
            new() { Serial = "90403", Model = "optifzp", Name = "OptiFZP emulado" },
            new() { Serial = "90404", Model = "optifpp", Name = "OptiFPP emulado" },
            new() { Serial = "90405", Model = "optimpp", Name = "OptiMPP emulado" },
            new() { Serial = "90406", Model = "optimvd", Name = "OptiMVD emulado" },
            // los que mandan el informe como si el programa fuera una impresora
            new() { Serial = "90102", Model = "optidist-print", Name = "OptiDist emulado (imprime)" },
            new() { Serial = "90501", Model = "optipmd-print", Name = "OptiPMD emulado (imprime)" },
            new() { Serial = "90502", Model = "opticpp-print", Name = "OptiCPP emulado (imprime)" },
            new() { Serial = "90503", Model = "optifzp-print", Name = "OptiFZP emulado (imprime)" },
        },
    };

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static LabConfig Load(string path)
    {
        var config = JsonSerializer.Deserialize<LabConfig>(File.ReadAllText(path), Json)
            ?? throw new ArgumentException($"el archivo {path} esta vacio");
        if (config.Instruments.Count == 0) throw new ArgumentException($"el archivo {path} no tiene equipos");
        return config;
    }
}

internal sealed class LabInstrumentConfig
{
    public string Serial { get; set; } = "";
    // uno de Lab.KnownModels
    public string Model { get; set; } = "";
    public string Name { get; set; } = "";
    // solo equipos por consulta: el puerto donde atienden
    public int Port { get; set; }
}

// EL LABORATORIO EMULADO: un conjunto de equipos que se pueden encender, apagar y hacer
// terminar ensayos. Es lo que maneja el panel y el comando "pac-mock lab".
internal sealed class Lab : IAsyncDisposable
{
    private readonly List<IEmulatedInstrument> _instruments = new();
    private readonly object _gate = new();
    private int _runNumber;

    public Lab(LabConfig config, EmulatorLog? log = null)
    {
        Config = config;
        Log = log ?? new EmulatorLog();
        var bind = IPAddress.Parse(config.Bind);

        foreach (var item in config.Instruments)
        {
            if (string.IsNullOrWhiteSpace(item.Serial)) throw new ArgumentException("hay un equipo sin numero de serie");
            if (_instruments.Any(i => string.Equals(i.Serial, item.Serial, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"el numero de serie {item.Serial} esta repetido");

            if (PollModel.Find(item.Model) is { } poll)
                _instruments.Add(new PollInstrument(poll, item.Serial, item.Name, item.Port, bind, Log));
            else if (PushModel.Find(item.Model) is { } push)
                _instruments.Add(new PushInstrument(push, item.Serial, item.Name, config.CollectorHost, config.LimsUdpPort, Log));
            else if (PrintModel.Find(item.Model) is { } print)
                _instruments.Add(new PrintInstrument(print, item.Serial, item.Name, config.CollectorHost,
                    print.Raw ? config.RawPrintPort : config.PrintPort, Log));
            else
                throw new ArgumentException($"el equipo {item.Serial} tiene un modelo que el emulador no conoce: \"{item.Model}\". "
                    + $"Modelos: {string.Join(", ", KnownModels)}");
        }
    }

    public static IReadOnlyList<string> KnownModels { get; } =
    [
        "optidist", "optiflash", "optifuel", "optipmd", "opticpp", "optifzp", "optifpp", "optimpp", "optimvd",
        "optipmd-print", "opticpp-print", "optifzp-print", "optidist-print",
    ];

    public LabConfig Config { get; }
    public EmulatorLog Log { get; }
    public IReadOnlyList<IEmulatedInstrument> Instruments => _instruments;

    public IEmulatedInstrument? Find(string serial)
        => _instruments.FirstOrDefault(i => string.Equals(i.Serial, serial, StringComparison.OrdinalIgnoreCase));

    public async Task StartAsync()
    {
        foreach (var instrument in _instruments) await instrument.StartAsync();
    }

    // Un equipo termina un ensayo. Sin nombre de muestra se arma uno que no se repite:
    // EMU-0001, EMU-0002...
    public async Task<RunOutcome> FinishRunAsync(string serial, string? sampleId = null, CancellationToken ct = default)
    {
        var instrument = Find(serial);
        if (instrument is null) return new RunOutcome(false, $"no hay ningun equipo emulado con la serie {serial}");
        return await instrument.FinishRunAsync(NewRun(sampleId), ct);
    }

    // Un equipo entrega otra vez el resultado de su ultimo ensayo, sin cambiarle nada.
    // Sirve para ver que el programa lo reconoce como repetido y no lo guarda de nuevo.
    public async Task<RunOutcome> RepeatLastRunAsync(string serial, CancellationToken ct = default)
    {
        var instrument = Find(serial);
        if (instrument is null) return new RunOutcome(false, $"no hay ningun equipo emulado con la serie {serial}");
        return await instrument.RepeatLastRunAsync(ct);
    }

    // todos los equipos terminan un ensayo, uno despues del otro
    public async Task<IReadOnlyList<(string Serial, RunOutcome Outcome)>> FinishRunOnAllAsync(CancellationToken ct = default)
    {
        var outcomes = new List<(string, RunOutcome)>();
        foreach (var instrument in _instruments)
            outcomes.Add((instrument.Serial, await instrument.FinishRunAsync(NewRun(null), ct)));
        return outcomes;
    }

    public RunInfo NewRun(string? sampleId)
    {
        int number;
        lock (_gate) number = ++_runNumber;
        // el ensayo "duro" 25 minutos y termino recien. Sin segundos sueltos: hay equipos que
        // informan la hora al minuto.
        var now = DateTime.Now;
        var end = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, DateTimeKind.Unspecified);
        // cada ensayo empieza en un momento distinto aunque se pidan varios en el mismo minuto
        var start = end.AddMinutes(-25).AddSeconds(-(number % 60));
        var sample = string.IsNullOrWhiteSpace(sampleId) ? $"{Config.SamplePrefix}{number:D4}" : sampleId.Trim();
        return new RunInfo(number, sample, Config.Operator, start, end);
    }

    public async Task SetPowerAsync(string serial, bool on)
    {
        if (Find(serial) is { } instrument) await instrument.SetPowerAsync(on);
    }

    public IReadOnlyList<InstrumentSnapshot> Snapshot() => _instruments.Select(i => i.Snapshot()).ToList();

    public async ValueTask DisposeAsync()
    {
        foreach (var instrument in _instruments) await instrument.DisposeAsync();
    }
}

// lo que el panel muestra y lo que contesta la API del emulador
internal sealed record LabState(
    string CollectorHost,
    IReadOnlyList<InstrumentSnapshot> Instruments,
    IReadOnlyList<LogEntry> Log);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LabState))]
[JsonSerializable(typeof(RunOutcome))]
internal sealed partial class LabJson : JsonSerializerContext;
