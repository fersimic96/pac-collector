using FluentAssertions;
using PacCollector.Domain.Entities;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Domain.Tests.Entities;

public class SampleTests
{
    private static DateTimeOffset T0 => DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    private static Sample MakeSample() => new()
    {
        Uuid = "abc-123",
        Serial = AnalyzerSerial.Create("2125"),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = "29",
        Operator = "LUCAS",
        Program = "ASTM D7345#",
        StartAt = T0,
        EndAt = T0,
        Ibp = 142.7,
        Fbp = 366.9,
        Residue = 1.8,
        Recovery = 97.8,
        FbpVolume = 97.0,
        EndOfTest = true,
        AlarmBitmask = 0UL,
        Curve = DistillationCurve.Empty(),
        SourceIp = "192.168.50.10",
        ReceivedAt = T0,
        RawJson = "{}",
    };

    [Fact]
    public void ASample_CannotBeChangedAfterCreation_OnlyCopied()
    {
        var original = MakeSample();

        var copy = original with { SampleIdentifier = "30" };

        original.SampleIdentifier.Should().Be("29");
        copy.SampleIdentifier.Should().Be("30");
        copy.Serial.Should().Be(original.Serial);
    }

    [Fact]
    public void DistillationResults_LiveInTheirOwnObject()
    {
        var s = MakeSample();

        s.Distillation.Should().NotBeNull();
        s.Distillation!.Ibp.Should().Be(142.7);
        s.Ibp.Should().Be(142.7, "el atajo lee del mismo lugar");
    }

    [Fact]
    public void ASampleOfAnInstrumentThatDoesNotDistil_HasNoDistillationData()
    {
        var cloudPoint = new Sample
        {
            Serial = AnalyzerSerial.Create("8035"),
            AnalyzerType = "OptiCPP",
            ReceivedAt = T0,
            // un plugin que no destila puede pasar estos valores vacios sin crear el objeto
            Ibp = null,
            Curve = DistillationCurve.Empty(),
            Extra = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["CloudPoint"] = "-5,7" },
            Units = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["CloudPoint"] = "°C" },
        };

        cloudPoint.Distillation.Should().BeNull("antes llevaba IBP, FBP y curva aunque el equipo no destile");
        cloudPoint.Curve.IsEmpty.Should().BeTrue();
        cloudPoint.NumberOf("CloudPoint").Should().Be(-5.7);
        cloudPoint.NumberOf("NoEsta").Should().BeNull();
        cloudPoint.Units["CloudPoint"].Should().Be("°C");
    }

    [Fact]
    public void TheOriginalMessage_IsKeptApartFromTheResults()
    {
        var s = MakeSample() with { ContentHash = "abc", RawFormat = "xml" };

        s.Origin.RawText.Should().Be("{}");
        s.Origin.SourceIp.Should().Be("192.168.50.10");
        s.Origin.ContentHash.Should().Be("abc");
        s.Origin.RawFormat.Should().Be("xml");
    }

    [Fact]
    public void ToString_DoesNotDumpTheOriginalMessage()
        => (MakeSample() with { RawJson = "SECRETO" }).ToString().Should().Be("Sample 2125/29 (OptiPMD)");
}
