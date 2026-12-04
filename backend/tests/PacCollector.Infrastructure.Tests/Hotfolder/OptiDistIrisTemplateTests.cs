using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Filesystem;
using PacCollector.Infrastructure.Hotfolder;
using PacCollector.Infrastructure.Network.Poll;

namespace PacCollector.Infrastructure.Tests.Hotfolder;

// El archivo de LIMS del OptiDist tiene que ser igual al que escribia IRIS con la
// plantilla del laboratorio (LB_701_DEST_OPTIDIST): las mismas lineas, en el mismo
// orden, con los mismos decimales.
//
// Dos comprobaciones:
//   - contra "optidist-iris-forma.txt": por cada una de las 146 lineas fijas, la
//     etiqueta exacta y el tipo de valor que tienen los 49 archivos reales de IRIS
//     (un numero con un decimal, un entero, NaN...). No tiene datos del laboratorio.
//   - contra "optidist-result.iris.txt": el archivo completo esperado para el
//     resultado de ejemplo, calculado aparte con las reglas de IRIS.
public class OptiDistIrisTemplateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
    private static string FixtureText(string name) => File.ReadAllText(FixturePath(name));

    private static HotfolderTemplate Template()
        => HotfolderTemplateLoader.LoadAll().Single(t => t.Name == "optidist-iris-txt");

    private static IReadOnlyDictionary<string, HotfolderTemplate> AllTemplates()
        => HotfolderTemplateLoader.LoadAll().ToDictionary(t => t.Name, StringComparer.Ordinal);

    // la muestra tal como queda cuando el OptiDist entrega el resultado por consulta
    private static Sample PolledSample(string? xml = null)
        => OptiDistProtocol.ParseResult(xml ?? FixtureText("optidist-result.xml")).ToSample("192.168.1.111", T0);

    private static string[] RenderLines(Sample sample, string? alias = null)
    {
        var body = HotfolderTemplateRenderer.Render(Template(), sample, alias).Body;
        body.Should().EndWith("\r\n");
        body.Replace("\r\n", "").Should().NotContain("\n", "todas las lineas terminan en CRLF, como en IRIS");
        return body.Split("\r\n");
    }

    private static void ShouldMatchIrisShape(string[] lines)
    {
        var shape = File.ReadAllLines(FixturePath("optidist-iris-forma.txt"));
        shape.Should().HaveCount(146);
        for (var i = 0; i < shape.Length; i++)
            Regex.IsMatch(lines[i], shape[i]).Should().BeTrue($"la linea {i} es '{lines[i]}' y en IRIS tiene la forma {shape[i]}");
    }

    [Fact]
    public void ElArchivoEsIgualAlEsperadoParaElResultadoDeEjemplo()
    {
        var expected = File.ReadAllLines(FixturePath("optidist-result.iris.txt"));

        var body = HotfolderTemplateRenderer.Render(Template(), PolledSample(), alias: null).Body;

        body.Should().Be(string.Join("\r\n", expected) + "\r\n");
    }

    [Fact]
    public void CadaLineaFijaTieneLaFormaDeLosArchivosDeIris()
    {
        var lines = RenderLines(PolledSample(), alias: "LB_701_DEST_OPTIDIST");

        ShouldMatchIrisShape(lines);
        lines[1].Should().Be("Instrument: LB_701_DEST_OPTIDIST");
    }

    [Fact]
    public void DespuesDeLaCurvaCompletaVanTresLineasVaciasYNadaMas()
    {
        var lines = RenderLines(PolledSample());

        // 146 lineas fijas + un valor por cada punto con dato de la curva corregida (98 en el
        // ejemplo) + 3 vacias. El ultimo elemento es lo que queda despues del ultimo CRLF.
        lines.Should().HaveCount(146 + 98 + 3 + 1);
        lines[146].Should().Be("100.9");
        lines[146 + 97].Should().Be("148.2");
        lines[^4..].Should().OnlyContain(l => l.Length == 0);
        lines[146..(146 + 98)].Should().OnlyContain(l => Regex.IsMatch(l, @"^-?\d+\.\d$"));
    }

    [Fact]
    public void LosValoresSalenDelDatoDelEquipoConLaEscalaDeIris()
    {
        var lines = RenderLines(PolledSample());

        lines[13].Should().Be("Percent recovery: 97.3");          // lRecovery 97300, milesimas
        lines[16].Should().Be("Barom. pressure: 99.0");           // lAirPressureAtStart 98981 Pa -> kPa
        lines[28].Should().Be("Final heating adjustment: 0.2");   // fHeatAdj 2.13635, decimas
        lines[63].Should().Be("Min. IBP time: 5");                // nDistIBPMin 300 segundos -> minutos
        lines[65].Should().Be("Min. 5% time: 60");                // nDist5PCMin, en segundos
        lines[72].Should().Be("IBP 100.9");                       // lResultIBPcorr
        lines[73].Should().Be("5% 104.4");                        // curva corregida, posicion 5
        lines[94].Should().Be("5% 103.8");                        // curva evaporada, posicion 5
        lines[115].Should().Be("524.4");                          // calentador, posicion 0, en decimas
        lines[131].Should().Be("392 seg");                        // nRsltIBPTime
        lines[132].Should().Be("7.1 ml/min");                     // caudal, posicion 5, en decimas
    }

    [Fact]
    public void UnEnsayoSinDatosEscribeNaNYNingunaLineaDeCurva()
    {
        // un ensayo cortado al empezar: el equipo marca "sin dato" en resultados y curvas
        var xml = Regex.Replace(FixtureText("optidist-result.xml"), @"<(a\w+_bin)>[^<]*</\1>", m =>
        {
            var name = m.Groups[1].Value;
            var noData = name.StartsWith("an", StringComparison.Ordinal) ? "8000" : "80000000";
            return $"<{name}>{string.Join(";", Enumerable.Repeat(noData, 101))};</{name}>";
        });
        foreach (var tag in new[] { "lRecovery", "lCorrectedRecovery", "lResidu", "lResultIBPcorr", "lResultFBPcorr", "nRsltIBPTime" })
            xml = Regex.Replace(xml, $"<{tag}>[^<]*</{tag}>", $"<{tag}>{(tag[0] == 'n' ? "-32768" : "-2147483648")}</{tag}>");

        var lines = RenderLines(PolledSample(xml));

        ShouldMatchIrisShape(lines);
        lines[13].Should().Be("Percent recovery: NaN");
        lines[72].Should().Be("IBP NaN");
        lines[73].Should().Be("5% NaN");
        lines[88].Should().Be("RECUPERADO A 250 C NaN");
        lines[115].Should().Be("NaN");
        lines[131].Should().Be("NaN seg");
        // el caudal sin dato lo escribe IRIS como 0.0, no como NaN
        lines[132].Should().Be("0.0 ml/min");
        // sin curva: titulo, subrayado y las tres lineas vacias del final
        lines.Should().HaveCount(146 + 3 + 1);
        lines[145].Should().Be("==================");
        lines[146..].Should().OnlyContain(l => l.Length == 0);
    }

    // ── cuando se usa ────────────────────────────────────────────────

    private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private static InstrumentRoute LimsRoute() => new() { HotFolderFormat = HotFolderFormat.LimsEthernet };

    // escribe la muestra en la carpeta, como cuando llega, con el formato LIMS elegido
    private static async Task WriteAsync(Sample sample, TempDir dir, InstrumentRoute? route = null)
    {
        route ??= LimsRoute();
        var cfg = new AppConfig();
        route.HotFolderDir = dir.Path;
        cfg.InstrumentRoutes[sample.Serial.AsString] = route;

        var result = await new HotFolderExporter(AllTemplates())
            .WriteAsync(sample, cfg, "nombre_clasico", sample.IsDistillation, catalogAlias: "LB_703_DEST_OPTIDIST", CancellationToken.None);

        result.Should().Be(FolderWriteResult.Written);
    }

    private static string[] FileNames(TempDir dir)
        => Directory.GetFiles(dir.Path).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal).ToArray();

    // escribe la muestra y devuelve el texto del unico archivo que quedo en la carpeta
    private static async Task<string> ExportAsync(Sample sample, TempDir dir, InstrumentRoute? route = null)
    {
        await WriteAsync(sample, dir, route);
        var written = Directory.GetFiles(dir.Path).Should().ContainSingle().Subject;
        return Windows1252.GetString(File.ReadAllBytes(written));
    }

    private static string WithSampleNo(string sampleNo)
        => FixtureText("optidist-result.xml").Replace("<chSampleNo>TemplateResult</chSampleNo>", $"<chSampleNo>{sampleNo}</chSampleNo>");

    [Fact]
    public async Task ElFormatoLimsDeUnOptiDistConsultadoEscribeElArchivoComoIris()
    {
        using var dir = new TempDir();

        var text = await ExportAsync(PolledSample(), dir);

        var lines = text.Split("\r\n");
        ShouldMatchIrisShape(lines);
        lines[1].Should().Be("Instrument: LB_703_DEST_OPTIDIST");
        lines[32].Should().Be("PRODUCT");
        lines[144].Should().Be("Barom. Correction:");
        // el archivo se llama como la muestra, igual que en IRIS
        FileNames(dir).Should().Equal("TemplateResult.txt");
    }

    // ── el nombre del archivo ──────────────────────────────────────────

    [Theory]
    [InlineData("1009602", "1009602.txt")]                    // como el archivo real de IRIS
    [InlineData("Tk 110-20260512", "Tk 110-20260512.txt")]    // los espacios se conservan
    [InlineData("NAFTA CV1", "NAFTA CV1.txt")]
    [InlineData("TK 110/20", "TK 110_20.txt")]                // una barra no abre una carpeta
    [InlineData("a:b*c?", "a_b_c_.txt")]                      // caracteres que Windows no acepta
    [InlineData("", "00001.txt")]                             // sin nombre de muestra: la serie del equipo
    [InlineData("   ", "00001.txt")]
    public async Task ElArchivoSeLlamaComoLaMuestra(string sampleNo, string expectedName)
    {
        using var dir = new TempDir();

        await WriteAsync(PolledSample(WithSampleNo(sampleNo)), dir);

        FileNames(dir).Should().Equal(expectedName);
    }

    [Fact]
    public async Task SiSeRepiteElEnsayoDeUnaMuestraElSegundoArchivoLlevaNumero()
    {
        // dos ensayos distintos de la muestra 1035933 (en IRIS quedaron 1035933.txt,
        // 10359330..txt y 10359331..txt). Ninguno pisa al otro.
        using var dir = new TempDir();
        var first = WithSampleNo("1035933");
        var second = first.Replace("<lRecovery>97300</lRecovery>", "<lRecovery>96100</lRecovery>");
        var third = first.Replace("<lRecovery>97300</lRecovery>", "<lRecovery>95800</lRecovery>");

        await WriteAsync(PolledSample(first), dir);
        await WriteAsync(PolledSample(second), dir);
        await WriteAsync(PolledSample(third), dir);

        FileNames(dir).Should().Equal("1035933.txt", "1035933_2.txt", "1035933_3.txt");
        File.ReadAllText(dir.File("1035933.txt")).Should().Contain("Percent recovery: 97.3");
        File.ReadAllText(dir.File("1035933_2.txt")).Should().Contain("Percent recovery: 96.1");
    }

    [Fact]
    public async Task LaMismaMuestraEscritaDosVecesNoDejaDosArchivos()
    {
        using var dir = new TempDir();
        var xml = WithSampleNo("1035933").Replace(
            "<chNotes>Template result for LIMS configuration</chNotes>", "<chNotes>Señal 25 °C</chNotes>");

        await WriteAsync(PolledSample(xml), dir);
        await WriteAsync(PolledSample(xml), dir);

        FileNames(dir).Should().Equal("1035933.txt");
    }

    // ── la codificacion ──────────────────────────────────────────────

    [Fact]
    public async Task ElArchivoSeEscribeEnWindows1252ComoIris()
    {
        using var dir = new TempDir();
        var xml = FixtureText("optidist-result.xml").Replace(
            "<chNotes>Template result for LIMS configuration</chNotes>", "<chNotes>Señal 25 °C</chNotes>");

        await WriteAsync(PolledSample(xml), dir);

        var bytes = File.ReadAllBytes(dir.File("TemplateResult.txt"));
        // "ñ" es un solo byte (F1) y "°" tambien (B0); en UTF-8 serian dos cada uno (C3 B1, C2 B0)
        bytes.Should().Contain((byte)0xF1).And.Contain((byte)0xB0);
        bytes.Should().NotContain((byte)0xC3).And.NotContain((byte)0xC2);
        bytes[..3].Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, "no lleva marca al principio");
        Windows1252.GetString(bytes).Split("\r\n")[5].Should().Be("Description: Señal 25 °C");
    }

    [Fact]
    public async Task UnArchivoSinAcentosEsIgualEnCualquierCodificacion()
    {
        using var dir = new TempDir();

        await WriteAsync(PolledSample(), dir);

        var bytes = File.ReadAllBytes(dir.File("TemplateResult.txt"));
        bytes.Should().OnlyContain(b => b < 128);
        Encoding.UTF8.GetString(bytes).Should().Be(HotfolderTemplateRenderer.Render(Template(), PolledSample(), "LB_703_DEST_OPTIDIST").Body);
    }

    [Fact]
    public async Task ElInformeImpresoDelOptiDistSigueConElTextoClasico()
    {
        // el informe impreso tambien es de tipo "OptiDist", pero no trae los datos de la
        // consulta: con la plantilla de IRIS saldria casi todo en NaN
        using var dir = new TempDir();
        var printed = new Sample
        {
            Uuid = "impreso-1",
            Serial = AnalyzerSerial.Create("15003"),
            AnalyzerType = OptiDistProtocol.AnalyzerType,
            SampleIdentifier = "1012965",
            Ibp = 34.2,
            Fbp = 209.8,
            Curve = DistillationCurve.Create(new[] { new CurvePoint(5, 46.4), new CurvePoint(10, 51.9) }),
            ReceivedAt = T0,
            RawJson = "informe impreso",
            RawFormat = "json",
            Channel = "print",
            IsDistillation = true,
        };

        var text = await ExportAsync(printed, dir);

        text.Should().NotContain("PRODUCT").And.NotContain("Barom. Correction:");
        text.Should().Contain("Sample: 1012965");
        // y con el nombre de siempre
        FileNames(dir).Should().Equal("nombre_clasico.txt");
    }

    [Fact]
    public async Task OtroTipoDeEquipoConFormatoLimsNoUsaLaPlantillaDelOptiDist()
    {
        using var dir = new TempDir();
        var pmd = new Sample
        {
            Uuid = "pmd-1",
            Serial = AnalyzerSerial.Create("2125"),
            AnalyzerType = "OptiPMD",
            SampleIdentifier = "LAB-001",
            Ibp = 35.2,
            Curve = DistillationCurve.Create(new[] { new CurvePoint(5, 52.1) }),
            ReceivedAt = T0,
            IsDistillation = true,
        };

        var text = await ExportAsync(pmd, dir);

        text.Should().NotContain("PRODUCT");
        FileNames(dir).Should().Equal("nombre_clasico.txt");
    }

    [Fact]
    public async Task LaPlantillaNombradaEnLaRutaLeGanaALaDelTipoDeEquipo()
    {
        // para un equipo que necesite otro archivo (por ejemplo uno con otra plantilla en
        // IRIS), la ruta nombra la suya y esa es la que se usa
        using var dir = new TempDir();
        var route = new InstrumentRoute { HotFolderFormat = HotFolderFormat.LimsEthernet, HotFolderTemplate = "csv-all" };

        var text = await ExportAsync(PolledSample(), dir, route);

        text.Should().NotContain("Barom. Correction:");
        FileNames(dir).Should().NotContain("TemplateResult.txt");
    }

    [Fact]
    public void LaPlantillaSoloSirveParaMuestrasConLosDatosDeLaConsulta()
    {
        var template = Template();
        template.LimsDefaultFor.Should().Equal("OptiDist");

        HotfolderTemplateRenderer.Applies(template, PolledSample(), alias: null).Should().BeTrue();

        var withoutPollData = PolledSample() with { Extra = new SortedDictionary<string, string>(StringComparer.Ordinal) };
        HotfolderTemplateRenderer.Applies(template, withoutPollData, alias: null).Should().BeFalse();
    }
}
