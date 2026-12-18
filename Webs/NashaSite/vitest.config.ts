/// <reference types="vitest/config" />
import { fileURLToPath } from 'node:url';
import { getViteConfig } from 'astro/config';

// The unit tests live in Tests/NashaSite.Tests/unit and reach the site's code
// through the @site alias (docs/guides/dev-setup.md section 4). Their packages
// resolve through Tests/NashaSite.Tests/node_modules, a link to this folder's
// node_modules made by `pnpm install` (scripts/link-test-modules.mjs).
export default getViteConfig({
  resolve: {
    alias: { '@site': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  server: { fs: { allow: ['../..'] } },
  test: {
    dir: '../../Tests/NashaSite.Tests/unit',
    include: ['**/*.test.{ts,tsx}'],
    environment: 'node',
  },
});
