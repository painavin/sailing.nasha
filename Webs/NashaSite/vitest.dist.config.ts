import { defineConfig } from 'vitest/config';

// `pnpm test:dist`: checks over the built dist/, so it runs after `pnpm build` (dist-tests/).
export default defineConfig({
  test: {
    include: ['dist-tests/**/*.test.ts'],
    environment: 'node',
  },
});
