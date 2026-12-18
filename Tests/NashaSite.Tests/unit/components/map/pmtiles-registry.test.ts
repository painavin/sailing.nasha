/*
 * Module Name
 *
 *      pmtiles-registry.test.ts
 *
 * Abstract
 *
 *      Tests: the archive registry.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  basemapTokenFor,
  registerArchive,
} from '@site/components/map/pmtiles-registry';

describe('the archive registry', () => {
  it('keeps the GeoNames file as a second archive under the same base and token', () => {
    const tiles = registerArchive('/basemap-test', 'tiles.pmtiles', 'sig=1');
    const places = registerArchive(
      '/basemap-test',
      'geonames-20261214.pmtiles',
      'sig=2',
    );

    expect(places).not.toBe(tiles);
    expect(
      registerArchive('/basemap-test', 'geonames-20261214.pmtiles', 'sig=3'),
    ).toBe(places);
    expect(registerArchive('/basemap-test', 'tiles.pmtiles', 'sig=3')).toBe(
      tiles,
    );
    expect(basemapTokenFor('/basemap-test')).toBe('sig=3');
  });
});
