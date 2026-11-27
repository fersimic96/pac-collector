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
export type ReceptionKind = "lims" | "print";
