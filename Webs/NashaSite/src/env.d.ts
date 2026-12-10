// Site-wide settings read at build time (docs/guides/map-component.md); both are optional.
interface ImportMetaEnv {
  // Which map implementation draws the track map; only "maplibre" exists today.
  readonly PUBLIC_MAP_PROVIDER?: string;
  // Where the basemap files are served from; "/basemap" on the same origin by default.
  readonly PUBLIC_BASEMAP_URL?: string;
}
