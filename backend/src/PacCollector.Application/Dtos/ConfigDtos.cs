using PacCollector.Domain.Config;

namespace PacCollector.Application.Dtos;

// LA CONFIGURACION TAL COMO VIAJA entre la pantalla y el programa (/api/config).
//
// Es una copia con forma propia de las clases de Domain.Config. Antes viajaban
// esas clases tal cual: cambiarle el nombre a una propiedad de adentro cambiaba,
// sin aviso, lo que recibia la pantalla. Ahora lo que viaja esta escrito aca, y un
// test (ConfigContractTests) avisa si una clase de adentro gana o pierde un campo
// y esta copia no lo acompana.
//
// Dos reglas que se conservan del comportamiento anterior:
//   - Un campo que NO viene en el pedido toma el valor de fabrica. Por eso cada
//     propiedad arranca con el valor de la clase de adentro, y no con uno escrito aca.
//   - Una seccion que viene en null queda en null, y el caso de uso la rechaza
//     diciendo cual falta.

public sealed class AppConfigDto
{
    public uint Version { get; set; } = AppConfig.CurrentVersion;
    public GeneralSettingsDto? General { get; set; } = new();
    public OutputFormatsDto? OutputFormats { get; set; } = new();
    public Dictionary<string, InstrumentSettingsDto?>? Instruments { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, InstrumentRouteDto?>? InstrumentRoutes { get; set; } = new(StringComparer.Ordinal);
    public List<string>? DisabledPlugins { get; set; } = new();

    public static AppConfigDto FromDomain(AppConfig c) => new()
    {
        Version = c.Version,
        General = GeneralSettingsDto.FromDomain(c.General),
        OutputFormats = OutputFormatsDto.FromDomain(c.OutputFormats),
        Instruments = c.Instruments.ToDictionary(kv => kv.Key, kv => (InstrumentSettingsDto?)InstrumentSettingsDto.FromDomain(kv.Value), StringComparer.Ordinal),
        InstrumentRoutes = c.InstrumentRoutes.ToDictionary(kv => kv.Key, kv => (InstrumentRouteDto?)InstrumentRouteDto.FromDomain(kv.Value), StringComparer.Ordinal),
        DisabledPlugins = new List<string>(c.DisabledPlugins ?? new List<string>()),
    };

    // Lo que falta (una seccion en null, un equipo en null) pasa como null: el caso de
    // uso es quien lo revisa y dice que falta.
    public AppConfig ToDomain() => new()
    {
        Version = Version,
        General = General?.ToDomain()!,
        OutputFormats = OutputFormats?.ToDomain()!,
        Instruments = Instruments?.ToDictionary(kv => kv.Key, kv => kv.Value?.ToDomain()!, StringComparer.Ordinal)!,
        InstrumentRoutes = InstrumentRoutes?.ToDictionary(kv => kv.Key, kv => kv.Value?.ToDomain()!, StringComparer.Ordinal)!,
        DisabledPlugins = DisabledPlugins!,
    };
}

public sealed class GeneralSettingsDto
{
    // de aca salen los valores de fabrica: no se repiten en este archivo
    private static readonly GeneralSettings Default = new();

    public string Delimiter { get; set; } = Default.Delimiter;
    public string Eol { get; set; } = Default.Eol;
    public bool ShowKey { get; set; } = Default.ShowKey;
    public bool ShowUnit { get; set; } = Default.ShowUnit;
    public bool ShowAnalyzerSn { get; set; } = Default.ShowAnalyzerSn;
    public bool ShowSampleId { get; set; } = Default.ShowSampleId;
    public bool ShowStartTime { get; set; } = Default.ShowStartTime;
    public uint RecentKeep { get; set; } = Default.RecentKeep;
    public uint UnknownKeep { get; set; } = Default.UnknownKeep;
    public uint HistoryKeepDays { get; set; } = Default.HistoryKeepDays;
    public string MasterCsvRotation { get; set; } = Default.MasterCsvRotation;
    public int OnlineThresholdSeconds { get; set; } = Default.OnlineThresholdSeconds;
    public string? SelectedIp { get; set; } = Default.SelectedIp;
    public bool AutoStartServer { get; set; } = Default.AutoStartServer;
    public bool PrintServerEnabled { get; set; } = Default.PrintServerEnabled;
    public ushort PrintPort { get; set; } = Default.PrintPort;
    public List<int> PrintExtraPorts { get; set; } = new();
    public int PrintReadTimeoutMs { get; set; } = Default.PrintReadTimeoutMs;
    public int PrintIdleGapMs { get; set; } = Default.PrintIdleGapMs;
    public ushort LimsUdpPort { get; set; } = Default.LimsUdpPort;
    public ushort LimsTcpPort { get; set; } = Default.LimsTcpPort;
    public int LimsReadTimeoutMs { get; set; } = Default.LimsReadTimeoutMs;
    public int MaxMessageBytes { get; set; } = Default.MaxMessageBytes;
    public int ShutdownGraceMs { get; set; } = Default.ShutdownGraceMs;
    public bool PollEnabled { get; set; } = Default.PollEnabled;
    public int PollConnectTimeoutMs { get; set; } = Default.PollConnectTimeoutMs;
    public int PollReceiveTimeoutMs { get; set; } = Default.PollReceiveTimeoutMs;
    public int PollReconnectDelayMs { get; set; } = Default.PollReconnectDelayMs;

    public static GeneralSettingsDto FromDomain(GeneralSettings g) => new()
    {
        Delimiter = g.Delimiter,
        Eol = g.Eol,
        ShowKey = g.ShowKey,
        ShowUnit = g.ShowUnit,
        ShowAnalyzerSn = g.ShowAnalyzerSn,
        ShowSampleId = g.ShowSampleId,
        ShowStartTime = g.ShowStartTime,
        RecentKeep = g.RecentKeep,
        UnknownKeep = g.UnknownKeep,
        HistoryKeepDays = g.HistoryKeepDays,
        MasterCsvRotation = g.MasterCsvRotation,
        OnlineThresholdSeconds = g.OnlineThresholdSeconds,
        SelectedIp = g.SelectedIp,
        AutoStartServer = g.AutoStartServer,
        PrintServerEnabled = g.PrintServerEnabled,
        PrintPort = g.PrintPort,
        PrintExtraPorts = new List<int>(g.PrintExtraPorts ?? new List<int>()),
        PrintReadTimeoutMs = g.PrintReadTimeoutMs,
        PrintIdleGapMs = g.PrintIdleGapMs,
        LimsUdpPort = g.LimsUdpPort,
        LimsTcpPort = g.LimsTcpPort,
        LimsReadTimeoutMs = g.LimsReadTimeoutMs,
        MaxMessageBytes = g.MaxMessageBytes,
        ShutdownGraceMs = g.ShutdownGraceMs,
        PollEnabled = g.PollEnabled,
        PollConnectTimeoutMs = g.PollConnectTimeoutMs,
        PollReceiveTimeoutMs = g.PollReceiveTimeoutMs,
        PollReconnectDelayMs = g.PollReconnectDelayMs,
    };

    public GeneralSettings ToDomain() => new()
    {
        Delimiter = Delimiter,
        Eol = Eol,
        ShowKey = ShowKey,
        ShowUnit = ShowUnit,
        ShowAnalyzerSn = ShowAnalyzerSn,
        ShowSampleId = ShowSampleId,
        ShowStartTime = ShowStartTime,
        RecentKeep = RecentKeep,
        UnknownKeep = UnknownKeep,
        HistoryKeepDays = HistoryKeepDays,
        MasterCsvRotation = MasterCsvRotation,
        OnlineThresholdSeconds = OnlineThresholdSeconds,
        SelectedIp = SelectedIp,
        AutoStartServer = AutoStartServer,
        PrintServerEnabled = PrintServerEnabled,
        PrintPort = PrintPort,
        PrintExtraPorts = new List<int>(PrintExtraPorts ?? new List<int>()),
        PrintReadTimeoutMs = PrintReadTimeoutMs,
        PrintIdleGapMs = PrintIdleGapMs,
        LimsUdpPort = LimsUdpPort,
        LimsTcpPort = LimsTcpPort,
        LimsReadTimeoutMs = LimsReadTimeoutMs,
        MaxMessageBytes = MaxMessageBytes,
        ShutdownGraceMs = ShutdownGraceMs,
        PollEnabled = PollEnabled,
        PollConnectTimeoutMs = PollConnectTimeoutMs,
        PollReceiveTimeoutMs = PollReceiveTimeoutMs,
        PollReconnectDelayMs = PollReconnectDelayMs,
    };
}

public sealed class OutputFormatsDto
{
    private static readonly OutputFormats Default = new();

    public bool WriteJson { get; set; } = Default.WriteJson;
    public bool WriteLimsTxt { get; set; } = Default.WriteLimsTxt;
    public bool WriteLegibleTxt { get; set; } = Default.WriteLegibleTxt;
    public bool WriteCurveCsv { get; set; } = Default.WriteCurveCsv;
    public bool WriteMasterCsv { get; set; } = Default.WriteMasterCsv;
    public bool WriteGlobalMasterCsv { get; set; } = Default.WriteGlobalMasterCsv;
    public bool MirrorToRecent { get; set; } = Default.MirrorToRecent;

    public static OutputFormatsDto FromDomain(OutputFormats o) => new()
    {
        WriteJson = o.WriteJson,
        WriteLimsTxt = o.WriteLimsTxt,
        WriteLegibleTxt = o.WriteLegibleTxt,
        WriteCurveCsv = o.WriteCurveCsv,
        WriteMasterCsv = o.WriteMasterCsv,
        WriteGlobalMasterCsv = o.WriteGlobalMasterCsv,
        MirrorToRecent = o.MirrorToRecent,
    };

    public OutputFormats ToDomain() => new()
    {
        WriteJson = WriteJson,
        WriteLimsTxt = WriteLimsTxt,
        WriteLegibleTxt = WriteLegibleTxt,
        WriteCurveCsv = WriteCurveCsv,
        WriteMasterCsv = WriteMasterCsv,
        WriteGlobalMasterCsv = WriteGlobalMasterCsv,
        MirrorToRecent = MirrorToRecent,
    };
}

public sealed class InstrumentSettingsDto
{
    private static readonly InstrumentSettings Default = new();

    public bool Enabled { get; set; } = Default.Enabled;
    public string? Alias { get; set; }
    public string? OutputDir { get; set; }
    public string? RecentDir { get; set; }
    public bool? ShowKey { get; set; }
    public bool? ShowUnit { get; set; }
    public List<string>? SelectedParameters { get; set; }
    public string? HotFolderDir { get; set; }
    public HotFolderFormat? HotFolderFormat { get; set; }
    public string? HotFolderTemplate { get; set; }

    public static InstrumentSettingsDto FromDomain(InstrumentSettings i) => new()
    {
        Enabled = i.Enabled,
        Alias = i.Alias,
        OutputDir = i.OutputDir,
        RecentDir = i.RecentDir,
        ShowKey = i.ShowKey,
        ShowUnit = i.ShowUnit,
        SelectedParameters = i.SelectedParameters is null ? null : new List<string>(i.SelectedParameters),
        HotFolderDir = i.HotFolderDir,
        HotFolderFormat = i.HotFolderFormat,
        HotFolderTemplate = i.HotFolderTemplate,
    };

    public InstrumentSettings ToDomain() => new()
    {
        Enabled = Enabled,
        Alias = Alias,
        OutputDir = OutputDir,
        RecentDir = RecentDir,
        ShowKey = ShowKey,
        ShowUnit = ShowUnit,
        SelectedParameters = SelectedParameters is null ? null : new List<string>(SelectedParameters),
        HotFolderDir = HotFolderDir,
        HotFolderFormat = HotFolderFormat,
        HotFolderTemplate = HotFolderTemplate,
    };
}

public sealed class InstrumentRouteDto
{
    public HotFolderFormat? HotFolderFormat { get; set; }
    public string? HotFolderDir { get; set; }
    public string? Alias { get; set; }
    public string? HotFolderTemplate { get; set; }

    public static InstrumentRouteDto FromDomain(InstrumentRoute r) => new()
    {
        HotFolderFormat = r.HotFolderFormat,
        HotFolderDir = r.HotFolderDir,
        Alias = r.Alias,
        HotFolderTemplate = r.HotFolderTemplate,
    };

    public InstrumentRoute ToDomain() => new()
    {
        HotFolderFormat = HotFolderFormat,
        HotFolderDir = HotFolderDir,
        Alias = Alias,
        HotFolderTemplate = HotFolderTemplate,
    };
}
