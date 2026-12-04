using FluentAssertions;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Filesystem;

namespace PacCollector.Infrastructure.Tests.Filesystem;

public class HotFolderSafeTargetTests
{
    [Theory]
    [InlineData("../../fuera.txt", "fuera.txt")]
    [InlineData("..\\..\\fuera.txt", "fuera.txt")]
    [InlineData("/etc/passwd", "passwd")]
    [InlineData("C:\\Windows\\win.ini", "win.ini")]
    [InlineData("sub/carpeta/archivo.csv", "archivo.csv")]
    [InlineData("normal.txt", "normal.txt")]
    public void TheFileAlwaysEndsInsideTheExportFolder(string templateFilename, string expectedName)
    {
        using var td = new TempDir();

        var target = HotFolderExporter.SafeTarget(td.Path, templateFilename, "contenido");

        Path.GetDirectoryName(target).Should().Be(Path.GetFullPath(td.Path));
        Path.GetFileName(target).Should().Be(expectedName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("carpeta/")]
    [InlineData(".txt")]          // solo la extension: a la plantilla le falto el dato del nombre
    public void NameWithoutAFile_IsRejected(string templateFilename)
    {
        using var td = new TempDir();

        var act = () => HotFolderExporter.SafeTarget(td.Path, templateFilename, "x");

        act.Should().Throw<ConfigInvalidException>();
    }

    [Fact]
    public void ExistingFileWithOtherContent_IsNotOverwritten()
    {
        using var td = new TempDir();
        File.WriteAllText(td.File("m.txt"), "muestra A");
        File.WriteAllText(td.File("m_2.txt"), "muestra B");

        HotFolderExporter.SafeTarget(td.Path, "m.txt", "muestra C").Should().EndWith("m_3.txt");
    }

    [Fact]
    public void ExistingFileWithTheSameContent_IsReused()
    {
        using var td = new TempDir();
        File.WriteAllText(td.File("m.txt"), "muestra A");

        HotFolderExporter.SafeTarget(td.Path, "m.txt", "muestra A").Should().EndWith("m.txt");
    }
}

public class ExportPathsUniqueNameTests
{
    private static Sample S(string uuid) => new()
    {
        Uuid = uuid,
        Serial = AnalyzerSerial.Create("2125"),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = "29",
        Curve = DistillationCurve.Empty(),
    };

    [Fact]
    public void NoExistingFile_KeepsTheName()
    {
        using var td = new TempDir();
        ExportPaths.UniqueBaseName(td.File("a.json"), "a", S("12345678-aaaa"), "{}").Should().Be("a");
    }

    [Fact]
    public void ExistingFileOfAnotherSample_GetsASuffix()
    {
        using var td = new TempDir();
        File.WriteAllText(td.File("a.json"), "{\"otra\":1}");

        ExportPaths.UniqueBaseName(td.File("a.json"), "a", S("12345678-aaaa"), "{}").Should().Be("a_12345678");
    }

    [Fact]
    public void ExistingFileOfTheSameSample_KeepsTheName()
    {
        using var td = new TempDir();
        File.WriteAllText(td.File("a.json"), "{}");

        ExportPaths.UniqueBaseName(td.File("a.json"), "a", S("12345678-aaaa"), "{}").Should().Be("a");
    }

    [Fact]
    public void KeepNewest_LeavesOnlyTheNewestFiles()
    {
        using var td = new TempDir();
        for (var i = 1; i <= 5; i++)
        {
            var path = td.File($"m{i}.txt");
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 11, 20, 10, i, 0, DateTimeKind.Utc));
        }

        ExportPaths.KeepNewest(td.Path, 2);

        Directory.GetFiles(td.Path).Select(Path.GetFileName).Order().Should().Equal("m4.txt", "m5.txt");
    }

    [Fact]
    public void KeepNewest_WithAMissingFolderOrZero_DoesNothing()
    {
        using var td = new TempDir();
        File.WriteAllText(td.File("a.txt"), "x");

        ExportPaths.KeepNewest(td.File("no-existe"), 3);
        ExportPaths.KeepNewest(td.Path, 0);

        File.Exists(td.File("a.txt")).Should().BeTrue();
    }

    [Fact]
    public void Spaces_BecomeUnderscores_UnlessTheTemplateKeepsThem()
    {
        using var td = new TempDir();
        var content = "x"u8.ToArray();

        Path.GetFileName(HotFolderExporter.SafeTarget(td.Path, "Tk 110.txt", content, keepSpaces: false)).Should().Be("Tk_110.txt");
        Path.GetFileName(HotFolderExporter.SafeTarget(td.Path, "Tk 110.txt", content, keepSpaces: true)).Should().Be("Tk 110.txt");
        // con espacios tampoco se sale de la carpeta
        Path.GetFileName(HotFolderExporter.SafeTarget(td.Path, "../Tk 110.txt", content, keepSpaces: true)).Should().Be("Tk 110.txt");
    }

    [Fact]
    public void SameContentIsComparedByBytes_NotByText()
    {
        // "ñ" en windows-1252 es el byte F1. Leido como UTF-8 no es una letra valida: comparando
        // textos, el mismo archivo pareceria distinto y se escribiria una copia "_2".
        using var td = new TempDir();
        var content = new byte[] { 0x53, 0x65, 0xF1, 0x61, 0x6C };   // "Señal"
        File.WriteAllBytes(td.File("m.txt"), content);

        HotFolderExporter.SafeTarget(td.Path, "m.txt", content, keepSpaces: false).Should().EndWith("m.txt");
    }
}
