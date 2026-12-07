// Placeholder: replaced by the client generated from NashaApi's OpenAPI document (tech-stack §4).
export interface HealthResponse {
  status: 'ok';
  service: 'NashaWeb' | 'NashaFn';
  version: string;
  environment: 'Local' | 'Test' | 'Prod';
}

export const HEALTH_PATH = '/api/health';
