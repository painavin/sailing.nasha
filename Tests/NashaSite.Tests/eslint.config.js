// @ts-check
import reactHooks from 'eslint-plugin-react-hooks';
import { defineConfig, globalIgnores } from 'eslint/config';
import site from '../../Webs/NashaSite/eslint.config.js';

// The site's rules, applied to the site's tests (run from this folder by
// `pnpm lint` in Webs/NashaSite).
export default defineConfig([
  globalIgnores(['node_modules/', 'test-results/']),
  ...site,
  {
    languageOptions: {
      parserOptions: {
        projectService: true,
        tsconfigRootDir: import.meta.dirname,
      },
    },
  },
  {
    files: ['unit/**/*.{ts,tsx}'],
    extends: [reactHooks.configs.flat.recommended],
  },
]);
