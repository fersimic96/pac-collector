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
}
