/*
 * Module Name
 *
 *      no-track-data.test.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      Exact positions and tracks are never built into a page. The map's data
 *      is fetched from the API after sign-in, so no built page may carry a
 *      GeoJSON track, a leg's times or a pair of coordinates.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Run after `pnpm build`.
import { describe, expect, it } from 'vitest';
import { builtPages } from './dist-pages';

const pages = builtPages();

// Words that only a track or a position carries.
const TRACK_WORDS = [
  'FeatureCollection',
  'LineString',
  '"coordinates"',
  'coordinates&quot;',
  'startedAt',
  'endedAt',
  'distanceM',
  'legIdx',
  'featureId',
];

// Two decimal numbers with 3 or more places, next to each other: a latitude and
// longitude, however it is written.
const COORDINATE_PAIR =
  /-?\d{1,3}\.\d{3,}\s*(?:,|&#?\w+;|"\s*,\s*")\s*-?\d{1,3}\.\d{3,}/;

describe('no track or position data in built pages', () => {
  it('found pages to check', () => {
    expect(pages.length).toBeGreaterThan(0);
  });

  describe.each(pages.map((page) => [page.name, page.html]))(
    '%s',
    (_name, html) => {
      it('carries no GeoJSON, leg times or track fields', () => {
        for (const word of TRACK_WORDS) {
          expect(html, `${_name} contains "${word}"`).not.toContain(word);
        }
      });

      // The public map draws real GPS fixes of past passages, so no page may
      // say it shows a region only, or never a point.
      it('does not claim the public sees a region only or never a point', () => {
        const text = html.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ');
        expect(text).not.toMatch(
          /never an? (?:exact |precise )?(?:point|spot)|general region|shows a region|only ever sees/i,
        );
      });

      it('carries no latitude and longitude pair', () => {
        expect(COORDINATE_PAIR.exec(html)?.[0] ?? null).toBeNull();
      });

      it('does not inline the basemap or a track file', () => {
        expect(html).not.toMatch(/\.pmtiles|\.geojson/i);
      });

      // The basemap token is fetched after load, so no page may carry a blob
      // address or a SAS.
      it('carries no basemap token or blob storage address', () => {
        expect(html).not.toMatch(
          /blob\.core\.windows\.net\/basemap|[?&]sig=|[?&]sv=20\d\d-/i,
        );
      });

      // The preconnect is added by script for crew only, so no page may carry
      // the blob host or a tiles file name.
      it('carries no static preconnect to storage and no dated tiles file name', () => {
        expect(html).not.toMatch(
          /rel="preconnect"[^>]*blob\.core\.windows\.net|blob\.core\.windows\.net[^>]*rel="preconnect"/i,
        );
        expect(html).not.toMatch(/tiles[-\w.]*\.pmtiles|current\.json/i);
      });
    },
  );

  it('puts the crew cards behind the roles attribute on /where-we-are, empty at build time', () => {
    const page = pages.find(
      (candidate) => candidate.name === 'where-we-are/index.html',
    );

    expect(page, 'where-we-are/index.html was built').toBeDefined();
    const html = page?.html ?? '';
    expect(html).toMatch(
      /<div[^>]*data-show-for="crew lookout editor owner"[^>]*>/,
    );
    const wrapper = /<div[^>]*data-crew-cards[^>]*>/.exec(html)?.[0] ?? '';
    expect(wrapper, 'the crew wrapper').toContain(
      'data-show-for="crew lookout editor owner"',
    );
    expect(wrapper).toMatch(/\bhidden\b/);
    // The island is there, with no props that could hold a track, a GPS fix or
    // a position.
    expect(html).toContain('astro-island');
    const island = /<astro-island[^>]*>/.exec(html)?.[0] ?? '';
    expect(island).not.toMatch(
      /latitude|longitude|lat&quot;|lon&quot;|latest/i,
    );
  });

  it('gives the public the same cards in the same slots, empty at build time and with no position', () => {
    const html =
      pages.find((candidate) => candidate.name === 'where-we-are/index.html')
        ?.html ?? '';

    const wrapper = /<div[^>]*data-public-cards[^>]*>/.exec(html)?.[0] ?? '';
    expect(wrapper, 'the public wrapper').toContain(
      'data-hide-for="crew lookout editor owner"',
    );
    expect(wrapper).not.toMatch(/\bhidden\b/);
    expect(html).toContain('How we share our position');
    // Built before any data: the public island's own markup says it is loading
    // and holds no passage.
    const publicBlock = html.slice(
      html.indexOf('data-public-cards'),
      html.indexOf('data-crew-cards'),
    );
    expect(publicBlock).toContain('Loading the passages');
    expect(publicBlock).not.toMatch(
      /exact position|Last known GPS fix|Follow|Sample data|Sample regions map/i,
    );
    // The old made-up coastline is gone from every page.
    expect(html).not.toMatch(/region-map|SAMPLE REGION/);
  });
});
