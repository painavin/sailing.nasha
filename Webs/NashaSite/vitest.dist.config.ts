import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vitest/config';

// `pnpm test:dist`: checks over the built dist/, so it runs after `pnpm build`
// (Tests/NashaSite.Tests/dist-tests/).
export default defineConfig({
  resolve: {
    alias: { '@site': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  server: { fs: { allow: ['../..'] } },
  test: {
    dir: '../../Tests/NashaSite.Tests/dist-tests',
    include: ['**/*.test.ts'],
    environment: 'node',
  },
});
