using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using PacCollector.Application.Dtos;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;

namespace PacCollector.Application.Tests.Dtos;

// La configuracion y los plugins viajan por la API como copias (DTO) de las clases
// de adentro. Estos tests cuidan que la copia no se quede atras.
public class ConfigContractTests
{
    private static string[] Shape(Type type) => type
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanWrite)
        .Select(p => $"{p.Name}: {Name(p.PropertyType)}")
        .OrderBy(x => x, StringComparer.Ordinal)
        .ToArray();

    // el tipo de una propiedad, sin distinguir la clase de adentro de su copia
    private static string Name(Type t)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) return Name(inner) + "?";
        if (t.IsGenericType) return t.Name.Split('`')[0] + "<" + string.Join(", ", t.GetGenericArguments().Select(Name)) + ">";
        return t.Name.EndsWith("Dto", StringComparison.Ordinal) ? t.Name[..^3] : t.Name;
    }

    [Theory]
    [InlineData(typeof(AppConfig), typeof(AppConfigDto))]
    [InlineData(typeof(GeneralSettings), typeof(GeneralSettingsDto))]
    [InlineData(typeof(OutputFormats), typeof(OutputFormatsDto))]
    [InlineData(typeof(InstrumentSettings), typeof(InstrumentSettingsDto))]
    [InlineData(typeof(InstrumentRoute), typeof(InstrumentRouteDto))]
    public void TheCopy_HasExactlyTheFieldsOfTheInnerClass(Type inner, Type copy)
    {
        Shape(copy).Should().Equal(Shape(inner),
            $"si {inner.Name} gana o pierde un campo, {copy.Name} tiene que acompañarlo: es lo que ve la pantalla");
    }

    [Fact]
    public void AFieldThatDoesNotCome_TakesTheFactoryValue()
    {
        var general = new GeneralSettingsDto().ToDomain();
        var factory = new GeneralSettings();

        foreach (var p in typeof(GeneralSettings).GetProperties().Where(p => p.CanWrite))
            // BeEquivalentTo: una lista vale por lo que contiene, no por ser el mismo objeto
            p.GetValue(general).Should().BeEquivalentTo(p.GetValue(factory), $"{p.Name} sin valor en el pedido tiene que quedar de fábrica");

        var formats = new OutputFormatsDto().ToDomain();
        foreach (var p in typeof(OutputFormats).GetProperties().Where(p => p.CanWrite))
            p.GetValue(formats).Should().Be(p.GetValue(new OutputFormats()), p.Name);
        new InstrumentSettingsDto().ToDomain().Enabled.Should().Be(new InstrumentSettings().Enabled);
    }

    [Fact]
    public void GoingOutAndComingBack_ChangesNothing()
    {
        var config = new AppConfig
        {
            General = new GeneralSettings
            {
                Delimiter = "|", Eol = "CR-LF", ShowKey = false, ShowUnit = true, ShowAnalyzerSn = false, ShowSampleId = false,
                ShowStartTime = false, RecentKeep = 7, UnknownKeep = 9, HistoryKeepDays = 30, MasterCsvRotation = "yearly",
                OnlineThresholdSeconds = 120, SelectedIp = "192.168.1.50", AutoStartServer = false, PrintServerEnabled = true,
                PrintPort = 9100, PrintReadTimeoutMs = 20_000, PrintIdleGapMs = 900, LimsUdpPort = 3001, LimsTcpPort = 9981,
                LimsReadTimeoutMs = 6000, MaxMessageBytes = 2048, ShutdownGraceMs = 5000, PollEnabled = true,
                PollConnectTimeoutMs = 4000, PollReceiveTimeoutMs = 14_000, PollReconnectDelayMs = 9000,
            },
            OutputFormats = new OutputFormats
            {
                WriteJson = false, WriteLimsTxt = false, WriteLegibleTxt = false, WriteCurveCsv = false,
                WriteMasterCsv = false, WriteGlobalMasterCsv = false, MirrorToRecent = false,
            },
            DisabledPlugins = ["opticpp-builtin"],
        };
        config.Instruments["OptiPMD"] = new InstrumentSettings
        {
            Enabled = false, Alias = "a", OutputDir = "/o", RecentDir = "/r", ShowKey = true, ShowUnit = false,
            SelectedParameters = ["IBP", "FBP"], HotFolderDir = "/h", HotFolderFormat = HotFolderFormat.CsvAll, HotFolderTemplate = "t",
        };
        config.InstrumentRoutes["2125"] = new InstrumentRoute
        {
            HotFolderFormat = HotFolderFormat.LimsEthernet, HotFolderDir = "/export", Alias = "Gasoil", HotFolderTemplate = "plantilla",
        };

        var back = AppConfigDto.FromDomain(config).ToDomain();

        JsonSerializer.Serialize(back).Should().Be(JsonSerializer.Serialize(config));
    }

    [Fact]
    public void TheCopy_DoesNotShareListsWithTheInnerClass()
    {
        var config = new AppConfig();
        config.Instruments["OptiPMD"] = new InstrumentSettings { SelectedParameters = ["IBP"] };

        var dto = AppConfigDto.FromDomain(config);
        dto.Instruments!["OptiPMD"]!.SelectedParameters!.Add("FBP");
        dto.DisabledPlugins!.Add("x");

        config.Instruments["OptiPMD"].SelectedParameters.Should().Equal("IBP");
        config.DisabledPlugins.Should().BeEmpty();
    }

    [Fact]
    public void ASectionThatComesAsNull_StaysNull_SoTheUseCaseCanSayWhichOneIsMissing()
    {
        var dto = new AppConfigDto { General = null, Instruments = new() { ["X"] = null } };

        var config = dto.ToDomain();

        config.General.Should().BeNull();
        config.OutputFormats.Should().NotBeNull();
        config.Instruments["X"].Should().BeNull();
    }

    [Fact]
    public void APlugin_TravelsWithItsOrigin_ButNotWithTheFilePath()
    {
        var builtin = PluginOutputDto.FromEntity(new PluginInfo("a", "A", "1", "v", ["OptiA"], new PluginSource.Builtin(), true));
        var external = PluginOutputDto.FromEntity(new PluginInfo("b", "B", "1", "v", ["OptiB"], new PluginSource.External("/data/plugins/b.json"), false, "print"));

        builtin.Source.Kind.Should().Be("builtin");
        builtin.IsBuiltin.Should().BeTrue();
        external.Source.Kind.Should().Be("external");
        external.IsBuiltin.Should().BeFalse();
        external.Kind.Should().Be("print");
        external.Enabled.Should().BeFalse();
        JsonSerializer.Serialize(external).Should().NotContain("/data/plugins", "la ruta del archivo en el servidor no se le manda a la pantalla");
    }
}
