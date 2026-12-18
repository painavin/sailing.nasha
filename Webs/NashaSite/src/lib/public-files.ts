/*
 * Module Name
 *
 *      public-files.ts
 *
 * Reference
 *
 *      docs/architecture/site/public-files-site.md section 2
 *      docs/architecture/site/public-files.md section 5
 *
 * Abstract
 *
 *      The one client for GET /api/public-files/token: the short-lived read
 *      token, the names in a folder and the container's chosen files. A page
 *      that only wants files calls publicFiles, which never throws.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  createResilientFetch,
  type RequestScope,
} from '../api/resilient-fetch';
import { settle, type ApiResult } from '../components/logbook/data/logbook-api';
import type { Schemas } from '../api/client';

export type PublicFilesTokenResponse = Schemas['PublicFilesTokenResponse'];

export interface PublicFile {
  name: string;
  url: string;
}

// Ask again this long before expiry. The server hands out a fresh token once
// less than its renewal margin remains, so asking at 10 minutes always gets
// one.
export const RENEW_BEFORE_MS = 10 * 60 * 1000;
// Never faster than this, so a wrong clock can't turn into a loop.
const MIN_RENEW_DELAY_MS = 60 * 1000;

const IMAGE_EXTENSIONS = ['.jpg', '.jpeg', '.png', '.webp'];
const FILE_EXTENSIONS = [...IMAGE_EXTENSIONS, '.pdf'];

const cache = new Map<string, Promise<ApiResult<PublicFilesTokenResponse>>>();

// Test hook: forget every cached answer.
export function resetPublicFilesCache(): void {
  cache.clear();
}

export function renewDelayMs(expiresAt: string, nowMs: number): number {
  const expires = Date.parse(expiresAt);
  return Math.max(
    MIN_RENEW_DELAY_MS,
    Number.isNaN(expires) ? 0 : expires - nowMs - RENEW_BEFORE_MS,
  );
}

// Straight from the API, never from the cache: a renewal must get a fresh
// token.
export async function fetchPublicFilesAnswer(
  container: string,
  folder?: string,
  scope?: RequestScope,
): Promise<ApiResult<PublicFilesTokenResponse>> {
  const query = new URLSearchParams({ container });
  if (folder !== undefined && folder !== '') {
    query.set('folder', folder);
  }
  const send = createResilientFetch(scope === undefined ? {} : { scope });
  return settle(async () => {
    const response = await send(
      new Request(
        new URL(
          `/api/public-files/token?${query.toString()}`,
          globalThis.location.origin,
        ),
      ),
    );
    const body: unknown = await response.json().catch(() => undefined);
    return response.ok
      ? { data: body as PublicFilesTokenResponse, response }
      : { error: body, response };
  });
}

// Reused until 10 minutes before it expires; concurrent callers share one
// request and a failure is forgotten.
export function publicFilesAnswer(
  container: string,
  folder?: string,
): Promise<ApiResult<PublicFilesTokenResponse>> {
  const key = `${container}\n${folder ?? ''}`;
  const held = cache.get(key);
  if (held === undefined) {
    return ask(key, container, folder);
  }
  return held.then((result) =>
    result.ok &&
    Date.parse(result.data.expiresAt) - Date.now() > RENEW_BEFORE_MS
      ? result
      : ask(key, container, folder),
  );
}

function ask(
  key: string,
  container: string,
  folder: string | undefined,
): Promise<ApiResult<PublicFilesTokenResponse>> {
  const request = fetchPublicFilesAnswer(container, folder);
  cache.set(key, request);
  void request.then((result) => {
    if (!result.ok && cache.get(key) === request) {
      cache.delete(key);
    }
  });
  return request;
}

function hasExtension(name: string, extensions: readonly string[]): boolean {
  const lower = name.toLowerCase();
  return extensions.some((extension) => lower.endsWith(extension));
}

export function isImageName(name: string): boolean {
  return hasExtension(name, IMAGE_EXTENSIONS);
}

// The files of a folder a page may show, sorted by name; an empty list on any
// failure.
export async function publicFiles(
  container: string,
  folder: string,
): Promise<PublicFile[]> {
  try {
    const result = await publicFilesAnswer(container, folder);
    if (!result.ok || !Array.isArray(result.data.files)) {
      return [];
    }
    const { baseUrl, token } = result.data;
    const prefix = folder.replace(/^\/+|\/+$/g, '');
    return result.data.files
      .filter((name) => hasExtension(name, FILE_EXTENSIONS))
      .sort((left, right) => left.localeCompare(right, 'en', { numeric: true }))
      .map((name) => {
        const path = name.split('/').map(encodeURIComponent).join('/');
        return {
          name,
          url: `${baseUrl}/${prefix === '' ? '' : `${prefix}/`}${path}${token === '' ? '' : `?${token}`}`,
        };
      });
  } catch {
    return [];
  }
}

// "02-at-the-helm.jpg" is "at the helm": the folder, the extension and an
// optional number prefix are dropped.
export function describePhoto(name: string): string {
  const base = name.slice(name.lastIndexOf('/') + 1).replace(/\.[^.]*$/, '');
  const text = base
    .replace(/^\d+[-_ ]+/, '')
    .replace(/[-_]+/g, ' ')
    .trim();
  return text === '' ? 'Photo' : text;
}
