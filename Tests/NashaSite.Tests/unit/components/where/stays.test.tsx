/*
 * Module Name
 *
 *      stays.test.tsx
 *
 * Abstract
 *
 *      Tests: the Passages list in time order; the Owner kind choice on a Stay
 *      card.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import type { Client } from 'openapi-fetch';
import { renderToStaticMarkup } from 'react-dom/server';
import type { paths } from '@site/api/schema';
import { formatNights, nightsBetween } from '@site/components/map/geo';
import {
  fitStay,
  STAY_FIT_MAX_ZOOM,
  stayBounds,
} from '@site/components/map/fit';
import {
  STAY_KIND_LABEL,
  STAY_KINDS,
  stayKindOf,
  stayLabel,
  withKind,
} from '@site/components/map/stay-kind';
import type { TrackFeature } from '@site/components/map/types';
import {
  PassageCard,
  type StayKindControl,
} from '@site/components/where/PassageCard';
import { passageItems } from '@site/components/where/passage-items';
import { fetchPublicPassages } from '@site/components/where/public-api';
import {
  pickFromRow,
  resolveSelectedId,
} from '@site/components/where/selection';
import { sampleStay } from './stay-fixtures';
import { StayKindButton } from '@site/components/where/StayKindButton';
import { StayKindIcon } from '@site/components/map/stay-kind-icons';
import {
  INITIAL_STAY_KIND,
  requestStayKind,
  STAY_KIND_FAILED,
  STAY_KIND_SIGNED_OUT,
  stayKindReducer,
} from '@site/components/where/stay-kind-api';

function leg(id: string, legIdx: number, startedAt: string): TrackFeature {
  return {
    type: 'Feature',
    id,
    geometry: {
      type: 'LineString',
      coordinates: [
        [-30, 1],
        [-29.9, 1.1],
      ],
    },
    properties: {
      startedAt,
      endedAt: startedAt,
      times: [startedAt, startedAt],
      legIdx,
      distanceM: 18_520,
    },
  };
}

const idle: StayKindControl = {
  onChange: () => undefined,
  pending: null,
  failed: null,
};

describe('the Passages list in time order', () => {
  it('puts Legs and Stays together oldest first, a Leg before a Stay that starts with it', () => {
    const items = passageItems(
      [
        leg('leg-0', 0, '2026-01-01T00:00:00Z'),
        leg('leg-1', 1, '2026-01-05T00:00:00Z'),
      ],
      [
        sampleStay('stay-0', '2026-01-02T00:00:00Z'),
        sampleStay('stay-1', '2026-01-05T00:00:00Z'),
      ],
    );

    expect(items.map((item) => item.id)).toEqual([
      'leg-0',
      'stay-0',
      'leg-1',
      'stay-1',
    ]);
  });

  it('shows the newest first with a Stay row that carries its kind and aria-current when picked', () => {
    const html = renderToStaticMarkup(
      <PassageCard
        items={passageItems(
          [leg('leg-0', 0, '2026-01-01T00:00:00Z')],
          [sampleStay('stay-0', '2026-01-02T00:00:00Z', { kind: 'Anchor' })],
        )}
        selectedId="stay-0"
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );

    expect(html.indexOf('data-passage="stay"')).toBeLessThan(
      html.indexOf('data-passage="leg"'),
    );
    expect(html.match(/aria-current="true"/g)).toHaveLength(1);
    expect(html).toContain('At anchor');
    // The Public gets no radio group and no eye.
    expect(html).not.toContain('type="radio"');
    expect(html).not.toContain('data-visibility');
  });

  it('writes nights only where the data has them, and the position where it has one', () => {
    const crew = renderToStaticMarkup(
      <PassageCard
        items={passageItems(
          [],
          [sampleStay('stay-0', '2026-01-02T00:00:00Z', { nights: 2 })],
        )}
        selectedId="stay-0"
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );
    const open = renderToStaticMarkup(
      <PassageCard
        items={passageItems([], [sampleStay('stay-0', '2026-01-02T00:00:00Z')])}
        selectedId="stay-0"
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );

    expect(crew).toContain('2 nights');
    expect(crew).toContain('Nights');
    expect(open).not.toMatch(/night/i);
    expect(open).toContain('Position');
  });

  it('shows no night count for a Laid up Stay, in the card or the row line, and names its kind', () => {
    const laid = sampleStay('stay-0', '2026-01-02T00:00:00Z', {
      nights: 400,
      kind: 'LaidUp',
    });
    const html = renderToStaticMarkup(
      <PassageCard
        items={passageItems([], [laid])}
        selectedId="stay-0"
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );

    expect(html).toContain('Laid up');
    expect(html).not.toMatch(/night/i);
    expect(html).toContain('Duration');
  });

  it('selects a Stay like a Leg: a second click puts it away', () => {
    const legs = [leg('leg-0', 0, '2026-01-01T00:00:00Z')];
    const stays = [sampleStay('stay-0', '2026-01-02T00:00:00Z')];

    expect(resolveSelectedId(legs, stays, 'stay-0')).toBe('stay-0');
    expect(pickFromRow('stay-0', 'stay-0')).toBeNull();
    expect(
      resolveSelectedId(legs, stays, pickFromRow('stay-0', 'stay-0')),
    ).toBeNull();
  });
});

describe('the Owner kind choice on a Stay card', () => {
  const ownerStay = sampleStay('stay-0', '2026-01-02T00:00:00Z', {
    publicVisible: true,
    kindSource: 'Owner',
    kind: 'Mooring',
  });
  const render = (stayKind: StayKindControl | undefined, stay = ownerStay) =>
    renderToStaticMarkup(
      <PassageCard
        items={passageItems([], [stay])}
        selectedId="stay-0"
        onSelect={() => undefined}
        timeZone="UTC"
        onSetVisible={() => Promise.resolve({ ok: true, visible: true })}
        {...(stayKind === undefined ? {} : { stayKind })}
      />,
    );

  it('gives the Owner one button naming the kind and the way to change it, beside the eye', () => {
    const html = render(idle);

    expect(html).not.toContain('type="radio"');
    expect(html).toContain('aria-label="Kind of stay: On a mooring. Change"');
    expect(html).toContain('aria-haspopup="menu"');
    expect(html).toContain('data-stay-kind-icon="Mooring"');
    expect(html).not.toContain('Set by you');
    expect(html).toContain('data-visibility="visible"');
  });

  it('shows no button to anyone the server sent no Owner flag, even with the call', () => {
    const html = render(idle, sampleStay('stay-0', '2026-01-02T00:00:00Z'));

    expect(html).not.toContain('Kind of stay');
    expect(html).not.toContain('data-stay-kind-icon');
    expect(html).not.toContain('Set by you');
    expect(html).not.toContain('data-visibility');
  });

  it('shows the kind being saved, says so, and puts a failure in words', () => {
    const saving = render({
      ...idle,
      pending: { id: 'stay-0', kind: 'Anchor' },
    });
    const failed = render({
      ...idle,
      failed: { id: 'stay-0', message: STAY_KIND_FAILED },
    });

    expect(saving).toContain('Kind of stay: At anchor. Change');
    expect(saving).toContain('aria-busy="true"');
    expect(saving).toContain('Saving…');
    expect(failed).toContain('role="alert"');
    expect(failed).toContain(STAY_KIND_FAILED);
  });

  it('does not say "set by you" for a default or detected kind', () => {
    const html = renderToStaticMarkup(
      <StayKindButton
        stayId="a"
        kind="Marina"
        pendingKind={null}
        onChange={() => undefined}
      />,
    );

    expect(html).not.toContain('Set by you');
    expect(html).toContain('Kind of stay: In a marina. Change');
  });

  it('draws a different icon for each kind, decorative and in the current colour', () => {
    const drawn = (['Anchor', 'Mooring', 'Marina', 'LaidUp'] as const).map(
      (kind) => renderToStaticMarkup(<StayKindIcon kind={kind} />),
    );

    expect(new Set(drawn).size).toBe(4);
    for (const html of drawn) {
      expect(html).toContain('aria-hidden="true"');
      expect(html).toContain('stroke="currentColor"');
    }
  });
});

describe('stayKindReducer', () => {
  it('goes pending, keeps what the server confirmed, and ignores a second pick meanwhile', () => {
    const started = stayKindReducer(INITIAL_STAY_KIND, {
      type: 'start',
      id: 'a',
      kind: 'Anchor',
    });
    const ignored = stayKindReducer(started, {
      type: 'start',
      id: 'b',
      kind: 'Mooring',
    });
    const done = stayKindReducer(started, {
      type: 'done',
      id: 'a',
      kind: 'Anchor',
      source: 'Owner',
    });

    expect(ignored).toBe(started);
    expect(done.pending).toBeNull();
    expect(done.confirmed.a).toEqual({ kind: 'Anchor', source: 'Owner' });
  });

  it('keeps the old kind on a failure and says why until the next try', () => {
    const started = stayKindReducer(INITIAL_STAY_KIND, {
      type: 'start',
      id: 'a',
      kind: 'Anchor',
    });
    const failed = stayKindReducer(started, {
      type: 'failed',
      id: 'a',
      message: STAY_KIND_FAILED,
    });
    const retried = stayKindReducer(failed, {
      type: 'start',
      id: 'a',
      kind: 'Mooring',
    });

    expect(failed.confirmed).toEqual({});
    expect(failed.failed).toEqual({ id: 'a', message: STAY_KIND_FAILED });
    expect(retried.failed).toBeNull();
  });
});

describe('requestStayKind', () => {
  function answering(status: number, data?: unknown) {
    const put = vi.fn(() =>
      Promise.resolve({
        response: new Response(null, { status }),
        data,
        error: status === 200 ? undefined : { title: 'x' },
      }),
    );
    return { client: { PUT: put } as unknown as Client<paths>, put };
  }

  it('sends the Stay id in the path and the kind in the body, and reads the answer', async () => {
    const { client, put } = answering(200, { kind: 'Anchor', source: 'Owner' });

    const outcome = await requestStayKind(
      client,
      'segment:nasha:stay:1',
      'Anchor',
    );

    expect(outcome).toEqual({ ok: true, kind: 'Anchor', source: 'Owner' });
    expect(put).toHaveBeenCalledWith('/api/tracking/stays/{segmentId}/kind', {
      params: { path: { segmentId: 'segment:nasha:stay:1' } },
      body: { kind: 'Anchor' },
    });
  });

  it("shows the server's words for a 409 Busy", async () => {
    const detail = 'Processing is running, try again in a few minutes.';
    const put = vi.fn(() =>
      Promise.resolve({
        response: new Response(null, { status: 409 }),
        error: { title: 'Conflict', detail },
      }),
    );

    const outcome = await requestStayKind(
      { PUT: put } as unknown as Client<paths>,
      'a',
      'Anchor',
    );

    expect(outcome).toEqual({ ok: false, message: detail });
  });

  it('answers a plain message for a refusal and for a server error', async () => {
    const forbidden = await requestStayKind(
      answering(403).client,
      'a',
      'Anchor',
    );
    const broken = await requestStayKind(answering(500).client, 'a', 'Anchor');

    expect(forbidden).toEqual({ ok: false, message: STAY_KIND_SIGNED_OUT });
    expect(broken).toEqual({ ok: false, message: STAY_KIND_FAILED });
  });
});

describe('Stay kind words and nights', () => {
  it('reads a kind from text, defaulting to Marina, and writes it into the label', () => {
    expect(stayKindOf('Mooring')).toBe('Mooring');
    expect(stayKindOf('nonsense')).toBe('Marina');
    expect(stayKindOf(null)).toBe('Marina');
    expect(stayKindOf('LaidUp')).toBe('LaidUp');
    expect(stayLabel('LaidUp', false)).toBe('Stay laid up');
    expect(STAY_KINDS).toEqual(['Anchor', 'Mooring', 'Marina', 'LaidUp']);
    expect(STAY_KIND_LABEL.LaidUp).toBe('Laid up');
    expect(stayLabel('Anchor', false)).toBe('Stay at anchor');
    expect(stayLabel('Mooring', true)).toBe(
      'Stay on a mooring · tracker off, position approximate',
    );
    expect(
      withKind(sampleStay('a', '2026-01-01T00:00:00Z'), 'Anchor', 'Owner'),
    ).toMatchObject({
      kind: 'Anchor',
      kindSource: 'Owner',
      label: 'Stay at anchor',
    });
  });

  it('counts local midnights in the boat zone, not UTC ones', () => {
    // 23:30 and 00:30 in New York are the same UTC day but one night apart.
    expect(
      nightsBetween(
        '2026-01-02T04:30:00Z',
        '2026-01-02T05:30:00Z',
        'America/New_York',
      ),
    ).toBe(1);
    expect(
      nightsBetween('2026-01-02T04:30:00Z', '2026-01-02T05:30:00Z', 'UTC'),
    ).toBe(0);
    expect(
      nightsBetween('2026-01-01T12:00:00Z', '2026-01-04T12:00:00Z', 'UTC'),
    ).toBe(3);
    expect(nightsBetween('bad', '2026-01-04T12:00:00Z', 'UTC')).toBeNull();
    expect(formatNights(1)).toBe('1 night');
    expect(formatNights(3)).toBe('3 nights');
  });
});

describe('fitting a Stay', () => {
  it('fits its radius when it has one, and a fixed one around the point when it has none', () => {
    const withRadius = stayBounds({ lon: -30, lat: 1, radiusM: 1000 });
    const none = stayBounds({ lon: -30, lat: 1 });
    const tiny = stayBounds({ lon: -30, lat: 1, radiusM: 5 });

    const width = (bounds: readonly number[]) =>
      (bounds[2] ?? 0) - (bounds[0] ?? 0);
    expect(width(withRadius)).toBeGreaterThan(width(none));
    expect(width(tiny)).toBeCloseTo(
      width(stayBounds({ lon: -30, lat: 1, radiusM: 150 })),
    );
    expect(width(none)).toBeGreaterThan(0);
  });

  it('asks the map for a capped zoom with the page padding', () => {
    const fitBounds = vi.fn();
    const padding = { top: 190, right: 50, bottom: 50, left: 50 };

    fitStay(
      { fitBounds },
      sampleStay('a', '2026-01-01T00:00:00Z'),
      padding,
      false,
    );

    expect(fitBounds).toHaveBeenCalledWith(expect.any(Array), {
      padding,
      maxZoom: STAY_FIT_MAX_ZOOM,
      animate: false,
    });
  });
});

describe('the public answer with Stays', () => {
  it('maps its Stays to the same shape, with a kind, no radius and no Owner flag, and sorts them', async () => {
    const client = {
      GET: () =>
        Promise.resolve({
          data: {
            type: 'FeatureCollection',
            features: [],
            privacyRulesOff: false,
            stays: [
              {
                id: 'late',
                kind: 'Anchor',
                startedAt: '2026-01-05T00:00:00Z',
                endedAt: '2026-01-06T00:00:00Z',
                latitude: 1.2,
                longitude: -29.8,
              },
              {
                id: 'early',
                kind: 'Odd',
                startedAt: '2026-01-01T00:00:00Z',
                endedAt: '2026-01-02T00:00:00Z',
                latitude: '1.3',
                longitude: '-29.7',
              },
              {
                id: 'bad',
                kind: 'Anchor',
                startedAt: '2026-01-03T00:00:00Z',
                endedAt: '2026-01-04T00:00:00Z',
                latitude: 'x',
                longitude: 1,
              },
            ],
          },
          response: new Response(null, { status: 200 }),
        }),
    } as unknown as Client<paths>;

    const result = await fetchPublicPassages(client);

    expect(result.ok).toBe(true);
    if (!result.ok) {
      return;
    }
    expect(result.data.stays.map((stay) => [stay.id, stay.kind])).toEqual([
      ['early', 'Marina'],
      ['late', 'Anchor'],
    ]);
    expect(result.data.stays[0]).not.toHaveProperty('radiusM');
    expect(result.data.stays[0]).not.toHaveProperty('publicVisible');
  });
});
