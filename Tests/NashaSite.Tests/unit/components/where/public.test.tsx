/*
 * Module Name
 *
 *      public.test.tsx
 *
 * Abstract
 *
 *      Tests: fetchPublicPassages; the public cards.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Client } from 'openapi-fetch';
import type { paths } from '@site/api/schema';
import { fetchPublicPassages } from '@site/components/where/public-api';
import { PassageCard } from '@site/components/where/PassageCard';
import { PlayCard } from '@site/components/where/PlayCard';

// Made-up open-ocean positions; never a real place.
const answer = {
  type: 'FeatureCollection',
  features: [
    {
      type: 'Feature',
      id: 'passage-0',
      geometry: {
        type: 'LineString',
        coordinates: [
          [-30, 1],
          [-29.9, 1.1],
        ],
      },
      properties: {
        startedAt: '2026-01-01T00:00:00Z',
        endedAt: '2026-01-01T06:00:00Z',
        times: ['2026-01-01T00:00:00Z', '2026-01-01T06:00:00Z'],
        distanceNm: 10,
      },
    },
    {
      type: 'Feature',
      id: 'passage-1',
      geometry: { type: 'LineString', coordinates: [[-30, 1]] },
      properties: {
        startedAt: '2026-01-02T00:00:00Z',
        endedAt: '2026-01-02T06:00:00Z',
        times: ['2026-01-02T00:00:00Z'],
        distanceNm: 1,
      },
    },
  ],
};

function clientAnswering(
  status: number,
  body: unknown,
): { client: Client<paths>; calls: string[] } {
  const calls: string[] = [];
  const client = {
    GET: (path: string) => {
      calls.push(path);
      return Promise.resolve(
        status === 200
          ? { data: body, response: new Response(null, { status }) }
          : { error: body, response: new Response(null, { status }) },
      );
    },
  } as unknown as Client<paths>;
  return { client, calls };
}

describe('fetchPublicPassages', () => {
  it('asks only for the public passages route', async () => {
    const { client, calls } = clientAnswering(200, answer);

    await fetchPublicPassages(client);

    expect(calls).toEqual(['/api/public/passages']);
  });

  it('maps passages to map legs numbered in order, with metres, and drops one with fewer than two points', async () => {
    const { client } = clientAnswering(200, answer);

    const result = await fetchPublicPassages(client);

    expect(result.ok).toBe(true);
    if (!result.ok) {
      return;
    }
    const [leg] = result.data.features;
    expect(result.data.features).toHaveLength(1);
    expect(leg?.properties.legIdx).toBe(0);
    expect(leg?.properties.distanceM).toBeCloseTo(18520, 0);
    expect(leg?.properties.times).toHaveLength(2);
    expect(leg?.geometry.coordinates[0]).toEqual([-30, 1]);
  });

  it('carries the privacy-rules-off flag, and an answer without it means the rules are on', async () => {
    const off = await fetchPublicPassages(
      clientAnswering(200, { ...answer, privacyRulesOff: true }).client,
    );
    const on = await fetchPublicPassages(clientAnswering(200, answer).client);

    expect(off.ok && off.data.privacyRulesOff).toBe(true);
    expect(on.ok && on.data.privacyRulesOff).toBeFalsy();
  });

  it('is an empty collection when nothing is public, and a failure is passed on', async () => {
    const empty = await fetchPublicPassages(
      clientAnswering(200, { type: 'FeatureCollection', features: [] }).client,
    );
    const failed = await fetchPublicPassages(clientAnswering(500, null).client);

    expect(empty.ok && empty.data.features).toEqual([]);
    expect(failed.ok).toBe(false);
  });
});

describe('the public cards', () => {
  it('the Passage card is titled Past passages and says so plainly when there are none', () => {
    const html = renderToStaticMarkup(
      <PassageCard
        heading="Past passages"
        items={[]}
        selectedId={null}
        onSelect={() => undefined}
        timeZone="UTC"
        message="No passages yet."
      />,
    );

    expect(html).toContain('Past passages');
    expect(html).toContain('No passages yet.');
    expect(html).toContain('role="status"');
  });

  it('the Play card with a message has no controls and no time labels', () => {
    const html = renderToStaticMarkup(
      <PlayCard
        title="No passage"
        startMs={0}
        endMs={0}
        player={{
          timeMs: 0,
          playing: false,
          speed: 100,
          setSpeed: () => undefined,
          setTimeMs: () => undefined,
          toggle: () => undefined,
        }}
        motion={null}
        colourBySpeed={false}
        onColourBySpeed={() => undefined}
        timeZone="UTC"
        message="No passages yet."
      />,
    );

    expect(html).toContain('No passages yet.');
    expect(html).not.toContain('type="range"');
    expect(html).not.toContain('1970');
  });
});
