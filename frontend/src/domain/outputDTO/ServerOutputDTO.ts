// estado de la recepción, para la barra superior y el panel
export interface ServerStatusDTO {
  serverIp: string;
  tcpPort: number;
  udpPort: number;
  instrumentsCount: number;
  samplesToday: number;
  running: boolean;
  printRunning: boolean;
  printPort: number;
  // por qué no arrancó la recepción la última vez (por ejemplo, puerto ocupado)
  listenerError: string | null;
  printListenerError: string | null;
  // algo a revisar aunque la recepción ande: la dirección que se anuncia a los equipos no es de esta máquina
  listenerWarning: string | null;
  // conexión por consulta: el programa llama a los equipos
  pollRunning: boolean;
  pollError: string | null;
  pollDevices: PollDeviceStatusDTO[];
}

// lo que se sabe en este momento de un equipo que se está consultando
export interface PollDeviceStatusDTO {
  serial: string;
  ip: string | null;
  connected: boolean;
  lastError: string | null;
  lastSeenAt: string | null;
  statusText: string | null;
  // el equipo avisa que tiene un resultado que todavía no se leyó
  pendingResult: boolean;
  lastSampleId: string | null;
  lastResultAt: string | null;
}

// una dirección IPv4 de una placa de red de la máquina donde corre el backend
export interface NetInterfaceDTO {
  name: string;
  ip: string;
  netmask: string;
  prefixLen: number;
  isLinkLocal: boolean;
}

export type OsPlatform = "macos" | "windows" | "linux" | "unknown";

// las dos formas de recibir datos de los equipos
export type ReceptionKind = "lims" | "print" | "poll";
