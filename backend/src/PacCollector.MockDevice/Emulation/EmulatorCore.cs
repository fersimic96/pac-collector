using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace PacCollector.MockDevice.Emulation;

// PIEZAS COMUNES DEL EMULADOR.
//
// El emulador hace de EQUIPO: habla con PAC Collector igual que un equipo real, para
// poder probar el programa sin ir al laboratorio. Cada equipo emulado esta armado con
// un mensaje real de ese equipo (carpeta Templates), al que se le cambian la serie, la
// muestra, el operador y las horas en cada ensayo.

// un ensayo que el equipo emulado "termina"
internal sealed record RunInfo(
    // numero de ensayo dentro del emulador (1, 2, 3...)
    int Number,
    string SampleId,
    string Operator,
    // hora de inicio y de fin en el reloj del equipo (hora local, sin zona)
    DateTime Start,
    DateTime End);

// que paso al terminar un ensayo
internal sealed record RunOutcome(bool Ok, string Detail);

// una linea del registro del emulador
internal sealed record LogEntry(long Id, DateTimeOffset At, string Serial, string Text);

// el registro de lo que va pasando: se ve en la consola y en el panel
internal sealed class EmulatorLog
{
    private const int Keep = 500;
    private readonly List<LogEntry> _entries = new();
    private long _nextId = 1;

    // adonde se escribe ademas cada linea (la consola). null = a ningun lado.
    public Action<string>? Sink { get; init; }

    public void Add(string serial, string text)
    {
        LogEntry entry;
        lock (_entries)
        {
            entry = new LogEntry(_nextId++, DateTimeOffset.Now, serial, text);
            _entries.Add(entry);
            if (_entries.Count > Keep) _entries.RemoveRange(0, _entries.Count - Keep);
        }
        Sink?.Invoke($"{entry.At:HH:mm:ss} [{serial}] {text}");
    }

    public IReadOnlyList<LogEntry> After(long id)
    {
        lock (_entries) return _entries.Where(e => e.Id > id).ToList();
    }

    public IReadOnlyList<LogEntry> All() => After(0);
}

// lo que se sabe de un equipo emulado en este momento
internal sealed record InstrumentSnapshot(
    string Serial,
    string Model,
    string Name,
    // "consulta" (el programa le pregunta), "envio" (manda solo por red) o "impresion"
    string Kind,
    // puerto donde atiende, si es por consulta
    int? Port,
    bool PoweredOn,
    // resultados que el equipo todavia no dio por entregados
    int Waiting,
    int RunsFinished,
    string? LastSample,
    // pedidos recibidos del programa (solo equipos por consulta)
    int StatusRequests,
    int ResultRequests,
    int AckRequests,
    int UnknownRequests,
    string? LastError,
    // solo el OptiFlash: espera la confirmacion de cada resultado
    bool NeedsAck = false,
    // fallas simuladas de la confirmacion
    bool IgnoresAck = false,
    bool SilentOnAck = false,
    // veces que el equipo volvio a entregar un resultado que ya habia entregado
    int Repeats = 0);

internal interface IEmulatedInstrument : IAsyncDisposable
{
    string Serial { get; }
    string Model { get; }
    string Name { get; }
    // el tipo de equipo como lo conoce el programa: OptiDist, OptiFlash, OptiFuel...
    string AnalyzerType { get; }

    // enciende el equipo (los que atienden un puerto empiezan a atender)
    Task StartAsync();

    // apaga o enciende el equipo, como si se lo desenchufara
    Task SetPowerAsync(bool on);

    // el equipo termina un ensayo: deja el resultado listo o lo manda, segun el tipo
    Task<RunOutcome> FinishRunAsync(RunInfo run, CancellationToken ct);

    // PARA PROBAR REPETIDOS. El equipo entrega otra vez el resultado de su ultimo ensayo,
    // igual byte por byte. El programa tiene que reconocerlo y no guardarlo de nuevo.
    Task<RunOutcome> RepeatLastRunAsync(CancellationToken ct);

    InstrumentSnapshot Snapshot();
}

// los mensajes reales que usa el emulador como molde
internal static class Templates
{
    // Se leen como Latin-1: asi cada byte del mensaje real se conserva tal cual, tambien
    // los que no son UTF-8 valido (el signo de grado que mandan el OptiFlash y el OptiFuel).
    public static string Text(string name) => Encoding.Latin1.GetString(Bytes(name));

    public static byte[] Bytes(string name)
    {
        var resource = $"PacCollector.MockDevice.Templates.{name}";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"falta el molde {name} dentro del emulador");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}

// cambios de texto sobre un mensaje molde
internal static partial class Patch
{
    // cambia el contenido de TODAS las etiquetas <tag>...</tag> del XML
    public static string Tag(string xml, string tag, string value)
    {
        var pattern = new Regex($"<{Regex.Escape(tag)}>[^<]*</{Regex.Escape(tag)}>");
        if (!pattern.IsMatch(xml))
            throw new InvalidOperationException($"el molde no tiene la etiqueta <{tag}>");
        var replacement = $"<{tag}>{Xml(value)}</{tag}>";
        return pattern.Replace(xml, _ => replacement);
    }

    // cambia el valor de texto de "clave":"valor" en un JSON, sin tocar nada mas
    public static string JsonString(string json, string key, string value)
    {
        var pattern = new Regex($"\"{Regex.Escape(key)}\"\\s*:\\s*\"(?:[^\"\\\\]|\\\\.)*\"");
        if (!pattern.IsMatch(json))
            throw new InvalidOperationException($"el molde no tiene el campo \"{key}\"");
        var replacement = $"\"{key}\":\"{Json(value)}\"";
        return pattern.Replace(json, _ => replacement, 1);
    }

    public static string Xml(string value)
        => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static string Json(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c < 0x20) sb.Append(' ');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // Los equipos PAC cuentan las horas en segundos desde el 1/1/1970 EN SU RELOJ, que
    // marca la hora local del laboratorio (no UTC).
    public static long DeviceSeconds(DateTime local)
        => (long)(local - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)).TotalSeconds;
}
