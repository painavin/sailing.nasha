/*
 * Module Name
 *
 *      serverless.ts
 *
 * Abstract
 *
 *      Serverless harness: serves dist/ from disk through Playwright routing,
 *      so the e2e suite runs where no port can be opened (the Claude sandbox).
 *      Enabled by NASHA_E2E_SERVERLESS=1; guide: docs/guides/e2e-specs.md.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { BrowserContext, Route } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import path from 'node:path';

export const SERVERLESS_ORIGIN = 'http://nasha.test';
export const isServerless = process.env.NASHA_E2E_SERVERLESS === '1';

const DIST = path.resolve(import.meta.dirname, '../../../Webs/NashaSite/dist');

const CONTENT_TYPES: Record<string, string> = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.webp': 'image/webp',
  '.woff2': 'font/woff2',
  '.woff': 'font/woff',
  '.xml': 'application/xml',
  '.txt': 'text/plain; charset=utf-8',
  '.pmtiles': 'application/octet-stream',
};

async function readIfFile(candidate: string): Promise<Buffer | null> {
  try {
    return await readFile(candidate);
  } catch {
    return null;
  }
}

// Like `astro preview`: the exact file, then <path>/index.html, then the 404
// page with status 404.
async function serveDist(route: Route): Promise<void> {
  const url = new URL(route.request().url());
  if (url.origin !== SERVERLESS_ORIGIN) {
    await route.abort('internetdisconnected');
    return;
  }
  const relative = decodeURIComponent(url.pathname).replace(/^\/+/, '');
  const target = path.resolve(DIST, relative);
  if (target !== DIST && !target.startsWith(DIST + path.sep)) {
    await route.fulfill({ status: 403, body: 'Forbidden' });
    return;
  }
  const candidates = url.pathname.endsWith('/')
    ? [path.join(target, 'index.html')]
    : [target, path.join(target, 'index.html')];
  for (const candidate of candidates) {
    const body = await readIfFile(candidate);
    if (body) {
      const contentType =
        CONTENT_TYPES[path.extname(candidate)] ?? 'application/octet-stream';
      await route.fulfill({ status: 200, body, contentType });
      return;
    }
  }
  const notFound = await readIfFile(path.join(DIST, '404.html'));
  await route.fulfill({
    status: 404,
    body: notFound ?? 'Not Found',
    contentType: 'text/html; charset=utf-8',
  });
}

// Registered on the context, so a page's own page.route stubs (/api, /.auth)
// take priority.
export async function serveBuiltSite(context: BrowserContext): Promise<void> {
  await context.route('**/*', serveDist);
}
