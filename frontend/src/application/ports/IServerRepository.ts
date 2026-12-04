import type {
  ActivityEntryDTO,
  NetInterfaceDTO,
  NetworkEnvironmentDTO,
  OsPlatform,
  ReceptionKind,
  ServerStatusDTO,
} from "@/domain/outputDTO/ServerOutputDTO";

// el estado y el control de la recepción, y los datos de la máquina donde corre el backend
export interface IServerRepository {
  getStatus(): Promise<ServerStatusDTO>;
  startReception(kind: ReceptionKind): Promise<void>;
  stopReception(kind: ReceptionKind): Promise<void>;
  listLocalIps(): Promise<string[]>;
  listNetworkInterfaces(): Promise<NetInterfaceDTO[]>;
  getPlatform(): Promise<OsPlatform>;
  // dónde corre el backend (¿dentro de Docker?)
  getEnvironment(): Promise<NetworkEnvironmentDTO>;
  // las líneas del registro de actividad posteriores a afterId (0 = las últimas)
  listActivity(afterId: number): Promise<ActivityEntryDTO[]>;
}
