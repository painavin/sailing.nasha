/*
 * Module Name
 *
 *      make-og-image.mjs
 *
 * Reference
 *
 *      docs/architecture/site/site-plumbing.md section 2
 *
 * Abstract
 *
 *      Renders the default link-preview image from an SVG with sharp, no
 *      outside services. Run from Webs/NashaSite: node
 *      scripts/make-og-image.mjs.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Writes public/og/default.png.
import { mkdir } from 'node:fs/promises';
import sharp from 'sharp';

// Placeholder brand tokens, the same values as src/styles/global.css.
const navy = '#1b2a4a';
const indigo = '#2b3990';
const teal = '#00a3b4';
const paleBlue = '#cfe6ee';
const font = "'Helvetica Neue', Helvetica, Arial, sans-serif";

const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="630" viewBox="0 0 1200 630">
  <defs>
    <linearGradient id="sky" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="${navy}" />
      <stop offset="1" stop-color="${indigo}" />
    </linearGradient>
    <linearGradient id="sea" x1="0" y1="0" x2="1" y2="0">
      <stop offset="0" stop-color="${teal}" />
      <stop offset="1" stop-color="${indigo}" />
    </linearGradient>
  </defs>
  <rect width="1200" height="630" fill="url(#sky)" />
  <path d="M0 540 C 300 500, 600 590, 1200 520 L1200 630 L0 630 Z" fill="url(#sea)" />
  <g transform="translate(110 150) scale(10)">
    <path d="M16 5v17H7z" fill="${paleBlue}" />
    <path d="M17.5 9v13H24z" fill="${teal}" />
    <path d="M6 24h20l-3 3H9z" fill="${paleBlue}" />
  </g>
  <text x="440" y="300" font-family="${font}" font-size="128" font-weight="700" fill="#ffffff">SV Nasha</text>
  <text x="444" y="370" font-family="${font}" font-size="40" fill="${paleBlue}">Lagoon 42 sailing catamaran</text>
  <text x="444" y="430" font-family="${font}" font-size="32" fill="${paleBlue}">sailingnasha.com</text>
</svg>`;

await mkdir('public/og', { recursive: true });
await sharp(Buffer.from(svg))
  .png({ compressionLevel: 9, palette: true })
  .toFile('public/og/default.png');
