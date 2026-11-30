using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Domain.Corrections;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.Tests.Services;

// el paso de correccion del camino de la muestra, solo. Los factores son inventados.
public class CorrectionStepTests
{
    private readonly ICorrectionRuleStore _store = Substitute.For<ICorrectionRuleStore>();

    private static CorrectionRuleSet Rules(decimal slope = 1.01m, bool enabled = true, int version = 1) => new()
    {
        AnalyzerType = "OptiFuel",
        Enabled = enabled,
        Version = version,
        Points = [new SamplePointDefinition("PB11", ["PB11"]), new SamplePointDefinition("TK112", ["TK112"])],
        Rules = [new CorrectionRule("RON", ["PB11", "TK112"], slope, 0m, 1)],
    };

    private static Sample NewSample(string sampleId, string ron = "89.0") => new()
    {
        Uuid = "u-1",
        Serial = AnalyzerSerial.Create("23I-0256"),
        AnalyzerType = "OptiFuel",
        SampleIdentifier = sampleId,
        ReceivedAt = new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero),
        Curve = DistillationCurve.Empty(),
        Extra = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["RON"] = ron },
    };

    private CorrectionStep Sut() => new(_store);

    [Fact]
    public void WithoutARuleStore_TheSampleIsLeftAlone()
    {
        new CorrectionStep(null).Apply(NewSample("PB11")).Correction.Should().BeNull();
    }

    [Fact]
    public void ATypeWithoutRules_OrWithRulesSwitchedOff_IsLeftAlone()
    {
        _store.Current("OptiFuel").Returns((CorrectionRuleSet?)null);
        Sut().Apply(NewSample("PB11")).Correction.Should().BeNull();

        _store.Current("OptiFuel").Returns(Rules(enabled: false));
        Sut().Apply(NewSample("PB11")).Correction.Should().BeNull();
    }

    [Fact]
    public void ActiveRules_LeaveTheCorrectionOnTheSample_WithoutTouchingItsValues()
    {
        _store.Current("OptiFuel").Returns(Rules());

        var sample = Sut().Apply(NewSample("PB11"));

        sample.Extra["RON"].Should().Be("89.0");
        sample.Correction!.Applied.Single().CorrectedText.Should().Be("89.9");
        sample.IsHeldFromExport.Should().BeFalse();
    }

    [Fact]
    public void ApplyingTwice_GivesTheSame()
    {
        _store.Current("OptiFuel").Returns(Rules());

        var twice = Sut().Apply(Sut().Apply(NewSample("PB11")));

        twice.Correction!.Applied.Single().CorrectedText.Should().Be("89.9");
    }

    // ── una muestra guardada que se vuelve a armar desde su mensaje ─────────

    [Fact]
    public void Carry_KeepsTheStoredCorrection_WhenTheInstrumentValuesAreTheSame()
    {
        _store.Current("OptiFuel").Returns(Rules());
        var stored = Sut().Apply(NewSample("PB11"));
        _store.Current("OptiFuel").Returns(Rules(slope: 2m, version: 2));   // despues cambio el factor

        var rebuilt = Sut().Carry(stored, NewSample("PB11"));

        rebuilt.Correction.Should().BeSameAs(stored.Correction, "lo ya informado no cambia porque cambie un factor");
    }

    [Fact]
    public void Carry_Recalculates_WhenAnInstrumentValueChanged_KeepingThePointAssignedByHand()
    {
        _store.Current("OptiFuel").Returns(Rules());
        var stored = Sut().Apply(NewSample("PB1l"), assignedPoint: "TK112");
        stored.Correction!.AssignedByHand.Should().BeTrue();

        var rebuilt = Sut().Carry(stored, NewSample("PB1l", ron: "90.0"));

        rebuilt.Correction!.Status.Should().Be(CorrectionStatus.Corrected);
        rebuilt.Correction.SamplePoint.Should().Be("TK112");
        rebuilt.Correction.AssignedByHand.Should().BeTrue();
        rebuilt.Correction.Applied.Single().CorrectedText.Should().Be("90.9");
    }

    [Fact]
    public void Carry_DoesNotAddACorrection_ToASampleFromBeforeTheRules()
    {
        _store.Current("OptiFuel").Returns(Rules());

        var rebuilt = Sut().Carry(NewSample("PB11"), NewSample("PB11"));

        rebuilt.Correction.Should().BeNull("una muestra anterior a las reglas queda como estaba");
    }
}
