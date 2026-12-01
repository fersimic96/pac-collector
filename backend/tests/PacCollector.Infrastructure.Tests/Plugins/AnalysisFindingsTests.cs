using System.Text.RegularExpressions;
using FluentAssertions;
using PacCollector.Domain.Errors;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Hotfolder;
using PacCollector.Infrastructure.Plugins;
using PacCollector.Infrastructure.Plugins.Print;

namespace PacCollector.Infrastructure.Tests.Plugins;

// Hallazgos del analisis del codigo del 25/11/2026 resueltos el 30/11/2026:
//   4.5  la limpieza de nombres de archivo era incompleta
//   4.6  las expresiones regulares de los plugins no tenian tiempo limite
//   4.7  una ficha mal escrita impedia arrancar
//   8.1  los avisos de los cargadores iban a la consola
//
// Los que tocan LoadWarnings.Sink (que es uno solo para todo el programa) estan en una
// coleccion aparte, para que no corran a la vez que otros tests.
[Collection("avisos de carga")]
public class AnalysisFindingsTests
{
    // ── 4.5: nombres de archivo ─────────────────────────────────────────────

    [Theory]
    [InlineData("..", "_")]                       // un tipo de equipo ".." escribia un nivel mas arriba
    [InlineData(".", "_")]
    [InlineData("...", "_")]
    [InlineData("../../etc", ".._.._etc")]        // las barras ya se cambiaban; ya no queda una ruta
    [InlineData("CON", "_CON")]                   // nombres que Windows reserva
    [InlineData("nul", "_nul")]
    [InlineData("NUL.txt", "_NUL.txt")]
    [InlineData("com1", "_com1")]
    [InlineData("LPT9", "_LPT9")]
    [InlineData("informe.", "informe")]           // Windows descarta el punto final
    [InlineData("a\u0001b\u007Fc", "a_b_c")]      // caracteres de control
    [InlineData("OptiPMD", "OptiPMD")]            // lo normal queda igual
    [InlineData("GO-103", "GO-103")]
    [InlineData("TK 112 alc", "TK_112_alc")]
    [InlineData("CONTROL", "CONTROL")]            // empieza con un nombre reservado, pero no lo es
    [InlineData("23I-0256", "23I-0256")]
    public void AFilename_IsSafe(string input, string expected)
    {
        SafeFilename.Sanitize(input).AsString.Should().Be(expected);
    }

    [Fact]
    public void AFilename_IsCutAtTheMaximumLength()
    {
        var name = SafeFilename.Sanitize(new string('a', 500)).AsString;

        name.Length.Should().Be(SafeFilename.MaxLength);
    }

    [Fact]
    public void ASafeFilename_NeverNamesAFolderAbove()
    {
        foreach (var hostile in new[] { "..", ". .", "..\\..", "../x", "/", "\\", "..\t" })
        {
            var name = SafeFilename.Sanitize(hostile).AsString;
            name.Should().NotBe("..").And.NotBe(".");
            name.Should().NotContain("/").And.NotContain("\\");
            Path.GetFileName(name).Should().Be(name, $"\"{hostile}\" tiene que quedar como un nombre, no como una ruta");
        }
    }

    // ── 4.6: expresiones regulares ──────────────────────────────────────────

    [Fact]
    public void ARegexThatNeverEnds_IsCutOff_AndTheReportIsRejected()
    {
        // una expresion mal escrita: con este texto tarda un tiempo que crece sin limite
        var regex = SpecRegex.Get("^(a+)+$")!;
        var text = new string('a', 40) + "!";
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var act = () => SpecRegex.Match(regex, text);

        act.Should().Throw<MalformedMessageException>().WithMessage("*tardó más de*");
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10), "se corta al llegar al tiempo límite");
    }

    [Fact]
    public void ARegex_IsCompiledOnce_AndAnInvalidOneIsNull()
    {
        SpecRegex.Get(@"Result\s*:\s*(\d+)").Should().BeSameAs(SpecRegex.Get(@"Result\s*:\s*(\d+)"));
        SpecRegex.Get("(sin cerrar").Should().BeNull();
        SpecRegex.Get(@"^x$", RegexOptions.Multiline)!.MatchTimeout.Should().Be(SpecRegex.Timeout);
        SpecRegex.Problem("(sin cerrar").Should().NotBeNull();
        SpecRegex.Problem(@"\d+").Should().BeNull();
    }

    [Fact]
    public void ThePrintPlugins_UseRegexesWithATimeLimit()
    {
        PrintRegex.BuildHeaderRegex("OptiFZP").MatchTimeout.Should().Be(SpecRegex.Timeout);
    }

    private const string GoodPrintSpec = """
        { "id": "optix-print", "analyzerType": "OptiX", "displayName": "OptiX por impresión", "headerMarker": "OptiX" }
        """;

    [Theory]
    [InlineData("\"headerMarker\": \"OptiX\"", "\"headerMarker\": \"OptiX\", \"headerRegexOverride\": \"OptiX (\\\\d+\"", "headerRegexOverride")]
    [InlineData("\"headerMarker\": \"OptiX\"", "\"headerMarker\": \"OptiX\", \"extraFieldKeys\": [ { \"key\": \"Valor\", \"pattern\": \"[a-\" } ]", "Valor")]
    [InlineData("\"headerMarker\": \"OptiX\"", "\"headerMarker\": \"OptiX\", \"fieldSpecs\": [ null ]", "fieldSpecs")]
    public void APrintSpecWithABadRegex_OrAnEmptyItem_IsRejectedWhenLoaded(string good, string bad, string expectedInTheError)
    {
        using var dir = new TempDir();
        var path = dir.File("mala.json");
        File.WriteAllText(path, GoodPrintSpec.Replace(good, bad));

        var act = () => PrintPluginSpecLoader.LoadFromFile(path);

        act.Should().Throw<ConfigInvalidException>().WithMessage($"*{expectedInTheError}*");
    }

    // ── 4.7 y 8.1: un archivo malo se saltea con un aviso, y el aviso va al registro ──

    private static List<string> CaptureWarnings(Action action)
    {
        var warnings = new List<string>();
        var before = PacCollector.Infrastructure.LoadWarnings.Sink;
        PacCollector.Infrastructure.LoadWarnings.Sink = message => { lock (warnings) warnings.Add(message); };
        try { action(); }
        finally { PacCollector.Infrastructure.LoadWarnings.Sink = before; }
        return warnings;
    }

    [Fact]
    public void ABadPluginFile_IsSkippedWithAWarning_AndTheOthersKeepWorking()
    {
        using var lims = new TempDir();
        using var print = new TempDir();
        // tres archivos malos, de los que antes tiraban abajo el arranque
        File.WriteAllText(print.File("regex-invalida.json"), GoodPrintSpec.Replace("\"headerMarker\": \"OptiX\"", "\"headerMarker\": \"OptiX\", \"headerRegexOverride\": \"(\""));
        File.WriteAllText(print.File("campos-en-null.json"), GoodPrintSpec.Replace("optix-print", "optix-null").Replace("\"headerMarker\": \"OptiX\"", "\"headerMarker\": \"OptiX\", \"fieldSpecs\": null"));
        File.WriteAllText(lims.File("no-es-un-objeto.json"), "[1, 2, 3]");
        // y uno bueno
        File.WriteAllText(print.File("buena.json"), GoodPrintSpec.Replace("optix-print", "optix-buena"));

        PluginRegistryImpl? registry = null;
        var warnings = CaptureWarnings(() => registry = PluginRegistryImpl.LoadBuiltin(lims.Path, print.Path));

        var ids = registry!.List().Select(p => p.Id).ToList();
        ids.Should().Contain("optix-buena", "el archivo bueno se carga");
        ids.Should().NotContain("optix-print").And.NotContain("optix-null");
        ids.Should().Contain("optipmd-builtin", "los plugins que trae el programa siguen estando");
        warnings.Should().Contain(w => w.Contains("regex-invalida.json"));
        warnings.Should().Contain(w => w.Contains("no-es-un-objeto.json") || w.Contains("plugins-red"));
        warnings.Count.Should().BeGreaterThanOrEqualTo(3, "cada archivo salteado deja su aviso");
    }

    [Fact]
    public void ABadTemplateFile_IsSkippedWithAWarning()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("lineas-en-null.json"), """{ "name": "mala", "lines": null }""");
        File.WriteAllText(dir.File("no-es-json.json"), "{ esto no es json");

        IReadOnlyList<HotfolderTemplate>? templates = null;
        var warnings = CaptureWarnings(() => templates = HotfolderTemplateLoader.LoadAll(dir.Path));

        templates!.Select(t => t.Name).Should().Contain("csv-all", "las plantillas que trae el programa siguen estando");
        templates!.Select(t => t.Name).Should().NotContain("mala");
        warnings.Should().Contain(w => w.Contains("no-es-json.json"));
    }

    [Fact]
    public void AWarningSinkThatFails_DoesNotBreakTheLoad()
    {
        var before = PacCollector.Infrastructure.LoadWarnings.Sink;
        PacCollector.Infrastructure.LoadWarnings.Sink = _ => throw new InvalidOperationException("el registro no anda");
        try
        {
            var act = () => PacCollector.Infrastructure.LoadWarnings.Report("un aviso");
            act.Should().NotThrow();
        }
        finally { PacCollector.Infrastructure.LoadWarnings.Sink = before; }
    }
}

// 4.5, la otra mitad: el tipo de equipo lo escribe quien manda el mensaje. Sin tope,
// cada texto distinto creaba una carpeta nueva de mensajes no reconocidos.
public class UnknownFoldersTests
{
    [Fact]
    public async Task UnknownTypes_DoNotCreateFoldersWithoutLimit()
    {
        using var dir = new TempDir();
        var writer = new PacCollector.Infrastructure.Filesystem.UnknownPayloadWriter(dir.Path);
        var payload = System.Text.Encoding.UTF8.GetBytes("{\"AnalyzerType\":\"X\"}");
        var max = PacCollector.Infrastructure.Filesystem.UnknownPayloadWriter.MaxTypeFolders;

        for (var i = 0; i < max + 25; i++)
            await writer.WriteAsync(payload, $"Inventado{i}", "192.168.1.99", "sin plugin", DateTimeOffset.UtcNow.AddSeconds(i));

        var folders = Directory.GetDirectories(dir.Path).Select(Path.GetFileName).ToList();
        folders.Count.Should().Be(max + 1, "los tipos que llegan después del tope comparten una carpeta");
        folders.Should().Contain(PacCollector.Infrastructure.Filesystem.UnknownPayloadWriter.OverflowFolder);
        // un tipo que ya tenia su carpeta la sigue usando
        await writer.WriteAsync(payload, "Inventado0", null, "sin plugin", DateTimeOffset.UtcNow.AddHours(1));
        Directory.GetFiles(Path.Combine(dir.Path, "Inventado0")).Length.Should().BeGreaterThan(Directory.GetFiles(Path.Combine(dir.Path, "Inventado1")).Length);
    }
}
