// The typed API client (decision #37): paths and schemas come from schema.d.ts, generated from NashaApi's OpenAPI
// document by `pnpm api:types`. This file only wires openapi-fetch to the site's own /api; it holds no types.
import createClient from 'openapi-fetch';
import type { components, paths } from './schema';

export type Schemas = components['schemas'];

// The real boat (X7). The simulated vessel `sim` is for Editor and Owner only.
export const NASHA_VESSEL = 'nasha';

// Same origin: Static Web Apps adds the signed-in principal, so the browser never sends credentials itself.
export const api = createClient<paths>({ baseUrl: '' });
