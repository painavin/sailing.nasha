/*
 * Module Name
 *
 *      where.test.tsx
 *
 * Abstract
 *
 *      Tests: motionAt; formatting.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import type { Client } from 'openapi-fetch';
import type { paths } from '@site/api/schema';
import { renderToStaticMarkup } from 'react-dom/server';
import type { TrackFeature } from '@site/components/map/types';
import { LiveCard } from '@site/components/where/LiveCard';
import {
  LOAD_OLDER,
  LoadOlder,
  OLDER_NOT_SHOWN,
} from '@site/components/where/LoadOlder';
import { PassageCard } from '@site/components/where/PassageCard';
import { passageItems } from '@site/components/where/passage-items';
import { sampleStay } from './stay-fixtures';
import {
  pickFromMap,
  pickFromRow,
  PICK_A_PASSAGE,
  resolveSelectedId,
} from '@site/components/where/selection';
import {
  INITIAL_VISIBILITY,
  requestVisibility,
  VISIBILITY_ENDS_NOTE,
  VISIBILITY_FAILED,
  VISIBILITY_SIGNED_OUT,
  visibilityLabel,
  visibilityReducer,
} from '@site/components/where/passage-visibility';
import { VisibilityButton } from '@site/components/where/VisibilityButton';
import {
  formatAge,
  formatDegrees,
  formatDuration,
  formatPosition,
  lastStep,
  legStats,
  motionAt,
  pointsOf,
} from '@site/components/where/playback';

// Made-up positions in open ocean, labelled as sample data; never a real place.
function sampleLeg(id: string, legIdx: number): TrackFeature {
  return {
    type: 'Feature',
    id,
    geometry: {
      type: 'LineString',
      coordinates: [
        [0, 0],
        [0, 1],
        [1, 1],
      ],
    },
    properties: {
      startedAt: '2026-01-01T00:00:00Z',
      endedAt: '2026-01-01T20:00:00Z',
      times: [
        '2026-01-01T00:00:00Z',
        '2026-01-01T10:00:00Z',
        '2026-01-01T20:00:00Z',
      ],
      legIdx,
      distanceM: 111_120,
    },
  };
}

const legs = [sampleLeg('leg-0', 0), sampleLeg('leg-1', 1)];
const points = pointsOf(sampleLeg('leg-0', 0));

describe('motionAt', () => {
  it('interpolates halfway along the first step, heading north at 6 knots', () => {
    const motion = motionAt(points, Date.parse('2026-01-01T05:00:00Z'));

    expect(motion?.lat).toBeCloseTo(0.5, 5);
    expect(motion?.courseDeg).toBeCloseTo(0, 3);
    expect(motion?.speedKn).toBeCloseTo(6, 1);
  });

  it('stays on the end points outside the leg, and has nothing for fewer than two points', () => {
    expect(motionAt(points, 0)?.lat).toBe(0);
    expect(motionAt(points, Date.parse('2030-01-01T00:00:00Z'))?.lon).toBe(1);
    expect(motionAt(points.slice(0, 1), 0)).toBeNull();
    expect(motionAt([], 0)).toBeNull();
  });

  it('takes the last step for the last known GPS fix: east at 6 knots', () => {
    const step = lastStep(points);

    expect(step?.courseDeg).toBeCloseTo(90, 0);
    expect(step?.speedKn).toBeGreaterThan(5);
  });

  it('gives zero speed for two points at the same time rather than dividing by nothing', () => {
    const same = [
      { tMs: 1000, lon: 0, lat: 0 },
      { tMs: 1000, lon: 0, lat: 1 },
    ];

    expect(motionAt(same, 1000)?.speedKn).toBe(0);
  });
});

describe('formatting', () => {
  it('writes legs stats, with a dash for what is unknown', () => {
    const stats = legStats(sampleLeg('leg-0', 0));

    expect(stats.distanceNm).toBeCloseTo(60, 0);
    expect(stats.hours).toBe(20);
    expect(stats.averageKn).toBeCloseTo(3, 0);
    expect(formatDegrees(null)).toBe('–');
    expect(formatDegrees(359.6)).toBe('0°');
    expect(formatDuration(50)).toBe('2.1 days');
    expect(formatDuration(5)).toBe('5.0 h');
  });

  it('writes degrees and decimal minutes with hemisphere letters', () => {
    expect(formatPosition(10.5, -20.25)).toBe('10°30.000′N 20°15.000′W');
  });

  it('rounds an age down to minutes, hours or days, never to seconds', () => {
    expect(formatAge(5_000)).toBe('under a minute ago');
    expect(formatAge(60_000)).toBe('1 minute ago');
    expect(formatAge(3 * 3_600_000)).toBe('3 hours ago');
    expect(formatAge(72 * 3_600_000)).toBe('3 days ago');
  });
});

describe('LoadOlder', () => {
  const html = (older: Parameters<typeof LoadOlder>[0]['older']) =>
    renderToStaticMarkup(<LoadOlder older={older} />);

  it('is a real button while older passages remain, and busy but not disabled while loading', () => {
    const more = html({ phase: 'more', onLoad: vi.fn() });
    const loading = html({ phase: 'loading', onLoad: vi.fn() });

    expect(more).toContain('<button type="button"');
    expect(more).toContain(LOAD_OLDER);
    expect(more).toContain('aria-disabled="false"');
    expect(loading).toContain('aria-disabled="true"');
    expect(loading).not.toContain(' disabled');
  });

  it('says plainly that older passages are not shown at the cap, with no button', () => {
    const capped = html({ phase: 'capped', onLoad: vi.fn() });

    expect(capped).toContain(OLDER_NOT_SHOWN);
    expect(capped).not.toContain('<button');
  });

  it('tells a failed load as an alert and offers the button again', () => {
    const failed = html({ phase: 'failed', onLoad: vi.fn() });

    expect(failed).toContain('role="alert"');
    expect(failed).toContain('could not be loaded');
    expect(failed).toContain(LOAD_OLDER);
  });

  it('shows nothing when the whole log is loaded', () => {
    expect(html(undefined)).toBe('');
  });
});

describe('PassageCard', () => {
  it('lists newest first, marks only the picked row with aria-current, and has no Stay rows when there are no Stays', () => {
    const html = renderToStaticMarkup(
      <PassageCard
        items={passageItems(legs, [])}
        selectedId="leg-1"
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );

    expect(html.indexOf('Leg 2')).toBeLessThan(html.indexOf('Leg 1'));
    expect(html.match(/aria-current="true"/g)).toHaveLength(1);
    expect(html).toContain('data-card="passages"');
    expect(html).not.toContain('id="passages-heading"');
    expect(html).not.toContain('data-passage="stay"');
  });

  it('says why the list is empty, as a status', () => {
    const html = renderToStaticMarkup(
      <PassageCard
        items={[]}
        selectedId={null}
        onSelect={() => undefined}
        timeZone="UTC"
        message="No passages yet."
      />,
    );

    expect(html).toContain('role="status"');
    expect(html).toContain('No passages yet.');
  });
});

describe('LiveCard', () => {
  const gpsFix = { time: '2026-01-01T00:00:00Z', lon: 0, lat: 0 };
  const props = {
    gpsFix,
    motion: null,
    nowMs: Date.parse('2026-01-01T00:10:00Z'),
    onOpenChange: () => undefined,
    onFollow: () => undefined,
    narrow: false,
    timeZone: 'UTC',
    emptyText: 'No position has been received yet.',
  };

  it('is a last known GPS fix with its age: no live dot and no silent state', () => {
    const html = renderToStaticMarkup(<LiveCard {...props} open />);

    expect(html).toContain('Last GPS fix');
    expect(html).not.toMatch(/Crew|Public/);
    expect(html).toContain('10 minutes ago');
    expect(html).toContain('aria-expanded="true"');
    expect(html).toContain('Follow');
    expect(html).not.toMatch(/Live ·|silent|animate-pulse/i);
  });

  it('collapses to one line and says plainly when there is no GPS fix', () => {
    const strip = renderToStaticMarkup(<LiveCard {...props} open={false} />);
    const none = renderToStaticMarkup(
      <LiveCard {...props} gpsFix={null} open />,
    );

    expect(strip).toContain('aria-expanded="false"');
    expect(strip).not.toContain('Follow');
    expect(none).toContain('No position has been received yet.');
    expect(none).not.toContain('Follow');
  });
});

// Legs as the Owner gets them: the server sent each a publicVisible flag.
// Everyone else gets none.
function flagged(
  id: string,
  legIdx: number,
  publicVisible: boolean,
): TrackFeature {
  const leg = sampleLeg(id, legIdx);
  return { ...leg, properties: { ...leg.properties, publicVisible } };
}

describe('PassageCard visibility overlay', () => {
  const ownerLegs = [flagged('leg-0', 0, true), flagged('leg-1', 1, false)];
  const send = () => Promise.resolve({ ok: true as const, visible: false });

  const render = (legs: TrackFeature[] = ownerLegs, withCall = true) =>
    renderToStaticMarkup(
      <PassageCard
        items={passageItems(legs, [])}
        selectedId="leg-1"
        onSelect={() => undefined}
        timeZone="UTC"
        {...(withCall ? { onSetVisible: send } : {})}
      />,
    );

  it('gives the Owner a real button on every Leg card, collapsed and expanded, with the state and the action in its name', () => {
    const html = render();

    // leg-1 is the picked, expanded card (it shows From/To); leg-0 is
    // collapsed.
    expect(html).toContain('From ');
    expect(html.match(/data-visibility="/g)).toHaveLength(2);
    expect(html).toContain(`aria-label="${visibilityLabel(true)}"`);
    expect(html).toContain(`aria-label="${visibilityLabel(false)}"`);
    expect(html).toContain(`title="${visibilityLabel(false)}"`);
    expect(html).toContain(
      'the places it starts and ends can still show in the passages next to it',
    );
    // Never inside the row button: no closing tag of a row button sits after an
    // eye without its own opening.
    expect(html.match(/<button/g)).toHaveLength(4);
    expect(html.match(/<\/button>/g)).toHaveLength(4);
  });

  it("puts the eye on the From and To line of the open card, and keeps the collapsed card's own row for it", () => {
    const html = render();
    const open = html.slice(
      html.indexOf('From '),
      html.indexOf('</li>', html.indexOf('From ')),
    );
    const rows = html.split('<li ');

    // The open card (leg-1, the first row) has no extra row; its From and To
    // line keeps clear of the eye.
    expect(rows[1]).not.toContain('pb-14');
    expect(rows[1]).toContain('pr-12');
    expect(rows[1]).toContain('data-visibility');
    expect(open).toContain('data-visibility');
    // The collapsed card keeps the eye below its text.
    expect(rows[2]).toContain('pb-14');
    expect(rows[2]).not.toContain('pr-12');
  });

  it('draws the eye when visible and the slashed eye when hidden', () => {
    const visible = renderToStaticMarkup(
      <VisibilityButton visible pending={false} onToggle={() => undefined} />,
    );
    const hidden = renderToStaticMarkup(
      <VisibilityButton
        visible={false}
        pending={false}
        onToggle={() => undefined}
      />,
    );

    expect(visible).not.toContain('M4 4l16 16');
    expect(hidden).toContain('M4 4l16 16');
    expect(visible).toContain('aria-hidden="true"');
    expect(visible).toContain('size-9');
    expect(visible).toContain('rounded-xl');
    expect(visible).not.toContain('rounded-full');
    expect(visible).toContain('hover:bg-page');
    expect(visible).toContain('focus-visible:outline-3');
  });

  it('disables the button while its request is in flight', () => {
    const pending = renderToStaticMarkup(
      <VisibilityButton visible pending onToggle={() => undefined} />,
    );
    const idle = renderToStaticMarkup(
      <VisibilityButton visible pending={false} onToggle={() => undefined} />,
    );

    expect(pending).toContain('disabled=""');
    expect(pending).toContain('aria-busy="true"');
    expect(idle).not.toContain('disabled=""');
  });

  it('shows nothing to Crew, Lookout, Editor or the public: no call is given, so no card has an eye even with flags', () => {
    const html = render(ownerLegs, false);

    expect(html).not.toContain('data-visibility');
    expect(html).not.toMatch(/Hide it|Show it/);
  });

  it('shows nothing on a Leg the server sent no flag for', () => {
    const html = render([sampleLeg('leg-0', 0), flagged('leg-1', 1, true)]);

    expect(html.match(/data-visibility="/g)).toHaveLength(1);
  });

  it('labels each state with the action it takes, in plain words', () => {
    expect(visibilityLabel(true)).toMatch(
      /^Not hidden\. The public sees it only when the privacy rules allow\. Hide it\. /,
    );
    expect(visibilityLabel(false)).toMatch(
      /^Hidden from the public\. Show it\. /,
    );
    expect(visibilityLabel(true)).toContain(VISIBILITY_ENDS_NOTE);
    for (const text of [
      visibilityLabel(true),
      visibilityLabel(false),
      VISIBILITY_FAILED,
      VISIBILITY_SIGNED_OUT,
    ]) {
      expect(text).not.toMatch(/\bfix\b|decision|\bS\d|#\d/i);
    }
  });
});

describe('visibilityReducer', () => {
  it('goes pending on a click, applies only what the server confirmed, and ignores a second click meanwhile', () => {
    const started = visibilityReducer(INITIAL_VISIBILITY, {
      type: 'start',
      id: 'leg-0',
    });
    const second = visibilityReducer(started, { type: 'start', id: 'leg-1' });
    const done = visibilityReducer(started, {
      type: 'done',
      id: 'leg-0',
      visible: false,
    });

    expect(started.pendingId).toBe('leg-0');
    expect(second).toBe(started);
    expect(done).toEqual({
      pendingId: null,
      confirmed: { 'leg-0': false },
      failed: null,
    });
  });

  it('keeps the old state on a failure and says why in plain words, until the next try', () => {
    const started = visibilityReducer(INITIAL_VISIBILITY, {
      type: 'start',
      id: 'leg-0',
    });
    const failed = visibilityReducer(started, {
      type: 'failed',
      id: 'leg-0',
      message: VISIBILITY_FAILED,
    });
    const retry = visibilityReducer(failed, { type: 'start', id: 'leg-0' });

    expect(failed).toEqual({
      pendingId: null,
      confirmed: {},
      failed: { id: 'leg-0', message: VISIBILITY_FAILED },
    });
    expect(retry.failed).toBeNull();
  });
});

describe('requestVisibility', () => {
  function clientAnswering(response: Response, data?: unknown) {
    const put = vi.fn(() =>
      Promise.resolve({
        response,
        data,
        error: response.ok ? undefined : { title: 'x' },
      }),
    );
    return { client: { PUT: put } as unknown as Client<paths>, put };
  }

  it('sends the passage id in the path and the wanted state in the body', async () => {
    const { client, put } = clientAnswering(
      new Response(null, { status: 200 }),
      {
        visible: false,
      },
    );

    const outcome = await requestVisibility(
      client,
      'segment:nasha:leg:1',
      false,
    );

    expect(outcome).toEqual({ ok: true, visible: false });
    expect(put).toHaveBeenCalledWith(
      '/api/tracking/passages/{segmentId}/visibility',
      {
        params: { path: { segmentId: 'segment:nasha:leg:1' } },
        body: { visible: false },
      },
    );
  });

  it("shows the server's words for a 409 Busy and keeps nothing changed", async () => {
    const detail = 'Processing is running, try again in a few minutes.';
    const put = vi.fn(() =>
      Promise.resolve({
        response: new Response(null, { status: 409 }),
        error: { title: 'Conflict', detail },
      }),
    );

    const outcome = await requestVisibility(
      { PUT: put } as unknown as Client<paths>,
      'a',
      false,
    );

    expect(outcome).toEqual({ ok: false, message: detail });
  });

  it('answers a plain message for a refusal, a server error and no answer at all', async () => {
    const forbidden = await requestVisibility(
      clientAnswering(new Response(null, { status: 403 })).client,
      'a',
      true,
    );
    const broken = await requestVisibility(
      clientAnswering(new Response(null, { status: 500 })).client,
      'a',
      true,
    );
    const offline = await requestVisibility(
      {
        PUT: () => Promise.reject(new TypeError('offline')),
      } as unknown as Client<paths>,
      'a',
      true,
    );

    expect(forbidden).toEqual({ ok: false, message: VISIBILITY_SIGNED_OUT });
    expect(broken).toEqual({ ok: false, message: VISIBILITY_FAILED });
    expect(offline).toEqual({ ok: false, message: VISIBILITY_FAILED });
  });
});

describe('selection', () => {
  const legs = [sampleLeg('leg-0', 0), sampleLeg('leg-1', 1)];

  it('opens the newest passage until the visitor chooses, and none once it was put away', () => {
    expect(resolveSelectedId(legs, [], undefined)).toBe('leg-1');
    expect(resolveSelectedId(legs, [], 'leg-0')).toBe('leg-0');
    expect(resolveSelectedId(legs, [], 'gone')).toBe('leg-1');
    expect(resolveSelectedId(legs, [], null)).toBeNull();
    expect(resolveSelectedId([], [], undefined)).toBeNull();
    expect(
      resolveSelectedId(
        legs,
        [sampleStay('stay-0', '2026-01-02T00:00:00Z')],
        'stay-0',
      ),
    ).toBe('stay-0');
  });

  it('puts the open passage away on a second click and opens any other', () => {
    expect(pickFromRow('leg-1', 'leg-1')).toBeNull();
    expect(pickFromRow('leg-1', 'leg-0')).toBe('leg-0');
    expect(pickFromRow(null, 'leg-1')).toBe('leg-1');
  });

  it('lets the map open a passage and sends an empty-map click back to the newest', () => {
    expect(pickFromMap('leg-0')).toBe('leg-0');
    expect(pickFromMap(null)).toBeUndefined();
    expect(PICK_A_PASSAGE).toBe('Pick a passage to play it.');
  });
});
