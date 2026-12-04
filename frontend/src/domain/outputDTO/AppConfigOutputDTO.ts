

export type HotFolderFormat = "lims_ethernet" | "csv_all" | "csv";

export interface InstrumentSettingsDTO {
  enabled: boolean;
  alias: string | null;
  
  outputDir: string | null;
  
  recentDir: string | null;
  showKey: boolean | null;
  showUnit: boolean | null;
  selectedParameters: string[] | null;
  

  hotFolderDir: string | null;
  
  hotFolderFormat: HotFolderFormat | null;
}

export interface GeneralSettingsDTO {
  delimiter: string;
  eol: string; 
  showKey: boolean;
  showUnit: boolean;
  showAnalyzerSn: boolean;
  showSampleId: boolean;
  showStartTime: boolean;
  recentKeep: number;
  // copias en archivo de mensajes no reconocidos que se conservan, por grupo (0 = sin límite)
  unknownKeep: number;
  // días que se conservan los archivos del histórico (0 = siempre)
  historyKeepDays: number;
  // "none": un solo master.csv; "yearly": uno por año (master-2026.csv)
  masterCsvRotation: "none" | "yearly";
  // un equipo figura en línea si dio señales de vida hace menos de estos segundos
  onlineThresholdSeconds: number;
  selectedIp: string | null;
  autoStartServer: boolean;
  
  printServerEnabled: boolean;
  
  printPort: number;
  // otros puertos donde también se reciben informes impresos (por ejemplo 9100)
  printExtraPorts: number[];
  // recepción por red: puertos, espera entre tramos de un mensaje y tamaño máximo
  limsUdpPort: number;
  limsTcpPort: number;
  limsReadTimeoutMs: number;
  maxMessageBytes: number;
  // conexión por consulta
  pollEnabled: boolean;
  pollConnectTimeoutMs: number;
  pollReceiveTimeoutMs: number;
  pollReconnectDelayMs: number;
}

export interface OutputFormatsDTO {
  writeJson: boolean;
  writeLimsTxt: boolean;
  writeLegibleTxt: boolean;
  writeCurveCsv: boolean;
  writeMasterCsv: boolean;
  writeGlobalMasterCsv: boolean;
  mirrorToRecent: boolean;
}

export interface InstrumentRouteDTO {
  
  hotFolderFormat: HotFolderFormat | null;
  
  hotFolderDir: string | null;
  
  alias: string | null;
}

export interface AppConfigDTO {
  version: number;
  general: GeneralSettingsDTO;
  outputFormats: OutputFormatsDTO;
  
  instruments: Record<string, InstrumentSettingsDTO>;
  
  instrumentRoutes: Record<string, InstrumentRouteDTO>;
}
