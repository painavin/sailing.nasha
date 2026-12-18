/*
 * Module Name
 *
 *      astro.config.mjs
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 4
 *      docs/architecture/site/site-design.md section 7.3
 *      docs/architecture/site/site-plumbing.md
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/site/where-we-are.md#the-interface
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      Static only: Static Web Apps links our own Functions app, so SSR
 *      adapters are out (tech-stack §3).
 *
 * Author
 *
 *      Navin Pai
 *
 */
// @ts-check
import { defineConfig } from 'astro/config';
import react from '@astrojs/react';
import sitemap from '@astrojs/sitemap';
import tailwindcss from '@tailwindcss/vite';
import { createHash } from 'node:crypto';
import { SITE_URL, isSitemapPage } from './src/lib/seo.ts';
import { rolesBootScript } from './src/lib/roles-cache.ts';
import { themeBootScript } from './src/lib/theme.ts';

// Astro doesn't hash `is:inline` scripts, so the theme boot script and the
// tab-roles boot script are added by hand.
const bootHash = (/** @type {string} */ script) =>
  /** @type {`sha256-${string}`} */ (
    `sha256-${createHash('sha256').update(script).digest('base64')}`
  );

// Static only: Static Web Apps links our own Functions app, so SSR adapters are
// out (tech-stack §3).
export default defineConfig({
  site: SITE_URL,
  output: 'static',
  integrations: [react(), sitemap({ filter: isSitemapPage })],
  // Hashes every inline script and style into a per-page CSP meta tag; the
  // header half is in public/staticwebapp.config.json (site-plumbing §3).
  security: {
    csp: {
      directives: [
        "default-src 'self'",
        // Uploads go straight to our own private media container: preview
        // blobs, then SAS reads and writes.
        "img-src 'self' data: blob: https://svnashastorage.blob.core.windows.net",
        "font-src 'self'",
        // MapLibre runs its tile worker from a blob: URL.
        "worker-src 'self' blob:",
        "connect-src 'self' https://svnashastorage.blob.core.windows.net",
        // Only the click-to-play YouTube player on a note's link.
        'frame-src https://www.youtube-nocookie.com',
        "object-src 'none'",
        "base-uri 'self'",
        "form-action 'self'",
      ],
      scriptDirective: {
        hashes: [bootHash(themeBootScript), bootHash(rolesBootScript)],
      },
    },
  },
  // Shiki highlights with inline style attributes, which the CSP above blocks;
  // no page needs it yet.
  markdown: { syntaxHighlight: false },
  server: { port: 4321 },
  vite: {
    plugins: [tailwindcss()],
    server: {
      proxy: {
        // NashaWeb, the local .NET host (tech-stack §2).
        '/api': { target: 'http://localhost:7180', changeOrigin: true },
      },
    },
  },
});
