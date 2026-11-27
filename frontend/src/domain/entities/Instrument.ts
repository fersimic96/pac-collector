

import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";

export class Instrument {
  
  // el backend calcula si el equipo dio señales de vida hace poco; acá no se
  // vuelve a calcular, para que haya una sola regla
  static isOnline(instrument: InstrumentOutputDTO): boolean {
    return instrument.online;
  }

  
  static displayName(instrument: InstrumentOutputDTO): string {
    if (instrument.alias && instrument.alias.trim().length > 0) {
      return instrument.alias.trim();
    }
    return `${instrument.serial} (${instrument.analyzerType})`;
  }

  
  static validateAlias(alias: string): { valid: boolean; reason?: string } {
    const trimmed = alias.trim();
    if (trimmed.length === 0) return { valid: true }; 
    if (trimmed.length > 64) return { valid: false, reason: "Máximo 64 caracteres" };
    return { valid: true };
  }
}
