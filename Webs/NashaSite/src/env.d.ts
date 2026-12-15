// Site-wide settings read at build time (docs/architecture/site/where-we-are.md); optional.
interface ImportMetaEnv {
  // Which map implementation draws the track map; only "maplibre" exists today.
  readonly PUBLIC_MAP_PROVIDER?: string;
}
