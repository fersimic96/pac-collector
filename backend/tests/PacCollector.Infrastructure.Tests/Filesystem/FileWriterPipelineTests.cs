using FluentAssertions;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Domain.Config;
using PacCollector.Infrastructure.Config;
using PacCollector.Infrastructure.Filesystem;

namespace PacCollector.Infrastructure.Tests.Filesystem;

public class FileWriterPipelineTests
{
    private static DateTimeOffset T0 => DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    private static Sample MakeOptiPmdSample(string uuid = "u-1") => new()
    {
        Uuid = uuid,
        Serial = AnalyzerSerial.Create("2125"),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = "LAB-001",
        Operator = "LUIS",
        Program = "ASTM D86",
        StartAt = T0,
        EndAt = T0,
        Ibp = 35.2, Fbp = 215.8, Residue = 1.2, Recovery = 97.5, FbpVolume = 96.0,
        EndOfTest = true,
        Curve = DistillationCurve.Create(new[]
        {
            new CurvePoint(5.0, 52.1),
            new CurvePoint(95.0, 205.4),
        }),
        SourceIp = "192.168.1.10",
        ReceivedAt = T0,
        RawJson = """{"AnalyzerType":"OptiPMD"}""",
        IsDistillation = true,
    };

    private static Sample MakeOptiCppSample()
    {
        // un equipo que no destila: sin datos de destilacion
        var s = MakeOptiPmdSample("cpp-1") with
        {
            AnalyzerType = "OptiCPP",
            IsDistillation = false,
            Serial = AnalyzerSerial.Create("8035"),
            Distillation = null,
            Extra = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["CloudPoint"] = "-5.7",
            },
        };
        return s;
    }

    private static (FileWriterImpl writer, string dbDir, string recentDir, ConfigStore cfgStore) NewWriter(TempDir td)
    {
        var dbDir = td.File("db");
        var recentDir = td.File("recent");
        Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(recentDir);
        var cfgPath = td.File("settings.json");
        var cfgStore = ConfigStore.Load(cfgPath);
        var writer = new FileWriterImpl(dbDir, recentDir, cfgStore);
        return (writer, dbDir, recentDir, cfgStore);
    }

    [Fact]
    public async Task OptiPmd_WritesFullArchiveTree()
    {
        using var td = new TempDir();
        var (writer, dbDir, _, _) = NewWriter(td);

        await writer.WriteSampleArtifactsAsync(MakeOptiPmdSample());

        var bucket = Path.Combine(dbDir, "2125_OptiPMD");
        Directory.Exists(Path.Combine(bucket, "json")).Should().BeTrue();
        Directory.GetFiles(Path.Combine(bucket, "json"), "*.json").Should().NotBeEmpty();
        Directory.GetFiles(Path.Combine(bucket, "samples"), "*.txt").Should().NotBeEmpty();
        Directory.GetFiles(Path.Combine(bucket, "reports"), "*.legible.txt").Should().NotBeEmpty();
        Directory.GetFiles(Path.Combine(bucket, "curves"), "*.curva.csv").Should().NotBeEmpty();
        File.Exists(Path.Combine(bucket, "master.csv")).Should().BeTrue();
        File.Exists(Path.Combine(dbDir, "_global", "master.csv")).Should().BeTrue();
    }

    [Fact]
    public async Task OptiCpp_DoesNotWriteLimsTxt_NoCurveCsv()
    {
        using var td = new TempDir();
        var (writer, dbDir, _, _) = NewWriter(td);

        await writer.WriteSampleArtifactsAsync(MakeOptiCppSample());

        var bucket = Path.Combine(dbDir, "8035_OptiCPP");
        // samples/.txt es solo destilación → no se debe crear file
        var samplesDir = Path.Combine(bucket, "samples");
        if (Directory.Exists(samplesDir))
            Directory.GetFiles(samplesDir, "*.txt").Should().BeEmpty();
        // curve.csv requiere curva, CPP no tiene
        var curvesDir = Path.Combine(bucket, "curves");
        if (Directory.Exists(curvesDir))
            Directory.GetFiles(curvesDir, "*.curva.csv").Should().BeEmpty();
        // json y reports sí
        File.Exists(Path.Combine(bucket, "master.csv")).Should().BeTrue();
    }

    [Fact]
    public async Task HotFolderRoute_PerSerial_CsvAll_WritesPlainCsv()
    {
        using var td = new TempDir();
        var hotFolder = td.File("lims-inbox");
        Directory.CreateDirectory(hotFolder);

        var (writer, _, _, cfgStore) = NewWriter(td);
        var cfg = new AppConfig();
        cfg.InstrumentRoutes["2125"] = new InstrumentRoute
        {
            HotFolderFormat = HotFolderFormat.CsvAll,
            HotFolderDir = hotFolder,
            Alias = "DESTILA-1",
        };
        cfgStore.Replace(cfg);

        (await writer.WriteToFolderAsync(MakeOptiPmdSample())).Should().Be(FolderWriteResult.Written);

        var csvFiles = Directory.GetFiles(hotFolder, "*.csv");
        csvFiles.Should().HaveCount(1);
        var content = await File.ReadAllTextAsync(csvFiles[0]);
        content.Should().Contain("Key;Value\r\n");
        content.Should().Contain("Instrument;DESTILA-1");
        content.Should().Contain("AnalyzerSN;2125");
        // sin subfolders
        Directory.GetDirectories(hotFolder).Should().BeEmpty();
    }

    [Fact]
    public async Task HotFolderRoute_LimsEthernet_SkippedForNonOptiPmd()
    {
        using var td = new TempDir();
        var hotFolder = td.File("lims-inbox");
        Directory.CreateDirectory(hotFolder);

        var (writer, _, _, cfgStore) = NewWriter(td);
        var cfg = new AppConfig();
        cfg.InstrumentRoutes["8035"] = new InstrumentRoute
        {
            HotFolderFormat = HotFolderFormat.LimsEthernet,
            HotFolderDir = hotFolder,
        };
        cfgStore.Replace(cfg);

        (await writer.WriteToFolderAsync(MakeOptiCppSample())).Should().Be(FolderWriteResult.NotApplicable,
            "el equipo tiene salida, pero esta muestra no lleva archivo en ese formato");

        Directory.GetFiles(hotFolder).Should().BeEmpty(
            "LimsEthernet hot folder format aplica solo a OptiPMD");
    }

    // ── la carpeta destino va aparte de los archivos propios ─────────────────

    [Fact]
    public async Task OwnFiles_DoNotTouchTheDestinationFolder()
    {
        using var td = new TempDir();
        var hotFolder = Directory.CreateDirectory(td.File("lims-inbox")).FullName;
        var (writer, dbDir, _, cfgStore) = NewWriter(td);
        var cfg = new AppConfig();
        cfg.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderFormat = HotFolderFormat.CsvAll, HotFolderDir = hotFolder };
        cfgStore.Replace(cfg);

        await writer.WriteSampleArtifactsAsync(MakeOptiPmdSample());

        Directory.GetFiles(hotFolder).Should().BeEmpty("los archivos propios del programa no incluyen el de la carpeta destino");
        File.Exists(Path.Combine(dbDir, "2125_OptiPMD", "master.csv")).Should().BeTrue();
    }

    [Fact]
    public async Task ToFolder_WithoutAFolder_WritesNothing_AndSaysSo()
    {
        using var td = new TempDir();
        var hotFolder = td.File("lims-inbox");
        var (writer, _, _, cfgStore) = NewWriter(td);

        // sin ninguna salida configurada
        (await writer.WriteToFolderAsync(MakeOptiPmdSample())).Should().Be(FolderWriteResult.NoFolder);

        // con el formato elegido, pero todavia sin carpeta
        var cfg = new AppConfig();
        cfg.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderFormat = HotFolderFormat.CsvAll };
        cfgStore.Replace(cfg);
        (await writer.WriteToFolderAsync(MakeOptiPmdSample())).Should().Be(FolderWriteResult.NoFolder);

        // con la carpeta escrita, pero la salida desactivada (sin formato)
        cfg = new AppConfig();
        cfg.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderDir = hotFolder };
        cfgStore.Replace(cfg);
        (await writer.WriteToFolderAsync(MakeOptiPmdSample())).Should().Be(FolderWriteResult.NoFolder);

        Directory.Exists(hotFolder).Should().BeFalse("no se crea una carpeta a la que no se va a escribir");
    }

    [Fact]
    public async Task ToFolder_WrittenLater_GetsTheSameFileAsWrittenAtOnce()
    {
        // equipo A: tiene la carpeta desde el principio
        using var tdA = new TempDir();
        var hotA = Directory.CreateDirectory(tdA.File("lims-inbox")).FullName;
        var (writerA, _, _, cfgA) = NewWriter(tdA);
        var withFolder = new AppConfig();
        withFolder.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderFormat = HotFolderFormat.CsvAll, HotFolderDir = hotA };
        cfgA.Replace(withFolder);
        await writerA.WriteSampleArtifactsAsync(MakeOptiPmdSample());
        await writerA.WriteToFolderAsync(MakeOptiPmdSample());

        // equipo B: la muestra llega sin carpeta, y la carpeta se configura despues
        using var tdB = new TempDir();
        var hotB = Directory.CreateDirectory(tdB.File("lims-inbox")).FullName;
        var (writerB, _, _, cfgB) = NewWriter(tdB);
        await writerB.WriteSampleArtifactsAsync(MakeOptiPmdSample());
        (await writerB.WriteToFolderAsync(MakeOptiPmdSample())).Should().Be(FolderWriteResult.NoFolder);
        var later = new AppConfig();
        later.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderFormat = HotFolderFormat.CsvAll, HotFolderDir = hotB };
        cfgB.Replace(later);
        (await writerB.WriteToFolderAsync(MakeOptiPmdSample())).Should().Be(FolderWriteResult.Written);

        var atOnce = Directory.GetFiles(hotA).Should().ContainSingle().Subject;
        var afterwards = Directory.GetFiles(hotB).Should().ContainSingle().Subject;
        Path.GetFileName(afterwards).Should().Be(Path.GetFileName(atOnce), "el nombre no depende de cuando se escribe");
        (await File.ReadAllTextAsync(afterwards)).Should().Be(await File.ReadAllTextAsync(atOnce));
    }

    [Fact]
    public async Task ToFolder_WrittenTwice_DoesNotLeaveASecondFile()
    {
        using var td = new TempDir();
        var hotFolder = Directory.CreateDirectory(td.File("lims-inbox")).FullName;
        var (writer, _, _, cfgStore) = NewWriter(td);
        var cfg = new AppConfig();
        cfg.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderFormat = HotFolderFormat.CsvAll, HotFolderDir = hotFolder };
        cfgStore.Replace(cfg);

        await writer.WriteToFolderAsync(MakeOptiPmdSample());
        await writer.WriteToFolderAsync(MakeOptiPmdSample());

        Directory.GetFiles(hotFolder).Should().ContainSingle("la misma muestra, escrita de nuevo, pisa su propio archivo");
    }

    [Fact]
    public async Task ToFolder_WhenTheFolderCannotBeUsed_Fails()
    {
        using var td = new TempDir();
        // la "carpeta" configurada es en realidad un archivo: no se puede escribir adentro
        var notAFolder = td.File("ocupado.txt");
        await File.WriteAllTextAsync(notAFolder, "x");
        var (writer, _, _, cfgStore) = NewWriter(td);
        var cfg = new AppConfig();
        cfg.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderFormat = HotFolderFormat.CsvAll, HotFolderDir = notAFolder };
        cfgStore.Replace(cfg);

        var write = () => writer.WriteToFolderAsync(MakeOptiPmdSample());

        await write.Should().ThrowAsync<ConfigInvalidException>();
    }

    [Fact]
    public async Task MasterCsv_AppendsRowAcrossMultipleSamples()
    {
        using var td = new TempDir();
        var (writer, dbDir, _, _) = NewWriter(td);

        var s1 = MakeOptiPmdSample("a") with { SampleIdentifier = "S-1" };
        var s2 = MakeOptiPmdSample("b") with { SampleIdentifier = "S-2" };
        await writer.WriteSampleArtifactsAsync(s1);
        await writer.WriteSampleArtifactsAsync(s2);

        var masterPath = Path.Combine(dbDir, "_global", "master.csv");
        var lines = await File.ReadAllLinesAsync(masterPath);
        // header + 2 rows
        lines.Should().HaveCount(3);
        lines[0].Should().StartWith("timestamp,serial,analyzerType,sampleId");
        lines[1].Should().Contain("S-1");
        lines[2].Should().Contain("S-2");
    }

    [Fact]
    public async Task WriteUnknownPayload_SavesToInvalidBucketForNonUtf8()
    {
        using var td = new TempDir();
        var (writer, dbDir, _, _) = NewWriter(td);

        var rawBytes = new byte[] { 0xFF, 0xFE, 0xFD, 0xFC };
        var result = await writer.WriteUnknownPayloadAsync(
            rawBytes, analyzerType: null, sourceIp: "192.168.1.99",
            reason: "test", receivedAt: T0);

        var invalidDir = Path.Combine(dbDir, "_unknown", "_invalid");
        Directory.Exists(invalidDir).Should().BeTrue();
        Directory.GetFiles(invalidDir, "*.bin").Should().NotBeEmpty();
        Directory.GetFiles(invalidDir, "*.meta.json").Should().NotBeEmpty();
        result.Path.Should().Contain("_invalid");
    }

    [Fact]
    public async Task WriteUnknownPayload_TypedBucketWhenAnalyzerTypeProvided()
    {
        using var td = new TempDir();
        var (writer, dbDir, _, _) = NewWriter(td);

        var raw = """{"AnalyzerType":"OptiUnknown"}"""u8.ToArray();
        await writer.WriteUnknownPayloadAsync(
            raw, analyzerType: "OptiUnknown", sourceIp: "192.168.1.99",
            reason: "no plugin", receivedAt: T0);

        Directory.Exists(Path.Combine(dbDir, "_unknown", "OptiUnknown")).Should().BeTrue();
    }
}
