/*
 * Module Name
 *
 *      dist-pages.ts
 *
 * Abstract
 *
 *      The built pages in dist/, shared by the checks in this folder. Run
 *      `pnpm build` first.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';

export const DIST = join(
  import.meta.dirname,
  '..',
  '..',
  '..',
  'Webs',
  'NashaSite',
  'dist',
);

function findPages(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const path = join(dir, entry.name);
    if (entry.isDirectory()) {
      return findPages(path);
    }
    return entry.name.endsWith('.html') ? [path] : [];
  });
}

export interface BuiltPage {
  // Relative to dist/, for example "journal/index.html".
  name: string;
  html: string;
}

export function builtPages(): BuiltPage[] {
  if (!existsSync(DIST)) {
    throw new Error(`No built site at ${DIST}. Run pnpm build first.`);
  }
  return findPages(DIST).map((path) => ({
    name: relative(DIST, path),
    html: readFileSync(path, 'utf8'),
  }));
}

// The address a page is served at: "journal/index.html" → "/journal/",
// "404.html" → "/404.html".
export function servedPath(name: string): string {
  const path = `/${name.split('\\').join('/')}`;
  return path.endsWith('/index.html')
    ? path.slice(0, -'index.html'.length)
    : path;
}
