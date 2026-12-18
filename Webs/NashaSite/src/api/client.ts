/*
 * Module Name
 *
 *      client.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/boat/vessels.md section 1
 *
 * Abstract
 *
 *      The typed API client: paths and schemas come from schema.d.ts, generated
 *      from NashaApi's OpenAPI document by `pnpm api:types`. This file only
 *      wires openapi-fetch to the site's own /api; it holds no types.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import createClient from 'openapi-fetch';
import type { components, paths } from './schema';
import { createResilientFetch, type RequestScope } from './resilient-fetch';

export type Schemas = components['schemas'];

// The real boat. The simulated vessel `sim` is for Editor and Owner only.
export const NASHA_VESSEL = 'nasha';

// Same origin: Static Web Apps adds the signed-in principal, so the browser
// never sends credentials itself.
export const api = createApiClient();

// Reads time out and retry once (resilient-fetch.ts); a page passes its scope
// to cancel them when it goes.
export function createApiClient(scope?: RequestScope) {
  return createClient<paths>({
    baseUrl: '',
    fetch: createResilientFetch(scope === undefined ? {} : { scope }),
  });
}
