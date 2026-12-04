using System.Text;
using FluentAssertions;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Plugins;
using PacCollector.Infrastructure.Plugins.Builtin;

namespace PacCollector.Infrastructure.Tests.Plugins;

// el OptiFuel no manda "DataDictionary": manda un objeto de datos generales y una
// lista de resultados. La forma esta descrita en su especificacion, no en el codigo.
public class OptiFuelMessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 15, 12, 0, TimeSpan.Zero);

    // misma forma que un mensaje real del equipo, con datos inventados.
    // El simbolo de grado va como el byte 0xB0, igual que lo manda el equipo.
    private static byte[] Message(string serial = "99X-0001", string sampleId = "MUESTRA 1")
    {
        var json = "{\"AnalyzerType\":\"OptiFuel\",\"MetadataLst\":{\"InstrumentName\":\"LAB\",\"InstrumentSN\":\"" + serial
            + "\",\"LimsID\":\"L-1\",\"SampleID\":\"" + sampleId
            + "\",\"StartTime\":\"2026-11-20T12:11:40\",\"Operator\":\"OPER\",\"FuelType\":\"Gasoline\"},"
            + "\"DataLst\":[{\"Label\":\"RON\",\"Unit\":\"\",\"Value\":\"89.0\"},"
            + "{\"Label\":\"Benzene\",\"Unit\":\"%v\",\"Value\":\"0.04\"},"
            + "{\"Label\":\"IBP\",\"Unit\":\"°C\",\"Value\":\"31\"},"
            + "{\"Label\":\"FBP\",\"Unit\":\"°C\",\"Value\":\"178\"},"
            + "{\"Label\":\"Density\",\"Unit\":\"kg/m³\",\"Value\":\"654.9\"},"
            + "{\"Label\":\"VocSeason\",\"Unit\":\"\",\"Value\":\"\"}]}";
        return Encoding.Latin1.GetBytes(json);
    }

    private static PacFamilyPlugin Plugin() => new(BuiltinSpecs.ForType("OptiFuel"));

    [Fact]
    public void Spec_DeclaresTheListLayout()
    {
        BuiltinSpecs.ForType("OptiFuel").Message.IsLabelValueList.Should().BeTrue();
        BuiltinSpecs.ForType("OptiPMD").Message.IsLabelValueList.Should().BeFalse("los Opti clasicos siguen con DataDictionary");
    }

    [Fact]
    public void ParsesMetadataAndResults()
    {
        var s = Plugin().ParseMessage(Message(), "192.168.1.17", Now);

        s.AnalyzerType.Should().Be("OptiFuel");
        s.Serial.AsString.Should().Be("99X-0001");
        s.SampleIdentifier.Should().Be("MUESTRA 1");
        s.Operator.Should().Be("OPER");
        s.Program.Should().Be("Gasoline");
        s.StartAt!.Value.DateTime.Should().Be(new DateTime(2026, 11, 20, 12, 11, 40));
        s.Ibp.Should().Be(31);
        s.Fbp.Should().Be(178);
        s.Extra["RON"].Should().Be("89.0");
        s.Extra["Benzene"].Should().Be("0.04");
        s.Extra["Density"].Should().Be("654.9");
        s.Extra["VocSeason"].Should().Be("");
        s.Extra["InstrumentName"].Should().Be("LAB");
        s.Extra["LimsID"].Should().Be("L-1");
        s.Extra.Should().NotContainKey("InstrumentSN");
        s.SourceIp.Should().Be("192.168.1.17");
        s.RawJson.Should().Contain("°C", "el simbolo de grado se lee bien aunque no venga en UTF-8");
    }

    [Fact]
    public void FieldDescriptions_CoverTheRealLabelsWithUnits()
    {
        var fields = Plugin().FieldDescriptions;
        fields["RON"].Unit.Should().Be("");
        fields["Total Aromatics"].Unit.Should().Be("%v");
        fields["DVPE"].Unit.Should().Be("kPa");
        fields["Density"].Unit.Should().Be("kg/m³");
    }

    [Theory]
    [InlineData("{\"AnalyzerType\":\"OptiFuel\",\"DataLst\":[]}", "MetadataLst")]
    [InlineData("{\"AnalyzerType\":\"OptiFuel\",\"MetadataLst\":{\"InstrumentSN\":\"1\"}}", "DataLst")]
    [InlineData("{\"AnalyzerType\":\"OptiFuel\",\"MetadataLst\":{\"SampleID\":\"x\"},\"DataLst\":[]}", "InstrumentSN")]
    public void IncompleteMessage_IsRejectedSayingWhatIsMissing(string json, string missing)
    {
        var act = () => Plugin().ParseMessage(Encoding.UTF8.GetBytes(json), null, Now);

        act.Should().Throw<MalformedMessageException>().WithMessage($"*{missing}*");
    }

    [Fact]
    public void ClassicOpti_StillParsesItsDataDictionary()
    {
        var raw = Encoding.UTF8.GetBytes(
            "{\"AnalyzerType\":\"OptiPMD\",\"DataDictionary\":{\"AnalyzerSerialNumber\":\"2125\",\"SampleIdentifier\":\"29\",\"IBP\":\" 142.7\"}}");

        var s = new PacFamilyPlugin(BuiltinSpecs.ForType("OptiPMD")).ParseMessage(raw, null, Now);

        s.Serial.AsString.Should().Be("2125");
        s.Ibp.Should().Be(142.7);
    }
}

public class PluginRegistryInterpreterTests
{
    [Fact]
    public void FindForType_ReturnsAMessageInterpreter_ForEveryBuiltinType()
    {
        var registry = PluginRegistryImpl.LoadBuiltin();

        foreach (var type in new[] { "OptiPMD", "OptiCPP", "OptiFPP", "OptiFZP", "OptiMPP", "OptiMVD", "OptiFuel" })
            registry.FindForType(type).Should().NotBeNull($"hay interprete para {type}");
        registry.FindForType("OptiInexistente").Should().BeNull();
        registry.LoadWarnings.Should().BeEmpty();
    }

    [Fact]
    public void FindPrintCandidates_ReturnsNothingForUnknownContent()
    {
        var registry = PluginRegistryImpl.LoadBuiltin();

        registry.FindPrintCandidates(Encoding.UTF8.GetBytes("un texto cualquiera")).Should().BeEmpty();
    }

    [Fact]
    public void TwoPluginsForTheSameType_FirstWins_AndAWarningIsLeft()
    {
        var first = new PacFamilyPlugin(new PacInstrumentSpec("a", "A", "OptiX", "v", "1", Array.Empty<PacFieldSpec>()));
        var second = new PacFamilyPlugin(new PacInstrumentSpec("b", "B", "OptiX", "v", "1", Array.Empty<PacFieldSpec>()));

        var registry = new PluginRegistryImpl(new IInstrumentPlugin[] { first, second });

        registry.FindForType("OptiX")!.Id.Should().Be("a");
        registry.LoadWarnings.Should().ContainSingle().Which.Should().Contain("OptiX").And.Contain("b");
    }
}

public class MessageFramingScannerTests
{
    private static int? CloseIndex(string text)
    {
        var scanner = new PacCollector.Infrastructure.Network.MessageFraming.JsonObjectScanner();
        var bytes = Encoding.UTF8.GetBytes(text);
        for (var i = 0; i < bytes.Length; i++)
            if (scanner.Feed(bytes[i])) return i;
        return null;
    }

    [Theory]
    [InlineData("{}", 1)]
    [InlineData("  {\"a\":1}", 8)]
    [InlineData("{\"a\":{\"b\":[1,2]}}resto", 16)]
    [InlineData("{\"a\":\"llave } adentro de un texto\"}", 34)]
    [InlineData("{\"a\":\"comilla \\\" y llave }\"}", 27)]
    public void DetectsWhereTheObjectCloses(string text, int expected)
        => CloseIndex(text).Should().Be(expected);

    [Theory]
    [InlineData("{\"a\":1")]
    [InlineData("{\"a\":\"sin cerrar }")]
    [InlineData("texto que no es JSON }")]
    [InlineData("")]
    public void IncompleteOrNotJson_NeverCloses(string text)
        => CloseIndex(text).Should().BeNull();
}
