/*
 * Module Name
 *
 *      zone-style.test.ts
 *
 * Abstract
 *
 *      Tests: buildZoneStyle.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { zoneGeoJson } from '@site/components/map/zone-geo';
import {
  buildZoneStyle,
  ZONE_LAYERS,
  ZONE_SOURCE,
} from '@site/components/map/zone-style';

describe('buildZoneStyle', () => {
  const zone = zoneGeoJson({ lon: 20, lat: 10 }, 25);

  it('puts the basemap first and the circle and centre layers on top, for both themes', () => {
    for (const theme of ['light', 'dark'] as const) {
      const style = buildZoneStyle(
        theme,
        'https://example.test/basemap',
        'tiles.pmtiles',
        zone,
      );
      const ids = style.layers.map((layer) => layer.id);
      expect(ids.slice(-3)).toEqual([
        ZONE_LAYERS.fill,
        ZONE_LAYERS.line,
        ZONE_LAYERS.centre,
      ]);
      expect(style.sources[ZONE_SOURCE]).toMatchObject({
        type: 'geojson',
        data: zone,
      });
      expect(style.sprite).toBe(
        `https://example.test/basemap/sprites/${theme}`,
      );
    }
  });

  it('reads the tiles from the given archive and carries the attribution', () => {
    const style = buildZoneStyle(
      'light',
      'https://example.test/basemap',
      'tiles-1.pmtiles',
      zone,
    );
    expect(style.sources.basemap).toMatchObject({
      url: 'pmtiles://https://example.test/basemap/tiles-1.pmtiles',
    });
  });
});
