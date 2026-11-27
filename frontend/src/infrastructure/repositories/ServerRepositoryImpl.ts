import type { IServerRepository } from "@/application/ports/IServerRepository";
import type {
  NetInterfaceDTO,
  OsPlatform,
  ReceptionKind,
  ServerStatusDTO,
} from "@/domain/outputDTO/ServerOutputDTO";
import { request } from "@/infrastructure/api/httpClient";

// la dirección de cada forma de recibir
const PATH: Record<ReceptionKind, string> = {
  lims: "/api/listeners",
  print: "/api/print-listener",
  poll: "/api/poll-listener",
};

const PLATFORMS: readonly OsPlatform[] = ["macos", "windows", "linux", "unknown"];

export class ServerRepositoryImpl implements IServerRepository {
  async getStatus(): Promise<ServerStatusDTO> {
    return this._toOutputDTO(await request<ServerStatusDTO>("GET", "/api/server/status"));
  }

  async startReception(kind: ReceptionKind): Promise<void> {
    await request<void>("POST", PATH[kind] + "/start");
  }

  async stopReception(kind: ReceptionKind): Promise<void> {
    await request<void>("POST", PATH[kind] + "/stop");
  }

  async listLocalIps(): Promise<string[]> {
    return await request<string[]>("GET", "/api/network/local-ips");
  }

  async listNetworkInterfaces(): Promise<NetInterfaceDTO[]> {
    return await request<NetInterfaceDTO[]>("GET", "/api/network/interfaces");
  }

  async getPlatform(): Promise<OsPlatform> {
    // el backend responde { platform: "windows" }, no el texto suelto
    const { platform } = await request<{ platform: string }>("GET", "/api/system/platform");
    return PLATFORMS.includes(platform as OsPlatform) ? (platform as OsPlatform) : "unknown";
  }

  // único punto de conversión de la respuesta del backend
  private _toOutputDTO(raw: ServerStatusDTO): ServerStatusDTO {
    return {
      ...raw,
      listenerError: raw.listenerError ?? null,
      printListenerError: raw.printListenerError ?? null,
      listenerWarning: raw.listenerWarning ?? null,
      pollRunning: raw.pollRunning === true,
      pollError: raw.pollError ?? null,
      pollDevices: raw.pollDevices ?? [],
    };
  }
}
