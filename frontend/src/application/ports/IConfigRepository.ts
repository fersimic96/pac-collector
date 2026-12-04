import type { AppConfigDTO } from "@/domain/outputDTO/AppConfigOutputDTO";

export interface IConfigRepository {
  load(): Promise<AppConfigDTO>;
  save(config: AppConfigDTO): Promise<void>;
}
