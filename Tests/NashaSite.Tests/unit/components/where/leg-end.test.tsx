/*
 * Module Name
 *
 *      leg-end.test.tsx
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      Tests: the Owner's end-of-Leg button on the newest Leg's card, its
 *      call and its small state.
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
import {
  INITIAL_LEG_END,
  LEG_END_FAILED,
  LEG_END_SIGNED_OUT,
  legEndLabel,
  legEndReducer,
  requestLegEnd,
} from '@site/components/where/leg-end-api';
import { LegEndButton } from '@site/components/where/LegEndButton';
import { PassageCard } from '@site/components/where/PassageCard';
import { passageItems } from '@site/components/where/passage-items';

// A made-up Leg as the Owner gets it: flag, open and ended-by-hand state.
function leg(
  id: string,
  legIdx: number,
  state: { open?: boolean; endedByOwner?: boolean; owner?: boolean } = {},
): TrackFeature {
  return {
    type: 'Feature',
    id,
    geometry: {
      type: 'LineString',
      coordinates: [
        [0, 0],
        [1, 1],
      ],
    },
    properties: {
      startedAt: `2026-01-0${(legIdx + 1).toString()}T00:00:00Z`,
      endedAt: `2026-01-0${(legIdx + 1).toString()}T20:00:00Z`,
      times: ['2026-01-01T00:00:00Z', '2026-01-01T20:00:00Z'],
      legIdx,
      ...(state.owner === false ? {} : { publicVisible: true }),
      open: state.open ?? false,
      ...(state.endedByOwner === undefined
        ? {}
        : { endedByOwner: state.endedByOwner }),
    },
  };
}

const done = () => Promise.resolve({ ok: true as const, ended: true });

function render(legs: TrackFeature[], withCall = true) {
  return renderToStaticMarkup(
    <PassageCard
      items={passageItems(legs, [])}
      selectedId={null}
      onSelect={() => undefined}
      timeZone="UTC"
      onSetVisible={() => Promise.resolve({ ok: true, visible: true })}
      {...(withCall ? { onSetLegEnded: done } : {})}
    />,
  );
}

describe('the end-of-Leg button on the card', () => {
  it('reads "End this Leg here" on the newest open Leg, as a real button with the same words as its tooltip', () => {
    const html = render([leg('a', 0), leg('b', 1, { open: true })]);

    expect(html.match(/data-leg-end="open"/g)).toHaveLength(1);
    expect(html).toContain('aria-label="End this Leg here"');
    expect(html).toContain('title="End this Leg here"');
  });

  it('reads "Reopen this Leg" on a Leg closed by the mark', () => {
    const html = render([leg('a', 0), leg('b', 1, { endedByOwner: true })]);

    expect(html).toContain('data-leg-end="ended"');
    expect(html).toContain('aria-label="Reopen this Leg"');
    expect(html).not.toContain('End this Leg here');
  });

  it('is on the newest Leg only: an older Leg and a Leg that a later Leg follows have none', () => {
    const html = render([
      leg('a', 0, { endedByOwner: true }),
      leg('b', 1, { open: true }),
    ]);

    expect(html.match(/data-leg-end=/g)).toHaveLength(1);
    expect(html).toContain('data-leg-end="open"');
  });

  it('is not offered on a Leg that closed by itself', () => {
    expect(render([leg('a', 0), leg('b', 1)])).not.toContain('data-leg-end');
  });

  it('is shown to the Owner only: no call, or no flag from the server, means no button', () => {
    const legs = [leg('a', 0, { open: true })];

    expect(render(legs, false)).not.toContain('data-leg-end');
    expect(render([leg('a', 0, { open: true, owner: false })])).not.toContain(
      'data-leg-end',
    );
  });

  it('is its own button, never inside the row, the size of the eye, and disabled and busy while it saves', () => {
    const idle = renderToStaticMarkup(
      <LegEndButton ended={false} pending={false} onToggle={() => undefined} />,
    );
    const busy = renderToStaticMarkup(
      <LegEndButton ended pending onToggle={() => undefined} />,
    );

    expect(idle).toContain('size-9');
    expect(idle).toContain('focus-visible:outline-3');
    expect(idle).toContain('aria-hidden="true"');
    expect(busy).toContain('disabled=""');
    expect(busy).toContain('aria-busy="true"');
    expect(idle).not.toContain('disabled=""');
    const html = render([leg('a', 0, { open: true })]);
    expect(html.match(/<button/g)).toHaveLength(3);
    expect(html.match(/<\/button>/g)).toHaveLength(3);
  });

  it('says what it does in plain words, with no ids or item numbers', () => {
    for (const text of [
      legEndLabel(true),
      legEndLabel(false),
      LEG_END_FAILED,
      LEG_END_SIGNED_OUT,
    ]) {
      expect(text).not.toMatch(/\bfix\b|decision|\bS\d|#\d/i);
    }
  });
});

describe('legEndReducer', () => {
  it('goes pending on a press, takes only what the server confirmed, and ignores a second press meanwhile', () => {
    const started = legEndReducer(INITIAL_LEG_END, { type: 'start', id: 'a' });
    const second = legEndReducer(started, { type: 'start', id: 'b' });
    const confirmed = legEndReducer(started, {
      type: 'done',
      id: 'a',
      ended: true,
    });

    expect(started.pendingId).toBe('a');
    expect(second).toBe(started);
    expect(confirmed).toEqual({
      pendingId: null,
      confirmed: { a: true },
      failed: null,
    });
  });

  it('keeps the old state on a failure and says why until the next try', () => {
    const started = legEndReducer(INITIAL_LEG_END, { type: 'start', id: 'a' });
    const failed = legEndReducer(started, {
      type: 'failed',
      id: 'a',
      message: LEG_END_FAILED,
    });

    expect(failed.pendingId).toBeNull();
    expect(failed.confirmed).toEqual({});
    expect(failed.failed).toEqual({ id: 'a', message: LEG_END_FAILED });
    expect(legEndReducer(failed, { type: 'start', id: 'a' }).failed).toBeNull();
  });
});

describe('requestLegEnd', () => {
  const answering = (status: number, data?: unknown, detail?: string) => {
    const put = vi.fn(() =>
      Promise.resolve({
        response: new Response(null, { status }),
        data,
        error: status < 400 ? undefined : { title: 'x', detail },
      }),
    );
    return { client: { PUT: put } as unknown as Client<paths>, put };
  };

  it('sends the id in the path and the wanted state in the body', async () => {
    const { client, put } = answering(200, { ended: true });

    const outcome = await requestLegEnd(client, 'segment:nasha:leg:1', true);

    expect(outcome).toEqual({ ok: true, ended: true });
    expect(put).toHaveBeenCalledWith(
      '/api/tracking/passages/{segmentId}/owner-end',
      {
        params: { path: { segmentId: 'segment:nasha:leg:1' } },
        body: { ended: true },
      },
    );
  });

  it("shows the server's words for a Busy 409 and for a Leg that is no longer the newest", async () => {
    const busy = 'Processing is running, try again in a few minutes.';
    const stale = 'Only the newest Leg can be ended here or reopened.';

    expect(
      await requestLegEnd(answering(409, undefined, busy).client, 'a', true),
    ).toEqual({ ok: false, message: busy });
    expect(
      await requestLegEnd(answering(400, undefined, stale).client, 'a', true),
    ).toEqual({ ok: false, message: stale });
  });

  it('answers a plain message for a sign-out, a refusal, a server error and no answer', async () => {
    expect(await requestLegEnd(answering(401).client, 'a', true)).toEqual({
      ok: false,
      message: LEG_END_SIGNED_OUT,
    });
    for (const status of [404, 500]) {
      expect(await requestLegEnd(answering(status).client, 'a', true)).toEqual({
        ok: false,
        message: LEG_END_FAILED,
      });
    }
    const offline = {
      PUT: () => Promise.reject(new TypeError('offline')),
    } as unknown as Client<paths>;
    expect(await requestLegEnd(offline, 'a', true)).toEqual({
      ok: false,
      message: LEG_END_FAILED,
    });
  });
});
