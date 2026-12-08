// @ts-check
import { defineConfig } from 'astro/config';
import react from '@astrojs/react';
import sitemap from '@astrojs/sitemap';
import tailwindcss from '@tailwindcss/vite';
import { createHash } from 'node:crypto';
import { SITE_URL, isSitemapPage } from './src/lib/seo.ts';
import { themeBootScript } from './src/lib/theme.ts';

// Astro doesn't hash `is:inline` scripts, so the theme boot script (decision #25) is added by hand.
const themeBootHash = `sha256-${createHash('sha256').update(themeBootScript).digest('base64')}`;

// Static only: Static Web Apps links our own Functions app, so SSR adapters are out (tech-stack §3).
export default defineConfig({
  site: SITE_URL,
  output: 'static',
  integrations: [react(), sitemap({ filter: isSitemapPage })],
  // Hashes every inline script and style into a per-page CSP meta tag; the header half is in
  // public/staticwebapp.config.json (docs/architecture/site-plumbing.md §3).
  security: {
    csp: {
      directives: [
        "default-src 'self'",
        "img-src 'self' data:",
        "font-src 'self'",
        "connect-src 'self'",
        "object-src 'none'",
        "base-uri 'self'",
        "form-action 'self'",
      ],
      scriptDirective: { hashes: [/** @type {`sha256-${string}`} */ (themeBootHash)] },
    },
  },
  // Shiki highlights with inline style attributes, which the CSP above blocks; no page needs it yet.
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
