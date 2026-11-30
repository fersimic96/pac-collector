using FluentAssertions;
using PacCollector.Domain.Corrections;
using PacCollector.Domain.Entities;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Domain.Tests.Corrections;

// La correccion de valores por analito y punto de muestreo (Planificaciones.md,
// seccion 1). LOS FACTORES DE ESTOS TESTS SON INVENTADOS: los reales salen del
// script del laboratorio. Lo que se prueba es el mecanismo.
public class CorrectionTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    private static CorrectionRuleSet Rules(MissingRulePolicy policy = MissingRulePolicy.Hold) => new()
    {
        AnalyzerType = "OptiFuel",
        Enabled = true,
        Version = 7,
        Points =
        [
            new SamplePointDefinition("PB11", ["PB11"]),
            new SamplePointDefinition("TK109", ["TK109", "109"]),
            new SamplePointDefinition("TK110", ["TK110", "110"]),
            new SamplePointDefinition("TK111", ["TK111", "111"]),
            new SamplePointDefinition("TK112", ["TK112", "112"]),
        ],
        Groups = new Dictionary<string, IReadOnlyList<string>> { ["TANQUES"] = ["TK109", "TK110", "TK111", "TK112"] },
        Rules =
        [
            new CorrectionRule("RON", ["PB11"], 1.01m, 0m, 1),
            new CorrectionRule("RON", ["@TANQUES"], 0.99m, 0m, 1),
            new CorrectionRule("MON", ["@TANQUES"], 1.02m, -0.5m),
        ],
        IgnoreSampleIds = ["TestSampleID"],
        WhenAnalyteHasNoRule = policy,
    };

    private static Sample Sample(string sampleId, params (string Key, string Value)[] values)
    {
        var extra = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in values) extra[key] = value;
        return new Sample
        {
            Serial = AnalyzerSerial.Create("23I-0256"),
            AnalyzerType = "OptiFuel",
            SampleIdentifier = sampleId,
            ReceivedAt = T0,
            Curve = DistillationCurve.Empty(),
            Extra = extra,
        };
    }

    // ── el punto de muestreo ────────────────────────────────────────────────

    [Theory]
    // los identificadores que cargaron los operadores en los ensayos reales
    [InlineData("TK112", "TK112")]
    [InlineData("tk 111 alc", "TK111")]
    [InlineData("TK 109ALC", "TK109")]
    [InlineData("112 alc", "TK112")]
    // las variantes que nombra la especificacion
    [InlineData("PB11", "PB11")]
    [InlineData("pb11", "PB11")]
    [InlineData("PB-11", "PB11")]
    [InlineData("PB 11", "PB11")]
    [InlineData("  Pb_11  ", "PB11")]
    [InlineData("20.11 TK 110", "TK110")]
    [InlineData("tk111alc", "TK111")]
    [InlineData("112alc", "TK112")]
    public void TheSamplePoint_IsRecognised_HoweverItWasTyped(string typed, string expected)
    {
        SamplePointMatcher.Match(typed, Rules().Points).PointId.Should().Be(expected);
    }

    [Theory]
    [InlineData("IS4 20.11")]   // un ensayo real: no es ninguno de los puntos
    [InlineData("PB1l")]        // error de tipeo: ele en vez de uno
    [InlineData("PB111")]       // un digito de mas: no es PB11, y tampoco el tanque "111"
    [InlineData("X112")]        // un nombre no empieza en el medio de una palabra
    [InlineData("TK1120")]
    [InlineData("TK 1 12")]     // dos numeros sueltos no se pegan: no es TK112
    [InlineData("1.09")]        // un decimal no es el tanque 109
    [InlineData("11/2")]        // una fecha no es el tanque 112
    [InlineData("")]
    [InlineData(null)]
    public void WhatIsNotAKnownPoint_IsNotGuessed(string? typed)
    {
        var match = SamplePointMatcher.Match(typed, Rules().Points);

        match.IsUnique.Should().BeFalse();
        match.PointId.Should().BeNull();
    }

    [Fact]
    public void ATextThatNamesTwoPoints_IsAmbiguous()
    {
        var match = SamplePointMatcher.Match("PB11 / TK112", Rules().Points);

        match.IsAmbiguous.Should().BeTrue();
        match.PointIds.Should().BeEquivalentTo(["PB11", "TK112"]);
    }

    // ── el calculo ──────────────────────────────────────────────────────────

    [Fact]
    public void ASimpleFactor()
    {
        var result = CorrectionEngine.Evaluate(Sample("PB11", ("RON", "89.0")), Rules());

        result.Status.Should().Be(CorrectionStatus.Corrected);
        result.SamplePoint.Should().Be("PB11");
        result.RuleSetVersion.Should().Be(7);
        var ron = result.Applied.Should().ContainSingle().Subject;
        ron.OriginalText.Should().Be("89.0");
        ron.Corrected.Should().Be(89.9m, "89,0 × 1,01 = 89,89, con un decimal");
        ron.CorrectedText.Should().Be("89.9");
        ron.Slope.Should().Be(1.01m);
    }

    [Fact]
    public void AStraightLine_AndTheDecimalsOfTheInstrumentValue()
    {
        var result = CorrectionEngine.Evaluate(Sample("TK112", ("RON", "89.0"), ("MON", "83.4")), Rules());

        var mon = result.Applied.Single(a => a.Analyte == "MON");
        mon.CorrectedText.Should().Be("84.6", "83,4 × 1,02 − 0,5 = 84,568; la regla no fija decimales y el valor traía uno");
        mon.Intercept.Should().Be(-0.5m);
        result.Applied.Single(a => a.Analyte == "RON").CorrectedText.Should().Be("88.1", "los tanques usan otro factor que PB11");
    }

    [Fact]
    public void HalvesRoundAwayFromZero()
    {
        var rules = Rules() with { Rules = [new CorrectionRule("RON", ["PB11"], 1m, 0m, 1)] };

        var result = CorrectionEngine.Evaluate(Sample("PB11", ("RON", "0.25")), rules);

        result.Applied.Single().CorrectedText.Should().Be("0.3", "el redondeo del banquero daría 0,2");
    }

    [Fact]
    public void TheArithmeticIsDecimal_NotFloatingPoint()
    {
        var rules = Rules() with { Rules = [new CorrectionRule("RON", ["PB11"], 1.1m, 0m, 10)] };

        var result = CorrectionEngine.Evaluate(Sample("PB11", ("RON", "1.1")), rules);

        result.Applied.Single().CorrectedText.Should().Be("1.2100000000", "en punto flotante daría 1.2100000000000002");
    }

    [Fact]
    public void ADecimalComma_IsRead()
    {
        var result = CorrectionEngine.Evaluate(Sample("PB11", ("RON", "89,0")), Rules());

        result.Applied.Single().Corrected.Should().Be(89.9m);
    }

    [Fact]
    public void AnEmptyValue_HasNothingToCorrect()
    {
        var result = CorrectionEngine.Evaluate(Sample("PB11", ("RON", "")), Rules());

        result.Status.Should().Be(CorrectionStatus.Corrected);
        result.Applied.Should().BeEmpty();
    }

    [Fact]
    public void AValueThatIsNotANumber_AndHasARule_HoldsTheSample()
    {
        var result = CorrectionEngine.Evaluate(Sample("PB11", ("RON", "n/d")), Rules());

        result.Status.Should().Be(CorrectionStatus.Held);
        result.Reason.Should().Contain("RON").And.Contain("n/d");
        result.Applied.Should().BeEmpty("no sale una corrección a medias");
    }

    // ── cuando se retiene ───────────────────────────────────────────────────

    [Fact]
    public void AnUnknownSamplePoint_HoldsTheSample_WithTheTextAsTyped()
    {
        var result = CorrectionEngine.Evaluate(Sample("PB1l", ("RON", "89.0")), Rules());

        result.Status.Should().Be(CorrectionStatus.Held);
        result.BlocksExport.Should().BeTrue();
        result.SamplePoint.Should().BeNull();
        result.SamplePointText.Should().Be("PB1l");
        result.Reason.Should().Contain("PB1l");
    }

    [Fact]
    public void AnAmbiguousSamplePoint_HoldsTheSample()
    {
        var result = CorrectionEngine.Evaluate(Sample("PB11 / TK112", ("RON", "89.0")), Rules());

        result.Status.Should().Be(CorrectionStatus.Held);
        result.Reason.Should().Contain("PB11").And.Contain("TK112");
    }

    [Fact]
    public void AnAnalyteWithoutARuleForThatPoint_Holds_OrPasses_AsTheLabDecides()
    {
        // MON lleva correccion en los tanques pero no tiene regla para PB11
        var sample = Sample("PB11", ("RON", "89.0"), ("MON", "83.4"));

        var held = CorrectionEngine.Evaluate(sample, Rules(MissingRulePolicy.Hold));
        held.Status.Should().Be(CorrectionStatus.Held);
        held.Reason.Should().Contain("MON").And.Contain("PB11");

        var passed = CorrectionEngine.Evaluate(sample, Rules(MissingRulePolicy.PassThrough));
        passed.Status.Should().Be(CorrectionStatus.Corrected);
        passed.Applied.Select(a => a.Analyte).Should().Equal("RON");
    }

    [Fact]
    public void WhatNoRuleNames_DoesNotHoldTheSample()
    {
        // la densidad y el nombre del equipo no llevan correccion en ningun punto
        var result = CorrectionEngine.Evaluate(
            Sample("PB11", ("RON", "89.0"), ("Density", "654.9"), ("InstrumentName", "YPF CILC")), Rules());

        result.Status.Should().Be(CorrectionStatus.Corrected);
        result.Applied.Select(a => a.Analyte).Should().Equal("RON");
    }

    [Fact]
    public void TheInstrumentTestMessage_IsExcluded_NotCorrected()
    {
        var result = CorrectionEngine.Evaluate(Sample("TestSampleID", ("RON", "0.0")), Rules());

        result.Status.Should().Be(CorrectionStatus.Excluded);
        result.BlocksExport.Should().BeTrue("un mensaje de prueba no tiene que llegar al LIMS");
        result.Applied.Should().BeEmpty();
    }

    [Fact]
    public void ThePointCanComeFromAnotherField()
    {
        var rules = Rules() with { SamplePointField = "LimsID" };

        var result = CorrectionEngine.Evaluate(Sample("cualquier cosa", ("RON", "89.0"), ("LimsID", "pb 11")), rules);

        result.SamplePoint.Should().Be("PB11");
        result.SamplePointText.Should().Be("pb 11");
    }

    // ── el punto asignado a mano ────────────────────────────────────────────

    [Fact]
    public void APointAssignedByHand_IsUsedInsteadOfTheText()
    {
        var result = CorrectionEngine.Evaluate(Sample("PB1l", ("RON", "89.0")), Rules(), assignedPoint: "pb11");

        result.Status.Should().Be(CorrectionStatus.Corrected);
        result.SamplePoint.Should().Be("PB11");
        result.AssignedByHand.Should().BeTrue();
        result.SamplePointText.Should().Be("PB1l", "queda a la vista lo que había escrito el operador");
    }

    [Fact]
    public void AnAssignedPointThatDoesNotExist_Holds()
    {
        var result = CorrectionEngine.Evaluate(Sample("PB1l", ("RON", "89.0")), Rules(), assignedPoint: "PB99");

        result.Status.Should().Be(CorrectionStatus.Held);
        result.Reason.Should().Contain("PB99");
    }

    // ── el valor del equipo no se toca, y no se corrige dos veces ───────────

    [Fact]
    public void TheInstrumentValueIsNeverTouched_TheCorrectedOneGoesInTheReportingView()
    {
        var sample = Sample("PB11", ("RON", "89.0"), ("Density", "654.9"));
        var corrected = sample with { Correction = CorrectionEngine.Evaluate(sample, Rules()) };

        corrected.Extra["RON"].Should().Be("89.0", "lo guardado es siempre lo que mandó el equipo");

        var reported = corrected.ForReporting();
        reported.Extra["RON"].Should().Be("89.9");
        reported.Extra["Density"].Should().Be("654.9");
        corrected.Extra["RON"].Should().Be("89.0", "armar la vista no cambia la muestra");
    }

    [Fact]
    public void CorrectingAnAlreadyCorrectedSample_GivesTheSame()
    {
        var sample = Sample("PB11", ("RON", "89.0"));
        var once = sample with { Correction = CorrectionEngine.Evaluate(sample, Rules()) };

        var twice = CorrectionEngine.Evaluate(once, Rules());

        twice.Applied.Single().CorrectedText.Should().Be("89.9", "todo cálculo parte del valor original, no del corregido");
    }

    [Fact]
    public void ACorrectedBoilingPoint_AlsoChangesTheLooseValue()
    {
        var rules = Rules() with { Rules = [new CorrectionRule("IBP", ["PB11"], 2m, 0m, 0)] };
        var sample = Sample("PB11", ("IBP", "31")) with { Ibp = 31 };

        var reported = (sample with { Correction = CorrectionEngine.Evaluate(sample, rules) }).ForReporting();

        reported.Ibp.Should().Be(62);
        reported.Extra["IBP"].Should().Be("62");
    }

    [Fact]
    public void ASampleWithoutCorrection_IsItsOwnReportingView()
    {
        var sample = Sample("PB11", ("RON", "89.0"));

        sample.ForReporting().Should().BeSameAs(sample);
        sample.IsHeldFromExport.Should().BeFalse();
    }

    // ── las reglas tienen que ser coherentes para poder guardarse ───────────

    [Fact]
    public void GoodRules_HaveNoProblems()
    {
        Rules().Validate().Should().BeEmpty();
    }

    [Fact]
    public void BadRules_SayWhatIsWrong()
    {
        var bad = Rules() with
        {
            Points =
            [
                new SamplePointDefinition("PB11", ["PB11"]),
                new SamplePointDefinition("TK112", ["TK112", "pb-11"]),   // el mismo nombre que PB11
                new SamplePointDefinition("TK112", ["112"]),              // repetido
            ],
            Groups = new Dictionary<string, IReadOnlyList<string>> { ["TANQUES"] = ["TK112", "TK999"] },
            Rules =
            [
                new CorrectionRule("RON", ["PB11"], 1.01m),
                new CorrectionRule("RON", ["PB11"], 1.02m),               // dos reglas para el mismo analito y punto
                new CorrectionRule("MON", ["@NADIE"], 1m),
                new CorrectionRule("AKI", ["PB12"], 0m),
            ],
        };

        var problems = string.Join(" | ", bad.Validate());

        problems.Should().Contain("\"pb-11\" figura en dos puntos");
        problems.Should().Contain("TK112 está repetido");
        problems.Should().Contain("TK999");
        problems.Should().Contain("RON tiene dos reglas para el punto PB11");
        problems.Should().Contain("@NADIE");
        problems.Should().Contain("PB12");
        problems.Should().Contain("factor 0");
    }
}
