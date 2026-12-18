/*
 * Module Name
 *
 *      link-test-modules.mjs
 *
 * Abstract
 *
 *      Links Tests/NashaSite.Tests/node_modules to this folder's node_modules,
 *      so the site's tests (which live outside the package) resolve vitest,
 *      Playwright and React from the one install. Runs after `pnpm install`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { lstatSync, rmSync, symlinkSync } from 'node:fs';
import { resolve } from 'node:path';

const siteModules = resolve(import.meta.dirname, '..', 'node_modules');
const link = resolve(
  import.meta.dirname,
  '..',
  '..',
  '..',
  'Tests',
  'NashaSite.Tests',
  'node_modules',
);

try {
  lstatSync(link);
  rmSync(link, { recursive: true, force: true });
} catch {
  // No link yet.
}
symlinkSync(siteModules, link, 'junction');
