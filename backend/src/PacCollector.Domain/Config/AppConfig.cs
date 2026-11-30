namespace PacCollector.Domain.Config;

public sealed class AppConfig
{
    public const uint CurrentVersion = 1;

    // cuantos puertos adicionales de impresion se admiten
    public const int MaxPrintExtraPorts = 8;

    public uint Version { get; set; } = CurrentVersion;
    public GeneralSettings General { get; set; } = new();
    public OutputFormats OutputFormats { get; set; } = new();
    public Dictionary<string, InstrumentSettings> Instruments { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, InstrumentRoute> InstrumentRoutes { get; set; } = new(StringComparer.Ordinal);

    // plugins que alguien deshabilito: se recuerda entre reinicios
    public List<string> DisabledPlugins { get; set; } = new();

    // deep clone para que Snapshot del ConfigStore no comparta referencias mutables
    public AppConfig Clone()
    {
        var copy = new AppConfig
        {
            Version = Version,
            General = General.Clone(),
            OutputFormats = OutputFormats.Clone(),
            Instruments = new Dictionary<string, InstrumentSettings>(StringComparer.Ordinal),
            InstrumentRoutes = new Dictionary<string, InstrumentRoute>(StringComparer.Ordinal),
            DisabledPlugins = new List<string>(DisabledPlugins ?? new List<string>()),
        };
        foreach (var (k, v) in Instruments)
            copy.Instruments[k] = v.Clone();
        foreach (var (k, v) in InstrumentRoutes)
            copy.InstrumentRoutes[k] = v.Clone();
        return copy;
    }

    public IReadOnlyList<string> Validate()
    {
        var errs = new List<string>();
        if (string.IsNullOrEmpty(General.Delimiter))
            errs.Add("general.delimiter no puede estar vacío");
        if (General.RecentKeep == 0)
            errs.Add("general.recent_keep debe ser >= 1");
        if (General.PrintPort == 0)
            errs.Add("general.print_port debe ser > 0");
        if (General.LimsUdpPort == 0)
            errs.Add("general.lims_udp_port debe ser > 0");
        if (General.LimsTcpPort == 0)
            errs.Add("general.lims_tcp_port debe ser > 0");
        if (General.LimsTcpPort == General.PrintPort)
            errs.Add("general.lims_tcp_port y general.print_port no pueden ser el mismo puerto");
        // los puertos adicionales de impresion
        var extra = General.PrintExtraPorts ?? new List<int>();
        if (extra.Count > MaxPrintExtraPorts)
            errs.Add($"general.print_extra_ports admite hasta {MaxPrintExtraPorts} puertos");
        foreach (var port in extra.Distinct())
        {
            if (port is < 1 or > 65535)
                errs.Add($"general.print_extra_ports: {port} no es un puerto válido (1 a 65535)");
            else if (port == General.PrintPort)
                errs.Add($"general.print_extra_ports: {port} ya es el puerto de impresión principal");
            else if (port == General.LimsTcpPort)
                errs.Add($"general.print_extra_ports: {port} es el puerto de recepción por red");
        }
        if (extra.Count != extra.Distinct().Count())
            errs.Add("general.print_extra_ports tiene un puerto repetido");
        if (General.PrintReadTimeoutMs is < 500 or > 300_000)
            errs.Add("general.print_read_timeout_ms debe estar entre 500 y 300000");
        if (General.PrintIdleGapMs is < 50 or > 60_000)
            errs.Add("general.print_idle_gap_ms debe estar entre 50 y 60000");
        if (General.LimsReadTimeoutMs is < 200 or > 120_000)
            errs.Add("general.lims_read_timeout_ms debe estar entre 200 y 120000");
        if (General.ShutdownGraceMs is < 0 or > 120_000)
            errs.Add("general.shutdown_grace_ms debe estar entre 0 y 120000");
        if (General.MaxMessageBytes is < 1024 or > 64 * 1024 * 1024)
            errs.Add("general.max_message_bytes debe estar entre 1024 y 67108864");

        if (General.OnlineThresholdSeconds is < 5 or > 86_400)
            errs.Add("general.online_threshold_seconds debe estar entre 5 y 86400");
        if (General.MasterCsvRotation is not ("none" or "yearly"))
            errs.Add("general.master_csv_rotation debe ser none o yearly");
        if (General.HistoryKeepDays > 36_500)
            errs.Add("general.history_keep_days debe ser menor a 36500 (0 = conservar siempre)");

        foreach (var (analyzerType, inst) in Instruments)
        {
            ValidatePath("output_dir", inst.OutputDir, errs, $"instruments[{analyzerType}]");
            ValidatePath("recent_dir", inst.RecentDir, errs, $"instruments[{analyzerType}]");
            ValidateOptionalPath("hot_folder_dir", inst.HotFolderDir, errs, $"instruments[{analyzerType}]");
        }

        foreach (var (serial, route) in InstrumentRoutes)
            ValidateOptionalPath("hot_folder_dir", route.HotFolderDir, errs, $"instrument_routes[{serial}]");

        return errs;
    }

    private static void ValidatePath(string key, string? value, List<string> errs, string scope)
    {
        if (value is null) return;
        if (string.IsNullOrWhiteSpace(value))
        {
            errs.Add($"{scope}.{key} no puede estar vacío");
            return;
        }
        if (FolderSafety.IsUnsafe(value))
            errs.Add($"{scope}.{key} apunta a una ruta de sistema peligrosa: {value}");
    }

    // igual que ValidatePath, pero un texto vacio significa "sin carpeta" y es valido
    private static void ValidateOptionalPath(string key, string? value, List<string> errs, string scope)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (FolderSafety.IsUnsafe(value))
            errs.Add($"{scope}.{key} apunta a una ruta de sistema peligrosa: {value}");
    }
}
