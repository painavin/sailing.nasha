/*
 * Module Name
 *
 *      astro-modules.d.ts
 *
 * Abstract
 *
 *      Types the site's .astro components for the tests' own TypeScript
 *      project, which does not run the Astro language service (`astro check`
 *      covers the site itself).
 *
 * Author
 *
 *      Navin Pai
 *
 */
declare module '@site/*.astro' {
  import type { AstroComponentFactory } from 'astro/runtime/server/index.js';

  const component: AstroComponentFactory;
  export default component;
}
