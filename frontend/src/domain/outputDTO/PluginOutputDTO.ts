

export type PluginKind = "lims" | "print" | "poll";

// de dónde salió: incluido en el programa, o agregado por el usuario (path = nombre del archivo)
export type PluginSource =
  | { kind: "builtin" }
  | { kind: "external"; path: string };

export interface PluginOutputDTO {
  id: string;
  displayName: string;
  version: string;
  vendor: string;
  supportedTypes: string[];
  source: PluginSource;
  enabled: boolean;
  // por dónde recibe: red, impresión o consulta
  kind: PluginKind;
}
