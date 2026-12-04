using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Network.Poll;

// lo propio del OptiDist en la conexion por consulta. La lectura de sus XML
// (estado, resultado, curva) esta en OptiDistProtocol; aca solo se la presenta
// con la forma que espera el conector.
public sealed class OptiDistPollProtocol : IPollProtocol
{
    public string AnalyzerType => OptiDistProtocol.AnalyzerType;

    public string RootTag => "OptiDist";

    public string StatusRequest => OptiDistProtocol.PollStatusRequest;

    public string ResultRequest => OptiDistProtocol.ResultRequest;

    public PollStatusReading ReadStatus(string statusXml)
    {
        var status = OptiDistProtocol.ParseStatus(statusXml);
        // el OptiDist avisa "hay un resultado" con el primer bit de ulNewData
        // la firma del aviso: el numero de novedades y la muestra que el equipo tiene en pantalla
        return new PollStatusReading(status.SerialNumber, status.DistillationStatusText, status.HasNewResult,
            ResultMarker: $"{status.NewData}|{status.SampleNo}");
    }

    public string ReadSampleId(string resultXml) => OptiDistProtocol.ParseResult(resultXml).SampleNo;

    public IPollResultInterpreter CreateInterpreter() => new OptiDistResultInterpreter();
}
