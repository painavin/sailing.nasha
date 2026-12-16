/*
 * Module Name
 *
 *      env.d.ts
 *
 * Reference
 *
 *      docs/architecture/site/where-we-are.md
 *
 * Abstract
 *
 *      Site-wide settings read at build time; optional.
 *
 * Author
 *
 *      Navin Pai
 *
 */
interface ImportMetaEnv {
  // Which map implementation draws the track map; only "maplibre" exists today.
  readonly PUBLIC_MAP_PROVIDER?: string;
}
