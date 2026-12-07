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
  overrides: [{ files: '*.astro', options: { parser: 'astro' } }],
};
