/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vite';

// The site's own map code is imported through @site, not copied. Its bare imports resolve to this project's copies.
const site = fileURLToPath(new URL('../../../../Webs/NashaSite/src', import.meta.url));

export default defineConfig({
  plugins: [react()],
  // Served by NashaWeb under /local/splitter/; built into Apps/NashaWeb/Local/page, which the host copies and serves.
  base: '/local/splitter/',
  resolve: {
    alias: { '@site': site },
    dedupe: ['maplibre-gl', 'pmtiles', 'react', 'react-dom', '@protomaps/basemaps'],
  },
  build: { outDir: '../page', emptyOutDir: true, sourcemap: false, chunkSizeWarningLimit: 2000 },
  server: {
    port: 5183,
    fs: { allow: ['.', site] },
    // pnpm dev: the page from vite, the data from a NashaWeb already running (see docs/guides/splitter-analyzer.md).
    proxy: {
      '/local/splitter/api': 'http://localhost:7183',
      '/api/basemap': 'http://localhost:7183',
      '/basemap': 'http://localhost:7183',
    },
  },
  test: { include: ['src/**/*.test.{ts,tsx}'], environment: 'node' },
});
