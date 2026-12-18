/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react';
import { cpSync, existsSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { defineConfig, type Plugin } from 'vite';

// The site's own map code is imported through @site, not copied. Its bare
// imports resolve to this project's copies.
const site = fileURLToPath(new URL('../../../../Webs/NashaSite/src', import.meta.url));

// MapLibre appends .json/.png to the sprite URL, so the chart's sprite sheet
// (shipped in the package) is served as plain files under seamap-sprites/,
// beside the page.
const spriteDist = fileURLToPath(
  new URL('./node_modules/@openwaters/seamap/sprites/dist', import.meta.url),
);
const SPRITE_PATH = '/local/splitter/seamap-sprites/';

function seamapSprites(): Plugin {
  return {
    name: 'seamap-sprites',
    configureServer(server) {
      server.middlewares.use(SPRITE_PATH, (request, response, next) => {
        const file = `${spriteDist}/${(request.url ?? '').replace(/^\//, '').split('?')[0] ?? ''}`;
        if (
          /^[\w@.-]+$/.test((request.url ?? '').replace(/^\//, '').split('?')[0] ?? '') &&
          existsSync(file)
        ) {
          response.end(readFileSync(file));
        } else {
          next();
        }
      });
    },
    closeBundle() {
      cpSync(spriteDist, fileURLToPath(new URL('../page/seamap-sprites', import.meta.url)), {
        recursive: true,
      });
    },
  };
}

export default defineConfig({
  plugins: [react(), seamapSprites()],
  // Served by NashaWeb under /local/splitter/; built into
  // Apps/NashaWeb/Local/page, which the host copies and serves.
  base: '/local/splitter/',
  resolve: {
    alias: { '@site': site },
    dedupe: ['maplibre-gl', 'pmtiles', 'react', 'react-dom', '@protomaps/basemaps'],
  },
  build: { outDir: '../page', emptyOutDir: true, sourcemap: false, chunkSizeWarningLimit: 2000 },
  server: {
    port: 5183,
    fs: { allow: ['.', site] },
    // pnpm dev: the page from vite, the data from a NashaWeb already running
    // (see docs/guides/splitter-analyzer.md).
    proxy: {
      '/local/splitter/api': 'http://localhost:7183',
      '/api/public-files': 'http://localhost:7183',
      '/basemap': 'http://localhost:7183',
    },
  },
  test: { include: ['src/**/*.test.{ts,tsx}'], environment: 'node' },
});
