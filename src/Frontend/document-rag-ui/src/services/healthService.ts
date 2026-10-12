import { http } from "@/services/http";

export interface HealthCheck {
  ok: boolean;
  name: string;
}

export interface HealthReport {
  database: HealthCheck;
  embeddingModel: HealthCheck;
  chatModel: HealthCheck;
  enrichmentModel: HealthCheck;
}

export const healthService = {
  check: (): Promise<HealthReport> => http("/health"),
};
