using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Network.Poll;

// interpreta el XML de resultado que entrega un OptiDist cuando se le pregunta.
// Es un interprete mas: el conector por consulta trae el XML y el camino comun
// de las muestras lo guarda, igual que con los demas equipos.
public sealed class OptiDistResultInterpreter : IPollResultInterpreter
{
    private static readonly IReadOnlyDictionary<string, FieldMeta> Fields =
        new Dictionary<string, FieldMeta>(StringComparer.Ordinal);

    public string Id => "optidist-poll-builtin";
    public string DisplayName => "PAC OptiDist (por consulta)";
    public string Version => "0.1.0";
    public string Vendor => "PAC Collector";
    public IReadOnlyList<string> SupportedTypes => new[] { OptiDistProtocol.AnalyzerType };
    public IReadOnlyDictionary<string, FieldMeta> FieldDescriptions => Fields;
    public InstrumentTypePresentation Presentation => InstrumentTypePresentation.Distillation;

    public Sample ParseMessage(ReadOnlyMemory<byte> raw, string? sourceIp, DateTimeOffset receivedAt)
        => OptiDistProtocol.ParseResult(MessageText.Decode(raw.Span)).ToSample(sourceIp, receivedAt);
}
