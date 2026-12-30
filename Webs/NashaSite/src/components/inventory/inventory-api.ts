/*
 * Module Name
 *
 *      inventory-api.ts
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The five inventory calls. Every call answers with the logbook's
 *      ApiResult, so a 401, 404 or 400 is handled as on the other pages.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { NASHA_VESSEL } from '../../api/client';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import type {
  CreateSpareBody,
  InventoryAnswer,
  InventoryView,
  Spare,
  UpdateSpareBody,
  UseSpareBody,
} from './inventory-types';

export interface InventoryApi {
  list: (view: InventoryView, q: string) => Promise<ApiResult<InventoryAnswer>>;
  create: (body: CreateSpareBody) => Promise<ApiResult<Spare>>;
  update: (id: string, body: UpdateSpareBody) => Promise<ApiResult<Spare>>;
  remove: (id: string) => Promise<ApiResult<null>>;
  use: (id: string, body: UseSpareBody) => Promise<ApiResult<Spare>>;
}

async function call<T>(
  method: string,
  path: string,
  body?: unknown,
): Promise<ApiResult<T>> {
  return settle<T>(async () => {
    const response = await fetch(path, {
      method,
      credentials: 'same-origin',
      headers: {
        Accept: 'application/json',
        ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
      },
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
    });
    const text = await response.text();
    let parsed: unknown = null;
    if (text !== '') {
      try {
        parsed = JSON.parse(text);
      } catch {
        parsed = text;
      }
    }
    return response.ok
      ? { data: parsed as T, response }
      : { error: parsed, response };
  });
}

export function inventoryApi(): InventoryApi {
  const base = `/api/vessels/${NASHA_VESSEL}/inventory`;
  const one = (id: string) => `${base}/${encodeURIComponent(id)}`;
  return {
    list: (view, q) => {
      const query = new URLSearchParams({ view });
      if (q.trim() !== '') {
        query.set('q', q.trim());
      }
      return call('GET', `${base}?${query.toString()}`);
    },
    create: (body) => call('POST', base, body),
    update: (id, body) => call('PUT', one(id), body),
    remove: (id) => call('DELETE', one(id)),
    use: (id, body) => call('POST', `${one(id)}/use`, body),
  };
}
