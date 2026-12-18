/*
 * Module Name
 *
 *      health.ts
 *
 * Abstract
 *
 *      Kept hand-written for the footer's status badge; new API code uses
 *      client.ts and the generated schema.d.ts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export interface HealthResponse {
  status: 'ok';
  service: 'NashaWeb' | 'NashaFn';
  version: string;
  environment: 'Local' | 'Test' | 'Prod';
}

export const HEALTH_PATH = '/api/health';
