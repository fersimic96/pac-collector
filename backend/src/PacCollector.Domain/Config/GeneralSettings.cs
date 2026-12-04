namespace PacCollector.Domain.Config;

public sealed class GeneralSettings
{
    public string Delimiter { get; set; } = ";";
    public string Eol { get; set; } = "<none>";
    public bool ShowKey { get; set; } = true;
    public bool ShowUnit { get; set; }
    public bool ShowAnalyzerSn { get; set; } = true;
    public bool ShowSampleId { get; set; } = true;
    public bool ShowStartTime { get; set; } = true;
    public uint RecentKeep { get; set; } = 50;
    // cuantas copias de mensajes no reconocidos quedan en la carpeta, por grupo. 0 = sin limite.
    // (El mensaje original esta siempre en la base de datos; esto es solo la copia en archivo.)
    public uint UnknownKeep { get; set; } = 500;
    // cuantos dias se conservan los archivos del historico. 0 = para siempre (de fabrica).
    public uint HistoryKeepDays { get; set; }
    // "none" (de fabrica): un solo master.csv que crece siempre.
    // "yearly": un archivo por año, master-2026.csv. Cambiarlo cambia el NOMBRE del archivo:
    // solo usarlo si quien lo lee no espera siempre "master.csv".
    public string MasterCsvRotation { get; set; } = "none";
    // un equipo figura "en linea" si dio señales de vida hace menos de estos segundos
    public int OnlineThresholdSeconds { get; set; } = 60;
    public string? SelectedIp { get; set; }
    public bool AutoStartServer { get; set; } = true;
    public bool PrintServerEnabled { get; set; }
    public ushort PrintPort { get; set; } = 631;

    // Otros puertos donde tambien se reciben informes impresos. Hay equipos que
    // imprimen al 9100 (el OptiDist) y otros al 631: con esto se atiende a los dos.
    public List<int> PrintExtraPorts { get; set; } = new();
    // recepcion por impresion: cuanto esperar el siguiente tramo, y cuanto silencio da por terminado el trabajo
    public int PrintReadTimeoutMs { get; set; } = 15_000;
    public int PrintIdleGapMs { get; set; } = 800;

    // recepcion por red (LIMS Ethernet). 3000 y 9980 son los puertos de fabrica de los equipos.
    public ushort LimsUdpPort { get; set; } = 3000;
    public ushort LimsTcpPort { get; set; } = 9980;
    // cuanto esperar el siguiente tramo de un mensaje antes de darlo por terminado
    public int LimsReadTimeoutMs { get; set; } = 5000;
    // tamaño maximo de un mensaje; uno mas grande se rechaza
    public int MaxMessageBytes { get; set; } = 4 * 1024 * 1024;
    // al detener la recepcion, cuanto se espera a que terminen las conexiones en curso
    public int ShutdownGraceMs { get; set; } = 10_000;

    // conexion por consulta (el programa llama al equipo). Apagada de fabrica.
    public bool PollEnabled { get; set; }
    public int PollConnectTimeoutMs { get; set; } = 5000;
    public int PollReceiveTimeoutMs { get; set; } = 15000;
    public int PollReconnectDelayMs { get; set; } = 10000;

    public GeneralSettings Clone() => new()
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
