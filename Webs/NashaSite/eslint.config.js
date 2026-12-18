// @ts-check
import js from '@eslint/js';
import astro from 'eslint-plugin-astro';
import reactHooks from 'eslint-plugin-react-hooks';
import { defineConfig, globalIgnores } from 'eslint/config';
import globals from 'globals';
import tseslint from 'typescript-eslint';

export default defineConfig([
  // src/api/schema.d.ts is generated from openapi.json (pnpm api:types); never
  // linted or edited by hand. src/components/tiptap/ is TipTap's Simple Editor
  // template, copied as it is (docs/architecture/site/post-editor.md section
  // 5.4).
  globalIgnores([
    'dist/',
    '.astro/',
    'node_modules/',
    'src/api/schema.d.ts',
    'src/components/tiptap/',
  ]),
  js.configs.recommended,
  tseslint.configs.strictTypeChecked,
  tseslint.configs.stylisticTypeChecked,
  {
    languageOptions: {
      globals: { ...globals.browser },
      parserOptions: {
        projectService: true,
        tsconfigRootDir: import.meta.dirname,
      },
    },
  },
  astro.configs.recommended,
  // Type-aware rules can't see inside .astro frontmatter or plain JS config
  // files.
  {
    files: ['**/*.astro', '**/*.{js,mjs}'],
    extends: [tseslint.configs.disableTypeChecked],
  },
  {
    files: ['**/*.{js,mjs}'],
    languageOptions: { globals: { ...globals.node } },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    extends: [reactHooks.configs.flat.recommended],
  },
]);
