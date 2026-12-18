/*
 * Module Name
 *
 *      VisitsCard.test.tsx
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      Tests: the Stats visits card draws nothing before the role is known or
 *      for anyone but the Owner, and draws
 *      each of its states.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import {
  VISITS_EMPTY,
  VISITS_END,
  VISITS_FAILED,
  VISITS_LOADING,
  VISITS_LOCAL,
  VisitsView,
  type VisitsState,
} from '@site/components/stats/VisitsCard';
import {
  formatSeconds,
  toVisitStats,
  type VisitPeriod,
  type VisitStatsResponse,
  orderedPeriods,
  placeLabel,
} from '@site/components/stats/visits-model';

function period(name: string, visits: number): VisitPeriod {
  return {
    period: name,
    visits,
    botVisits: 2,
    averageSeconds: 75,
    totalSeconds: 75 * visits,
    topPages: [{ name: '/our-story/', visits }],
    topPlaces: [{ city: 'Miami', region: 'Florida', country: 'US', visits }],
  };
}

const STATS: VisitStatsResponse = {
  available: true,
  periods: [period('30d', 30), period('today', 1), period('7d', 7)],
  latest: [
    {
      at: '2026-12-17T15:00:00Z',
      city: 'Miami',
      region: 'Florida',
      country: 'US',
      path: '/stats/',
      visibleSeconds: 12,
      isBot: true,
    },
  ],
  latestNext: null,
  lifetime: {
    visits: 500,
    totalSeconds: 9000,
    lastRolledAt: null,
    regions: [
      {
        country: 'US',
        region: 'Florida',
        visits: 400,
        totalSeconds: 7000,
        pages: [{ path: '/', visits: 300, totalSeconds: 4000 }],
      },
    ],
  },
};

function draw(state: VisitsState): string {
  return renderToStaticMarkup(<VisitsView state={state} />);
}

describe('VisitsView', () => {
  it('draws nothing until the Owner is known', () => {
    expect(draw({ phase: 'checking' })).toBe('');
    expect(draw({ phase: 'hidden' })).toBe('');
  });

  it('says it is loading, and when loading failed', () => {
    expect(draw({ phase: 'loading' })).toContain(VISITS_LOADING);
    const failed = draw({ phase: 'failed' });
    expect(failed).toContain(VISITS_FAILED);
    expect(failed).toContain('role="alert"');
  });

  it('says there is no visit data in Local when it is not available', () => {
    const html = draw({
      phase: 'ready',
      timeZone: 'America/New_York',
      stats: { ...STATS, available: false, periods: [], latest: [] },
    });
    expect(html).toContain(VISITS_LOCAL);
    expect(html).toContain('No visit data in Local');
  });

  it('says so when nothing has been recorded', () => {
    const html = draw({
      phase: 'ready',
      timeZone: 'UTC',
      stats: {
        ...STATS,
        periods: [period('today', 0)].map((item) => ({
          ...item,
          botVisits: 0,
        })),
        latest: [],
        lifetime: {
          visits: 0,
          totalSeconds: 0,
          lastRolledAt: null,
          regions: [],
        },
      },
    });
    expect(html).toContain(VISITS_EMPTY);
  });

  it('draws periods, latest visits and lifetime regions', () => {
    const html = draw({
      phase: 'ready',
      stats: STATS,
      timeZone: 'America/New_York',
    });
    expect(html.indexOf('Today')).toBeLessThan(html.indexOf('Last 7 days'));
    expect(html.indexOf('Last 7 days')).toBeLessThan(
      html.indexOf('Last 30 days'),
    );
    expect(html).toContain('Miami, Florida, US');
    expect(html).toContain('17 Dec 2026, 10:00');
    expect(html).toContain('<details');
    expect(html).toContain('Florida, US');
    expect(html).toContain('/stats/');
    expect(html).toContain('Bot');
    expect(html).toContain('<th scope="col"');
  });

  it('heads the list without a count and ends it with a note', () => {
    const html = draw({ phase: 'ready', stats: STATS, timeZone: 'UTC' });
    expect(html).toContain('Latest visits (times in the boat');
    expect(html).not.toMatch(/Latest \d+ visits/);
    expect(html).toContain(VISITS_END);
    expect(html).not.toContain('Load older visits');
  });

  it('offers a button to load older visits while there are some', () => {
    const html = draw({
      phase: 'ready',
      stats: { ...STATS, latestNext: '2026-12-17T15:00:00Z' },
      timeZone: 'UTC',
    });
    expect(html).toContain('Load older visits');
    expect(html).not.toContain(VISITS_END);
  });
});

describe('visit card helpers', () => {
  it('words places and times', () => {
    expect(placeLabel(null, 'Florida', 'US')).toBe('Florida, US');
    expect(placeLabel(null, null, null)).toBe('Unknown place');
    expect(formatSeconds(45)).toBe('45 s');
    expect(formatSeconds(192)).toBe('3 min 12 s');
    expect(formatSeconds(7500)).toBe('2 h 5 min');
    expect(formatSeconds(Number.NaN)).toBe('0 s');
  });

  it('orders periods and reads numbers sent as strings', () => {
    expect(orderedPeriods(STATS.periods).map((item) => item.period)).toEqual([
      'today',
      '7d',
      '30d',
    ]);
    const read: VisitStatsResponse = toVisitStats({
      ...STATS,
      periods: [{ ...period('7d', 7), visits: '7', averageSeconds: '75.5' }],
      lifetime: { ...STATS.lifetime, visits: '500' },
    });
    expect(read.periods[0]?.visits).toBe(7);
    expect(read.periods[0]?.averageSeconds).toBe(75.5);
    expect(read.lifetime.visits).toBe(500);
  });
});
