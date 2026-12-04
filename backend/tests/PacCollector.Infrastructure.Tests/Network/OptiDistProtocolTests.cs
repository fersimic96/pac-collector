using System.Text;
using FluentAssertions;
using PacCollector.Domain.Errors;
using PacCollector.Infrastructure.Network.Poll;

namespace PacCollector.Infrastructure.Tests.Plugins;

public class OptiDistProtocolTests
{
    private static string Fixture(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void RequestsTienenLosBytesExactosDelProtocolo()
    {
        Encoding.UTF8.GetByteCount(OptiDistProtocol.PollStatusRequest).Should().Be(143);
        Encoding.UTF8.GetByteCount(OptiDistProtocol.ResultRequest).Should().Be(139);

        OptiDistProtocol.PollStatusRequest.Should().Contain("<argument>PollStatus</argument>");
        OptiDistProtocol.ResultRequest.Should().Contain("<argument>Result</argument>");
        OptiDistProtocol.PollStatusRequest.Should().StartWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
    }

    [Fact]
    public void ParseaEstadoYDetectaResultadoPendiente()
    {
        var status = OptiDistProtocol.ParseStatus(Fixture("optidist-status.xml"));

        status.SerialNumber.Should().Be("15003");
        status.InstrumentName.Should().Be("15003");
        status.ProtocolVersion.Should().Be("1.0");
        status.NewData.Should().Be(1UL);
        status.HasNewResult.Should().BeTrue();
        status.DistillationStatus.Should().Be(0);
        status.SampleNo.Should().Be("TEST-001");
        status.Operator.Should().Be("OPERADOR");
        status.ProductName.Should().Be("PRODUCTO");
        status.TemperatureUnitText.Should().Be("C");
        status.PressureUnitText.Should().Be("kPa");

        status.ActVolume.Should().BeApproximately(104.67, 0.001);   // 10467 * 0.01
        status.VaporTmpC.Should().BeApproximately(29.490, 0.001);  // 29490 * 0.001
        status.SampleTmpC.Should().BeNull();                        // -2147483648 = sin dato
    }

    [Fact]
    public void ParseaResultadoCompletoDelTemplate()
    {
        var xml = Fixture("optidist-result.xml");
        var result = OptiDistProtocol.ParseResult(xml);

        result.SerialNumber.Should().Be("00001");
        result.InstrumentName.Should().Be("Template");
        result.SampleNo.Should().Be("TemplateResult");
        result.Operator.Should().Be("PAC");
        result.StandardName.Should().Be("ASTM D 86 - G2");
        result.ProfileName.Should().Be("NAPH");
        result.EndType.Should().Be(2.0);
        result.EndOfTest.Should().BeTrue();

        result.Recovery.Should().BeApproximately(97.3, 0.001);
        result.Residue.Should().BeApproximately(1.0, 0.001);
        result.Loss.Should().BeApproximately(1.7, 0.001);
        result.FbpVapTemp.Should().BeApproximately(148.628, 0.001);
        result.FbpVolume.Should().BeApproximately(97.1, 0.001);
        result.IbpObserved.Should().BeApproximately(100.073, 0.001);

        result.StartAt.Should().NotBeNull();
        result.EndAt.Should().NotBeNull();
        result.EndAt.Should().BeAfter(result.StartAt!.Value);

        result.Curve.Should().NotBeEmpty();
        result.Curve.Count.Should().BeGreaterThan(90);
        result.Curve[0].PctRecovered.Should().Be(0);
        result.Curve[0].TemperatureC.Should().BeApproximately(100.073, 0.001);

        result.Extra.Should().ContainKey("CommonResultData.chSerialNumber")
            .WhoseValue.Should().Be("00001");
        result.Extra.Should().ContainKey("Product.chProfileName")
            .WhoseValue.Should().Be("NAPH");
    }

    [Fact]
    public void ConvierteElResultadoEnSampleDelPipeline()
    {
        var xml = Fixture("optidist-result.xml");
        var result = OptiDistProtocol.ParseResult(xml);
        var receivedAt = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        var sample = result.ToSample("192.168.1.113", receivedAt);

        sample.AnalyzerType.Should().Be("OptiDist");
        sample.Serial.AsString.Should().Be("00001");
        sample.SampleIdentifier.Should().Be("TemplateResult");
        sample.Operator.Should().Be("PAC");
        sample.Program.Should().Be("ASTM D 86 - G2");
        sample.Ibp.Should().BeApproximately(100.073, 0.001);
        sample.Fbp.Should().BeApproximately(148.628, 0.001);
        sample.Residue.Should().BeApproximately(1.0, 0.001);
        sample.Recovery.Should().BeApproximately(97.3, 0.001);
        sample.FbpVolume.Should().BeApproximately(97.1, 0.001);
        sample.EndOfTest.Should().BeTrue();
        sample.Curve.Points.Should().NotBeEmpty();
        sample.SourceIp.Should().Be("192.168.1.113");
        sample.ReceivedAt.Should().Be(receivedAt);
        sample.RawJson.Should().Be(xml);
        sample.RawFormat.Should().Be("xml");
        sample.Extra.Should().ContainKey("CommonResultData.chSerialNumber");
    }

    [Fact]
    public void UnValorSinDatoQuedaEnNull()
    {
        var xml = Fixture("optidist-result.xml")
            .Replace("<lRecovery>97300</lRecovery>", "<lRecovery>-2147483648</lRecovery>");

        var result = OptiDistProtocol.ParseResult(xml);

        result.Recovery.Should().BeNull();
    }

    [Fact]
    public void LeeLasListasDeValoresConSuNombreYSinDividir()
    {
        var arrays = OptiDistProtocol.ReadArrays(Fixture("optidist-result.xml"));

        // la curva corregida: 101 posiciones (0 a 100 % recuperado), en milesimas de grado
        var corrected = arrays["DistData.alVapTempCorrected_bin"];
        corrected.Should().HaveCount(101);
        corrected[0].Should().Be(100851);
        corrected[5].Should().Be(104430);
        // las tres ultimas posiciones no tienen dato
        corrected[98].Should().BeNull();
        corrected[100].Should().BeNull();

        // la del calentador viene en decimas, y marca "sin dato" con otro numero (32768)
        var heater = arrays["DistData.anHeatTemp_bin"];
        heater[0].Should().Be(5244);
        heater[100].Should().BeNull();

        arrays["SpecPointResults.alResultTempSpeclimitBarom_bin"][0].Should().Be(700);
        arrays.Keys.Should().OnlyContain(name => name.EndsWith("_bin"));
    }

    [Fact]
    public void XmlInvalidoLanzaMalformed()
    {
        Action act = () => OptiDistProtocol.ParseStatus("<OptiDist><PollStatus>");

        act.Should().Throw<MalformedMessageException>();
    }

    [Fact]
    public void ResultadoSinSerialLanzaMalformed()
    {
        var xml = Fixture("optidist-result.xml")
            .Replace("<chSerialNumber>00001</chSerialNumber>", "<chSerialNumber></chSerialNumber>");

        Action act = () => OptiDistProtocol.ParseResult(xml);

        act.Should().Throw<MalformedMessageException>()
            .WithMessage("*chSerialNumber*");
    }
}
