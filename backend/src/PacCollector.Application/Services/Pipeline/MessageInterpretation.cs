using System.Text.Json;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.Services;

// En que termino el intento de interpretar un mensaje. Es una de tres cosas:
//   - Sample:        se interpreto; AnalyzerType es el tipo que declaraba el mensaje
//                    (en un informe impreso no viene: queda null y se toma el de la muestra)
//   - UnknownReason: no hay quien lo interprete (no se sabe de que equipo es, o no hay plugin)
//   - Failure:       habia plugin pero no pudo; FailureLabel dice con que nombre avisarlo
public sealed record Interpretation(
    Sample? Sample,
    string? AnalyzerType,
    string? UnknownReason = null,
    DomainException? Failure = null,
    string FailureLabel = "")
{
    public bool IsUnknown => UnknownReason is not null;
}

// PASOS 2 y 3 del camino de la muestra: buscar quien sabe interpretar el mensaje
// (el plugin) e interpretarlo. No guarda ni anota nada: solo devuelve que paso.
// Lo usan el camino normal y el de "volver a interpretar una muestra guardada".
public sealed class MessageInterpretation
{
    private readonly IPluginRegistry _plugins;

    public MessageInterpretation(IPluginRegistry plugins) => _plugins = plugins;

    // knownAnalyzerType: solo para un resultado pedido a un equipo (Poll). Ahi el tipo
    // no viene en el mensaje: lo sabe el conector por el catalogo.
    public Interpretation Interpret(
        RawMessageChannel channel,
        ReadOnlyMemory<byte> raw,
        string? knownAnalyzerType,
        string? sourceIp,
        DateTimeOffset receivedAt)
        => channel == RawMessageChannel.Print
            ? InterpretPrint(raw, sourceIp, receivedAt)
            : InterpretMessage(channel, raw, knownAnalyzerType, sourceIp, receivedAt);

    private Interpretation InterpretMessage(
        RawMessageChannel channel, ReadOnlyMemory<byte> raw, string? knownAnalyzerType, string? sourceIp, DateTimeOffset receivedAt)
    {
        var (interpreter, analyzerType, unknownReason) = channel == RawMessageChannel.Poll
            ? FindForType(knownAnalyzerType!)
            : FindForLimsMessage(raw);
        if (interpreter is null)
            return new Interpretation(null, analyzerType, UnknownReason: unknownReason);

        try
        {
            return new Interpretation(interpreter.ParseMessage(raw, sourceIp, receivedAt), analyzerType);
        }
        catch (DomainException e)
        {
            return new Interpretation(null, analyzerType, Failure: e, FailureLabel: analyzerType ?? "lims");
        }
    }

    // varios interpretes de impresion pueden reconocer el mismo informe: se prueba
    // cada uno en orden y se usa el primero que lo interpreta. Si ninguno puede,
    // queda el motivo del ultimo.
    private Interpretation InterpretPrint(ReadOnlyMemory<byte> raw, string? sourceIp, DateTimeOffset receivedAt)
    {
        var candidates = _plugins.FindPrintCandidates(raw);
        if (candidates.Count == 0)
            return new Interpretation(null, null, UnknownReason: "no print plugin matched");

        DomainException? last = null;
        foreach (var candidate in candidates)
        {
            try
            {
                return new Interpretation(candidate.ParsePrintMessage(raw, sourceIp, receivedAt), null);
            }
            catch (DomainException e)
            {
                last = e;
            }
        }
        return new Interpretation(null, null, Failure: last!, FailureLabel: "print");
    }

    private (IMessageInterpreter? Interpreter, string? AnalyzerType, string? Reason) FindForType(string analyzerType)
    {
        var interpreter = _plugins.FindForType(analyzerType);
        return interpreter is null
            ? (null, analyzerType, $"no plugin registered for AnalyzerType '{analyzerType}'")
            : (interpreter, analyzerType, null);
    }

    // un mensaje por red dice de que tipo de equipo es en su campo AnalyzerType
    private (IMessageInterpreter? Interpreter, string? AnalyzerType, string? Reason) FindForLimsMessage(ReadOnlyMemory<byte> raw)
    {
        var text = MessageText.Decode(raw.Span);

        string? analyzerType;
        try
        {
            using var doc = JsonDocument.Parse(text);
            analyzerType = doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("AnalyzerType", out var t)
                && t.ValueKind == JsonValueKind.String
                    ? t.GetString()?.Trim()
                    : null;
        }
        catch (JsonException) { return (null, null, "invalid JSON"); }

        if (string.IsNullOrEmpty(analyzerType))
            return (null, null, "missing AnalyzerType field");

        return FindForType(analyzerType);
    }
}
