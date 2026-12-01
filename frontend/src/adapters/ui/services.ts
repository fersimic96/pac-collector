// El único archivo que sabe qué implementación hay detrás de cada contrato.
//
// Las pantallas importan de acá y trabajan contra los contratos de
// application/ports: no conocen la capa de infraestructura. Para cambiar cómo se
// habla con el backend (o para usar datos de prueba) alcanza con tocar este archivo.

import type { IConfigRepository } from "@/application/ports/IConfigRepository";
import type { ICorrectionRepository } from "@/application/ports/ICorrectionRepository";
import type { IEventRepository } from "@/application/ports/IEventRepository";
import type { IInstrumentRepository } from "@/application/ports/IInstrumentRepository";
import type { IPluginRepository } from "@/application/ports/IPluginRepository";
import type { ISampleRepository } from "@/application/ports/ISampleRepository";
import type { IServerRepository } from "@/application/ports/IServerRepository";
import { WebSocketEventSource } from "@/infrastructure/api/eventStream";
import { ConfigRepositoryImpl } from "@/infrastructure/repositories/ConfigRepositoryImpl";
import { CorrectionRepositoryImpl } from "@/infrastructure/repositories/CorrectionRepositoryImpl";
import { InstrumentRepositoryImpl } from "@/infrastructure/repositories/InstrumentRepositoryImpl";
import { PluginRepositoryImpl } from "@/infrastructure/repositories/PluginRepositoryImpl";
import { SampleRepositoryImpl } from "@/infrastructure/repositories/SampleRepositoryImpl";
import { ServerRepositoryImpl } from "@/infrastructure/repositories/ServerRepositoryImpl";

export const samples: ISampleRepository = new SampleRepositoryImpl();
export const instruments: IInstrumentRepository = new InstrumentRepositoryImpl();
export const config: IConfigRepository = new ConfigRepositoryImpl();
export const server: IServerRepository = new ServerRepositoryImpl();
export const plugins: IPluginRepository = new PluginRepositoryImpl();
export const corrections: ICorrectionRepository = new CorrectionRepositoryImpl();
export const events: IEventRepository = new WebSocketEventSource();

// pide una carpeta. El frontend corre en un navegador y no puede abrir el
// selector de carpetas de la máquina donde está el backend: se escribe la ruta.
export function askFolder(label: string): string | null {
  const value = window.prompt(`${label} (ruta completa, en la máquina donde corre PAC Collector)`, "");
  return value && value.trim().length > 0 ? value.trim() : null;
}
