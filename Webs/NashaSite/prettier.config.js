// @ts-check
/** @type {import('prettier').Config} */
export default {
  // Same as the root .editorconfig: LF, 2-space indent.
  endOfLine: 'lf',
  useTabs: false,
  tabWidth: 2,
  singleQuote: true,
  printWidth: 100,
  // Tailwind's plugin must come last.
  plugins: ['prettier-plugin-astro', 'prettier-plugin-tailwindcss'],
  tailwindStylesheet: './src/styles/global.css',
  overrides: [
    { files: '*.astro', options: { parser: 'astro' } },
    // Navin's 80-column rule (2026-12-17) for the files of the visit
    // telemetry change; the rest keeps 100 until a mass reformat is decided.
    {
      files: [
        '**/components/stats/visits-*.ts',
        '**/components/stats/VisitsCard.tsx',
        '**/lib/visit-beacon.ts',
        '**/pages/privacy.astro',
        '**/dist-tests/visit-telemetry.test.ts',
        '**/e2e/visits.spec.ts',
        '**/stats/VisitsCard.test.tsx',
        '**/stats/visits-latest.test.ts',
        '**/lib/visit-beacon.test.ts',
      ],
      options: { printWidth: 80 },
    },
  ],
};
