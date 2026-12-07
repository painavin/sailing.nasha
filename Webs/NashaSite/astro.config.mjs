// @ts-check
import { defineConfig } from 'astro/config';
import react from '@astrojs/react';
import tailwindcss from '@tailwindcss/vite';

// Static only: Static Web Apps links our own Functions app, so SSR adapters are out (tech-stack §3).
export default defineConfig({
  output: 'static',
  integrations: [react()],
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
