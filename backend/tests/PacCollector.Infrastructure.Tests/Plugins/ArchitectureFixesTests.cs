using System.Text;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Dtos;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Config;
using PacCollector.Infrastructure.Filesystem;
using PacCollector.Infrastructure.Network;
using PacCollector.Infrastructure.Plugins;
using PacCollector.Infrastructure.Plugins.Builtin;

namespace PacCollector.Infrastructure.Tests.Plugins;

// los arreglos de la seccion 5 del analisis ("arquitectura")

public class FieldMapInSpecTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 13, 0, 0, TimeSpan.Zero);

    private static PacInstrumentSpec SpecWithOtherNames() => new()
    {
        PluginId = "otro-equipo",
        DisplayName = "Equipo con otros nombres",
        AnalyzerType = "OtroEquipo",
        Distillation = true,
        Message = new PacMessageFormat
        {
            DataObject = "Datos",
            TypeField = "Modelo",
            Fields = new PacFieldMap
            {
                Serial = "NroSerie",
                SampleId = "Muestra",
                Operator = "Usuario",
                Program = "Metodo",
                StartDate = "FechaInicio",
                StartTime = "HoraInicio",
                DateTimeFormats = new List<string> { "yyyy-MM-dd HH:mm" },
                Ibp = "PuntoInicial",
                Fbp = "PuntoFinal",
                CurvePrefix = "Pto_",
            },
        },
    };

    [Fact]
    public void AnInstrumentWithOtherFieldNames_IsReadWithoutTouchingCode()
    {
        var message = "{\"Modelo\":\"OtroEquipo\",\"Datos\":{\"NroSerie\":\"77\",\"Muestra\":\"M-1\",\"Usuario\":\"ANA\",\"Metodo\":\"D86\"," +
                      "\"FechaInicio\":\"2026-11-20\",\"HoraInicio\":\"10:30\",\"PuntoInicial\":\"140.5\",\"PuntoFinal\":\"360\"," +
                      "\"Pto_0010\":\"180\",\"Pto_0050\":\"230\",\"Densidad\":\"0.84\"}}";

        var s = new PacFamilyPlugin(SpecWithOtherNames()).ParseMessage(Encoding.UTF8.GetBytes(message), null, Now);

        s.Serial.AsString.Should().Be("77");
        s.SampleIdentifier.Should().Be("M-1");
        s.Operator.Should().Be("ANA");
        s.Program.Should().Be("D86");
        s.StartAt!.Value.DateTime.Should().Be(new DateTime(2026, 11, 20, 10, 30, 0));
        s.Ibp.Should().Be(140.5);
        s.Fbp.Should().Be(360);
        s.Curve.Points.Select(p => p.PctRecovered).Should().Equal(10, 50);
        // lo que tiene lugar propio no se repite en los datos adicionales
        s.Extra.Keys.Should().Equal("Densidad");
    }

    [Fact]
    public void TheBuiltinSpecs_DeclareTheirMapping()
    {
        foreach (var spec in BuiltinSpecs.All.Where(s => !s.Message.IsLabelValueList))
        {
            spec.Message.Fields.Serial.Should().Be("AnalyzerSerialNumber", spec.PluginId);
            spec.Message.Fields.CurvePrefix.Should().Be("Recovered_", spec.PluginId);
        }
    }

    [Fact]
    public void ASpecWhoseFieldsNeverAppear_LeavesAWarning()
    {
        var spec = SpecWithOtherNames();
        spec.FieldSpecs = new List<PacFieldSpec> { new("Viscosidad", "Viscosidad", "cP", "Resultados") };

        // el mensaje es de otro equipo: no trae nada de lo que declara la especificacion
        var s = new PacFamilyPlugin(spec).ParseMessage(
            Encoding.UTF8.GetBytes("{\"Datos\":{\"NroSerie\":\"77\",\"OtraCosa\":\"1\"}}"), null, Now);

        s.Warnings.Should().ContainSingle().Which.Should().Contain("otro-equipo").And.Contain("especificación");
    }

    [Fact]
    public void ANormalMessage_HasNoSuchWarning()
    {
        var s = new PacFamilyPlugin(BuiltinSpecs.ForType("OptiPMD")).ParseMessage(
            Encoding.UTF8.GetBytes("{\"AnalyzerType\":\"OptiPMD\",\"DataDictionary\":{\"AnalyzerSerialNumber\":\"2125\",\"IBP\":\"142.7\"}}"), null, Now);

        s.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void TemperatureUnitReportedByTheInstrument_IsKept_AndWarnsIfItIsNotCelsius()
    {
        PacCollector.Domain.Entities.Sample Parse(string unit) => new PacFamilyPlugin(BuiltinSpecs.ForType("OptiPMD")).ParseMessage(
            Encoding.UTF8.GetBytes("{\"AnalyzerType\":\"OptiPMD\",\"DataDictionary\":{\"AnalyzerSerialNumber\":\"2125\",\"IBP\":\"288\",\"TemperatureUnit\":\"" + unit + "\"}}"), null, Now);

        var celsius = Parse("C");
        celsius.Units["IBP"].Should().Be("C");
        celsius.Warnings.Should().BeEmpty();

        var fahrenheit = Parse("F");
        fahrenheit.Units["IBP"].Should().Be("F");
        fahrenheit.Warnings.Should().ContainSingle().Which.Should().Contain("'F'");
    }

    [Fact]
    public void UnitsOfTheOptiFuelList_AreKept()
    {
        var message = "{\"MetadataLst\":{\"InstrumentSN\":\"9001\",\"SampleID\":\"N-1\"},\"DataLst\":[" +
                      "{\"Label\":\"RON\",\"Unit\":\"\",\"Value\":\"95.1\"},{\"Label\":\"Benzene\",\"Unit\":\"%v/v\",\"Value\":\"0.8\"}]}";

        var s = new PacFamilyPlugin(BuiltinSpecs.ForType("OptiFuel")).ParseMessage(Encoding.UTF8.GetBytes(message), null, Now);

        s.Units.Should().ContainKey("Benzene").WhoseValue.Should().Be("%v/v");
        s.Units.Should().NotContainKey("RON", "el equipo no informó unidad para ese resultado");
    }
}

public class PluginSpecRulesTests
{
    [Theory]
    [InlineData("optipmd-builtin", true)]
    [InlineData("mi_equipo_2", true)]
    [InlineData("a.b", false)]
    [InlineData("../otro", false)]
    [InlineData("con espacio", false)]
    [InlineData("ñandú", false)]
    [InlineData("", false)]
    public void OnlyIdsThatAreSafeFileNames_AreAccepted(string id, bool expected)
        => PluginSpecRules.IsSafeId(id).Should().Be(expected);

    [Fact]
    public void UploadAndDiskLoad_ApplyTheSameRules()
    {
        // antes "a.b" se aceptaba y se guardaba como "ab.json", pisando al plugin "ab"
        var json = "{\"pluginId\":\"a.b\",\"analyzerType\":\"X\",\"displayName\":\"X\"}";

        new PluginSpecValidator().Validate(PluginKind.Lims, json).Ok.Should().BeFalse();

        using var td = new TempDir();
        File.WriteAllText(td.File("a.json"), json);
        PacInstrumentSpecLoader.LoadAll(td.Path).Should().NotContain(s => s.PluginId == "a.b");
    }

    [Fact]
    public void MissingDisplayName_TakesTheAnalyzerType_InBothPaths()
    {
        var json = "{\"pluginId\":\"equipo-x\",\"analyzerType\":\"EquipoX\"}";

        var uploaded = new PluginSpecValidator().Validate(PluginKind.Lims, json);
        uploaded.Ok.Should().BeTrue();
        uploaded.NormalizedJson.Should().Contain("\"displayName\": \"EquipoX\"");

        using var td = new TempDir();
        File.WriteAllText(td.File("x.json"), json);
        PacInstrumentSpecLoader.LoadAll(td.Path).Single(s => s.PluginId == "equipo-x").DisplayName.Should().Be("EquipoX");
    }

    [Theory]
    [InlineData("{\"pluginId\":\"x\",\"analyzerType\":\"X\",\"message\":{\"layout\":\"otraCosa\"}}", "layout")]
    [InlineData("{\"pluginId\":\"x\",\"analyzerType\":\"X\",\"message\":{\"fields\":{\"serial\":\"\"}}}", "serial")]
    [InlineData("{\"pluginId\":\"x\",\"analyzerType\":\"X\",\"fieldSpecs\":[{\"key\":\"A\"},{\"key\":\"A\"}]}", "repite")]
    public void ASpecThatCannotWork_IsRejectedWithTheReason(string json, string expectedInError)
    {
        var result = new PluginSpecValidator().Validate(PluginKind.Lims, json);

        result.Ok.Should().BeFalse();
        string.Join(" ", result.Errors).Should().Contain(expectedInError);
    }
}

public class PluginListTests
{
    [Fact]
    public void TheList_HasNetworkPrintAndPollPlugins_WithTheirKind()
    {
        var list = PluginRegistryImpl.LoadBuiltin().List();

        list.Select(p => p.Kind).Distinct().Should().BeEquivalentTo(new[] { "lims", "print", "poll" },
            "antes los plugins de impresión no figuraban en la lista");
        list.Should().OnlyContain(p => p.IsBuiltin);
    }

    [Fact]
    public void APluginAddedByTheUser_IsNotListedAsBuiltin()
    {
        using var td = new TempDir();
        var lims = Directory.CreateDirectory(Path.Combine(td.Path, "lims")).FullName;
        File.WriteAllText(Path.Combine(lims, "mio.json"), "{\"pluginId\":\"equipo-mio\",\"analyzerType\":\"EquipoMio\",\"displayName\":\"Mío\"}");

        var mine = PluginRegistryImpl.LoadBuiltin(lims, null).List().Single(p => p.Id == "equipo-mio");

        mine.IsBuiltin.Should().BeFalse("antes todos figuraban como incluidos");
        ((PluginSource.External)mine.Source).Path.Should().Be("mio.json", "solo el nombre del archivo, sin carpetas del disco");
    }

    [Fact]
    public void TheSameIdInTwoPlugins_DoesNotBreakReload_AndLeavesAWarning()
    {
        using var td = new TempDir();
        var lims = Directory.CreateDirectory(Path.Combine(td.Path, "lims")).FullName;
        var print = Directory.CreateDirectory(Path.Combine(td.Path, "print")).FullName;
        File.WriteAllText(Path.Combine(lims, "a.json"), "{\"pluginId\":\"repetido\",\"analyzerType\":\"TipoA\",\"displayName\":\"A\"}");
        File.WriteAllText(Path.Combine(print, "b.json"), "{\"id\":\"repetido\",\"analyzerType\":\"TipoB\",\"displayName\":\"B\",\"headerMarker\":\"XYZ\"}");
        var registry = PluginRegistryImpl.LoadBuiltin(lims, print);

        var reload = () => registry.Reload();

        reload.Should().NotThrow("antes un identificador repetido rompía todas las recargas hasta reiniciar");
        registry.LoadWarnings.Should().Contain(w => w.Contains("repetido"));
    }

    [Fact]
    public void UploadingAPrintPluginWithTheIdOfANetworkOne_IsRejected()
    {
        using var td = new TempDir();
        var lims = Directory.CreateDirectory(Path.Combine(td.Path, "lims")).FullName;
        var print = Directory.CreateDirectory(Path.Combine(td.Path, "print")).FullName;
        var registry = PluginRegistryImpl.LoadBuiltin(lims, print);
        var upload = new UploadPluginUseCase(new PluginSpecValidator(), new FilePluginStorage(lims, print), registry, new PluginChangeGate());

        var result = upload.Execute(PluginKind.Print,
            "{\"id\":\"optipmd-builtin\",\"analyzerType\":\"X\",\"displayName\":\"X\",\"headerMarker\":\"ABC\"}");

        result.Outcome.Should().Be(PluginChangeOutcome.Invalid);
        result.Errors.Single().Should().Contain("optipmd-builtin");
        Directory.GetFiles(print).Should().BeEmpty();
    }

    [Fact]
    public void BackupsOfAPlugin_AreLimited()
    {
        using var td = new TempDir();
        var lims = Directory.CreateDirectory(Path.Combine(td.Path, "lims")).FullName;
        var storage = new FilePluginStorage(lims, td.Path);
        // copias viejas, como las que se acumulaban antes
        File.WriteAllText(Path.Combine(lims, "equipo.json"), "{}");
        for (var i = 1; i <= 6; i++) File.WriteAllText(Path.Combine(lims, $"equipo.json.bak-2026010{i}_000000"), "{}");

        storage.Save(PluginKind.Lims, "equipo", "{\"v\":2}");

        Directory.GetFiles(lims, "equipo.json.bak-*").Should().HaveCount(FilePluginStorage.BackupsToKeep);
        File.ReadAllText(Path.Combine(lims, "equipo.json")).Should().Be("{\"v\":2}");
    }
}

public class SampleValidationTests
{
    private static Sample Valid() => new()
    {
        Uuid = "u",
        Serial = AnalyzerSerial.Create("2125"),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = "m",
        Curve = DistillationCurve.Empty(),
        ReceivedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public void ACompleteSample_HasNoProblems() => Valid().Validate().Should().BeEmpty();

    [Fact]
    public void ASampleCreatedEmpty_IsNotValid()
        // "new Sample()" a secas ya no compila: serie y tipo son obligatorios. Vacios, no pasa la revision.
        => new Sample { Serial = default, AnalyzerType = "" }.Validate().Should().HaveCount(3, "sin serie, sin tipo y sin fecha de recepción");

    [Fact]
    public void ResultsThatAreNotRealNumbers_AreRejected()
    {
        var s = Valid() with { Ibp = double.NaN, Fbp = double.PositiveInfinity };

        s.Validate().Should().HaveCount(2);
    }

    [Fact]
    public void EndBeforeStart_IsRejected()
    {
        var start = DateTimeOffset.UtcNow;
        var s = Valid() with { StartAt = start, EndAt = start.AddMinutes(-5) };

        s.Validate().Should().ContainSingle().Which.Should().Contain("anterior");
    }
}

public class ConfigSaveTests
{
    [Fact]
    public void SavingTheWholeConfig_DoesNotOverwriteRoutesNorDisabledPlugins()
    {
        using var td = new TempDir();
        var store = ConfigStore.Load(td.File("settings.json"));
        var listeners = Substitute.For<IListenerControl>();

        // la pantalla abre la configuracion...
        var openedByTheScreen = store.Snapshot();
        // ...y mientras esta abierta, alguien cambia una salida y deshabilita un plugin
        store.Update(c =>
        {
            c.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderDir = "/export/lims", Alias = "PMD-1" };
            c.DisabledPlugins.Add("optifzp-print-builtin");
        });

        // la pantalla guarda su copia vieja, con un cambio propio
        openedByTheScreen.General.Delimiter = "|";
        new UpdateConfigUseCase(store, listeners).Execute(openedByTheScreen).Ok.Should().BeTrue();

        var saved = store.Snapshot();
        saved.General.Delimiter.Should().Be("|");
        saved.InstrumentRoutes.Should().ContainKey("2125", "antes el guardado completo borraba la salida recién cargada");
        saved.DisabledPlugins.Should().Contain("optifzp-print-builtin");
    }

    [Fact]
    public void OnlineThreshold_ComesFromTheConfig()
    {
        var config = new AppConfig();
        config.General.OnlineThresholdSeconds.Should().Be(60);

        config.General.OnlineThresholdSeconds = 2;
        config.Validate().Should().Contain(e => e.Contains("online_threshold_seconds"));
    }

    [Fact]
    public void OldSettingsWithFoldersThatDidNothing_StillLoad()
    {
        using var td = new TempDir();
        var path = td.File("settings.json");
        // "dbDir" y "recentDir" existian en la configuracion pero nadie los usaba: se quitaron
        File.WriteAllText(path, "{ \"version\": 1, \"general\": { \"delimiter\": \"|\", \"dbDir\": \"/tmp/x\", \"recentDir\": null } }");

        var store = ConfigStore.Load(path);

        store.LoadProblem.Should().BeNull();
        store.Snapshot().General.Delimiter.Should().Be("|");
    }
}

public class StorageMaintenanceTests
{
    private static IConfigStore Config(Action<AppConfig>? change = null)
    {
        var config = new AppConfig();
        change?.Invoke(config);
        var store = Substitute.For<IConfigStore>();
        store.Snapshot().Returns(_ => config.Clone());
        return store;
    }

    private static string Old(string path, int daysAgo = 2)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysAgo));
        return path;
    }

    [Fact]
    public async Task TheTemporary_IsNotWrittenNextToTheFile()
    {
        using var td = new TempDir();
        var hotFolder = Directory.CreateDirectory(Path.Combine(td.Path, "lims")).FullName;

        await AtomicWriter.WriteAllTextAsync(Path.Combine(hotFolder, "2125_29.csv"), "datos");

        // en la carpeta que mira el LIMS solo queda el archivo terminado
        Directory.GetFiles(hotFolder).Select(Path.GetFileName).Should().Equal("2125_29.csv");
        Directory.GetDirectories(hotFolder).Should().BeEmpty("la subcarpeta de temporales no queda cuando ya no tiene nada");
    }

    [Fact]
    public async Task ManyWritesAtOnce_ToTheSameFolder_AllFinish()
    {
        using var td = new TempDir();

        await Task.WhenAll(Enumerable.Range(0, 60).Select(i =>
            Task.Run(() => AtomicWriter.WriteAllTextAsync(td.File($"m{i}.txt"), $"contenido {i}"))));

        Directory.GetFiles(td.Path).Should().HaveCount(60);
        File.ReadAllText(td.File("m7.txt")).Should().Be("contenido 7");
    }

    [Fact]
    public async Task AWriteThatStartsWhileAnotherRemovesTheTempFolder_StillFinishes()
    {
        // Cada escritura borra la subcarpeta de temporales al terminar, si quedo vacia. Una
        // escritura que la crea en ese mismo instante fallaba en Linux con "ya existe" (lo
        // mostro el CI de GitHub, al azar). Se repite varias veces para buscar ese cruce; la
        // falla de fondo (Directory.CreateDirectory contra un borrado) se reprodujo aparte:
        // 350 fallas en 200.000 intentos sin el reintento, ninguna con el reintento.
        for (var round = 0; round < 10; round++)
        {
            using var td = new TempDir();
            await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
                Task.Run(() => AtomicWriter.WriteAllTextAsync(td.File($"r{i}.txt"), $"contenido {i}"))));
            Directory.GetFiles(td.Path).Should().HaveCount(40);
        }
    }

    [Fact]
    public void OrphanTemporaries_AreSweptAtStartup_ButNotFilesOfOthers()
    {
        using var td = new TempDir();
        var db = Directory.CreateDirectory(Path.Combine(td.Path, "db")).FullName;
        var hot = Directory.CreateDirectory(Path.Combine(td.Path, "hot")).FullName;
        var guid = Guid.NewGuid().ToString("N");
        var newFormat = Old(Path.Combine(hot, AtomicWriter.TempFolderName, $"a.csv.{guid}.tmp"));
        var oldFormat = Old(Path.Combine(db, "2125_OptiPMD", "json", $"b.json.{guid}.tmp"));
        var foreign = Old(Path.Combine(hot, "planilla.tmp"));
        var inProgress = Path.Combine(hot, AtomicWriter.TempFolderName, $"c.csv.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(inProgress, "x");

        var result = new StorageMaintenance(db, Path.Combine(td.Path, "recent"),
            Config(c => c.InstrumentRoutes["2125"] = new InstrumentRoute { HotFolderDir = hot })).Run();

        result.OrphanTemporaries.Should().Be(2);
        File.Exists(newFormat).Should().BeFalse();
        File.Exists(oldFormat).Should().BeFalse();
        File.Exists(foreign).Should().BeTrue("un .tmp de otro programa no se toca");
        File.Exists(inProgress).Should().BeTrue("una escritura en curso no se toca");
    }

    [Fact]
    public void History_IsKeptForever_UnlessADeadlineIsConfigured()
    {
        using var td = new TempDir();
        var db = Directory.CreateDirectory(Path.Combine(td.Path, "db")).FullName;
        var oldSample = Old(Path.Combine(db, "2125_OptiPMD", "json", "vieja.json"), daysAgo: 400);
        var recentSample = Old(Path.Combine(db, "2125_OptiPMD", "json", "nueva.json"), daysAgo: 3);
        var master = Old(Path.Combine(db, "2125_OptiPMD", "master.csv"), daysAgo: 400);

        new StorageMaintenance(db, td.Path, Config()).Run().OldHistoryFiles.Should().Be(0, "de fábrica no se borra nada");
        File.Exists(oldSample).Should().BeTrue();

        new StorageMaintenance(db, td.Path, Config(c => c.General.HistoryKeepDays = 365)).Run().OldHistoryFiles.Should().Be(1);
        File.Exists(oldSample).Should().BeFalse();
        File.Exists(recentSample).Should().BeTrue();
        File.Exists(master).Should().BeTrue("master.csv no se toca nunca");
    }

    [Fact]
    public void CopiesOfUnknownMessages_AreLimitedPerGroup()
    {
        using var td = new TempDir();
        var db = Directory.CreateDirectory(Path.Combine(td.Path, "db")).FullName;
        for (var i = 0; i < 10; i++)
        {
            Old(Path.Combine(db, "_unknown", "_untyped", $"m{i}.json"), daysAgo: 20 - i);
            Old(Path.Combine(db, "_unknown", "_untyped", $"m{i}.meta.json"), daysAgo: 20 - i);
        }

        var result = new StorageMaintenance(db, td.Path, Config(c => c.General.UnknownKeep = 3)).Run();

        result.UnknownFiles.Should().Be(14);
        Directory.GetFiles(Path.Combine(db, "_unknown", "_untyped")).Should().HaveCount(6, "quedan los 3 mensajes más nuevos, con sus datos");
    }
}

public class PrintAnswerTests
{
    [Fact]
    public void TheAnswer_AnnouncesTheAddressTheInstrumentUsed()
    {
        var response = Encoding.ASCII.GetString(IppResponseBuilder.BuildOk(new byte[] { 0, 0, 0, 1 }, "192.168.1.10:9100"));

        response.Should().Contain("http://192.168.1.10:9100/ipp", "antes se anunciaba siempre 127.0.0.1:631");
        response.Should().NotContain("127.0.0.1");
    }
}

public class UnitsFromSpecTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenTheInstrumentDoesNotReportAUnit_TheOneInItsSpecIsUsed()
    {
        var s = new PacFamilyPlugin(BuiltinSpecs.ForType("OptiPMD")).ParseMessage(
            Encoding.UTF8.GetBytes("{\"AnalyzerType\":\"OptiPMD\",\"DataDictionary\":{\"AnalyzerSerialNumber\":\"2125\",\"IBP\":\"142.7\",\"Residue\":\"1.2\",\"Ethanol\":\"5\"}}"), null, Now);

        s.Units["IBP"].Should().Be("°C");
        s.Units["Residue"].Should().Be("%");
        s.Units["Ethanol"].Should().Be("%");
        s.Units.Should().NotContainKey("AnalyzerSerialNumber", "no tiene unidad");
    }

    [Fact]
    public void TheSameField_CanHaveADifferentUnitInAnotherInstrument()
    {
        // el residuo en mililitros en un equipo y en porcentaje en otro ya no se confunden
        var spec = new PacInstrumentSpec
        {
            PluginId = "otro",
            AnalyzerType = "Otro",
            FieldSpecs = new List<PacFieldSpec> { new("Residue", "Residuo", "mL", "Destilación") },
        };

        var s = new PacFamilyPlugin(spec).ParseMessage(
            Encoding.UTF8.GetBytes("{\"DataDictionary\":{\"AnalyzerSerialNumber\":\"9\",\"Residue\":\"1.2\"}}"), null, Now);

        s.Units["Residue"].Should().Be("mL");
    }
}

public class MasterCsvRotationTests
{
    private static readonly DateTimeOffset InJuly = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ByDefault_ThereIsOneFile_WithTheNameTheLimsExpects()
    {
        new AppConfig().General.MasterCsvRotation.Should().Be("none");
        ExportPaths.MasterCsvName("none", InJuly).Should().Be("master.csv");
        ExportPaths.MasterCsvName(null, InJuly).Should().Be("master.csv");
    }

    [Fact]
    public void Yearly_PutsTheYearInTheName()
        => ExportPaths.MasterCsvName("yearly", InJuly).Should().Be("master-2026.csv");

    [Fact]
    public void AnUnknownValue_IsRejected()
    {
        var config = new AppConfig();
        config.General.MasterCsvRotation = "monthly";

        config.Validate().Should().Contain(e => e.Contains("master_csv_rotation"));
    }
}

public class SpecFileLoaderTests
{
    [Fact]
    public void BothKindsOfPlugin_AreLoadedByTheSameCode()
    {
        PacInstrumentSpecLoader.LoadAll().Should().HaveCount(7);
        PacCollector.Infrastructure.Plugins.Print.PrintPluginSpecLoader.LoadAll().Should().HaveCount(4);
    }

    [Fact]
    public void AUserFileReplacesTheBuiltinOne_AndABrokenOneIsSkipped()
    {
        using var td = new TempDir();
        File.WriteAllText(td.File("pmd.json"), "{\"pluginId\":\"optipmd-builtin\",\"analyzerType\":\"OptiPMD\",\"displayName\":\"PMD del laboratorio\"}");
        File.WriteAllText(td.File("roto.json"), "{ esto no es json");
        File.WriteAllText(td.File("sin-tipo.json"), "{\"pluginId\":\"sin-tipo\"}");

        var specs = PacInstrumentSpecLoader.LoadAll(td.Path);

        specs.Should().HaveCount(7, "los archivos mal escritos se saltean y no impiden arrancar");
        specs.Single(s => s.PluginId == "optipmd-builtin").DisplayName.Should().Be("PMD del laboratorio");
    }
}
