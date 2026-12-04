import type { IServerRepository } from "@/application/ports/IServerRepository";
import type {
  ActivityEntryDTO,
  ActivityLevel,
  NetInterfaceDTO,
  NetworkEnvironmentDTO,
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
const LEVELS: readonly ActivityLevel[] = ["info", "ok", "warn", "error"];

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

  async getEnvironment(): Promise<NetworkEnvironmentDTO> {
    const raw = await request<{ platform: string; inContainer: boolean }>("GET", "/api/network/environment");
    return {
      platform: PLATFORMS.includes(raw.platform as OsPlatform) ? (raw.platform as OsPlatform) : "unknown",
      inContainer: raw.inContainer === true,
    };
  }

  async listActivity(afterId: number): Promise<ActivityEntryDTO[]> {
    const list = await request<ActivityEntryDTO[]>("GET", `/api/activity?after=${Math.max(0, Math.trunc(afterId))}&limit=500`);
    return list.map((e) => ({
      id: e.id,
      at: e.at,
      level: LEVELS.includes(e.level) ? e.level : "info",
      text: e.text ?? "",
      detail: e.detail ?? null,
    }));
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
