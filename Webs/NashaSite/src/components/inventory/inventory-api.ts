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
 *      The inventory calls: the spares and an item's files. Every call answers with the logbook's
 *      ApiResult, so a 401, 404 or 400 is handled as on the other pages.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { NASHA_VESSEL, type Schemas } from '../../api/client';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import type {
  LinkRequest,
  UploadRequest,
  UploadSlot,
} from '../logbook/attach/media-upload';
import type {
  CreateSpareBody,
  InventoryAnswer,
  InventoryView,
  KindFilter,
  Spare,
  UpdateSpareBody,
  UseSpareBody,
} from './inventory-types';

// Which part of the table to ask for: after `cursor`, up to `limit` rows.
export interface ListPart {
  cursor?: string | null;
  limit?: number;
}

export interface InventoryApi {
  list: (
    view: InventoryView,
    q: string,
    kind?: KindFilter,
    part?: ListPart,
  ) => Promise<ApiResult<InventoryAnswer>>;
  create: (body: CreateSpareBody) => Promise<ApiResult<Spare>>;
  update: (id: string, body: UpdateSpareBody) => Promise<ApiResult<Spare>>;
  remove: (id: string) => Promise<ApiResult<null>>;
  use: (id: string, body: UseSpareBody) => Promise<ApiResult<Spare>>;
  // An item's attachments: the note's steps with the item as the owner.
  requestUpload: (
    id: string,
    body: UploadRequest | LinkRequest,
  ) => Promise<ApiResult<UploadSlot>>;
  renewUpload: (id: string, attId: string) => Promise<ApiResult<UploadSlot>>;
  completeUpload: (id: string, attId: string) => Promise<ApiResult<Spare>>;
  updateAttachment: (
    id: string,
    attId: string,
    body: Schemas['UpdateAttachmentRequest'],
  ) => Promise<ApiResult<Spare>>;
  deleteAttachment: (id: string, attId: string) => Promise<ApiResult<Spare>>;
  readLink: (
    id: string,
    attId: string,
  ) => Promise<ApiResult<Schemas['AttachmentReadResponse']>>;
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
  const file = (id: string, attId?: string) =>
    `${one(id)}/attachments${attId === undefined ? '' : `/${encodeURIComponent(attId)}`}`;
  return {
    list: (view, q, kind = 'All', part = {}) => {
      const query = new URLSearchParams({ view });
      if (part.cursor !== undefined && part.cursor !== null) {
        query.set('cursor', part.cursor);
      }
      if (part.limit !== undefined) {
        query.set('limit', String(part.limit));
      }
      if (kind !== 'All') {
        query.set('kind', kind);
      }
      if (q.trim() !== '') {
        query.set('q', q.trim());
      }
      return call('GET', `${base}?${query.toString()}`);
    },
    create: (body) => call('POST', base, body),
    update: (id, body) => call('PUT', one(id), body),
    remove: (id) => call('DELETE', one(id)),
    use: (id, body) => call('POST', `${one(id)}/use`, body),
    requestUpload: (id, body) => call('POST', file(id), body),
    renewUpload: (id, attId) => call('POST', `${file(id, attId)}/upload`),
    completeUpload: (id, attId) => call('POST', `${file(id, attId)}/complete`),
    updateAttachment: (id, attId, body) => call('PUT', file(id, attId), body),
    deleteAttachment: (id, attId) => call('DELETE', file(id, attId)),
    readLink: (id, attId) => call('GET', file(id, attId)),
  };
}
