/*
 * Module Name
 *
 *      visits-model.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      What the Stats visits card shows: the wording of a place and a time
 *      spent, and how the Owner's answer is read.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { components } from '../../api/schema';
import { toNumber } from '../logbook/data/logbook-api';

type Schemas = components['schemas'];

// The generated records with their numbers read as numbers (the API sends int64
// and double as number or string).
export interface VisitCount {
  name: string;
  visits: number;
}

export interface VisitPlaceCount {
  city: string | null;
  region: string | null;
  country: string | null;
  visits: number;
}

export interface VisitPeriod {
  period: string;
  visits: number;
  botVisits: number;
  averageSeconds: number;
  totalSeconds: number;
  topPages: VisitCount[];
  topPlaces: VisitPlaceCount[];
}

export interface VisitLine {
  at: string;
  city: string | null;
  region: string | null;
  country: string | null;
  path: string;
  visibleSeconds: number;
  isBot: boolean;
}

export interface VisitPageTotal {
  path: string;
  visits: number;
  totalSeconds: number;
}

export interface VisitRegionTotal {
  country: string | null;
  region: string | null;
  visits: number;
  totalSeconds: number;
  pages: VisitPageTotal[];
}

export interface VisitLifetime {
  visits: number;
  totalSeconds: number;
  lastRolledAt: string | null;
  regions: VisitRegionTotal[];
}

export interface VisitStatsResponse {
  available: boolean;
  periods: VisitPeriod[];
  latest: VisitLine[];
  // The "before" of the next page of older visits; null when there is none.
  latestNext: string | null;
  lifetime: VisitLifetime;
}

export interface VisitLatestPage {
  lines: VisitLine[];
  next: string | null;
}

function toVisitLine(line: Schemas['VisitLine']): VisitLine {
  return { ...line, visibleSeconds: toNumber(line.visibleSeconds) };
}

export function toVisitLatestPage(
  body: Schemas['VisitLatestPage'],
): VisitLatestPage {
  return { lines: body.lines.map(toVisitLine), next: body.next };
}

export function toVisitStats(
  body: Schemas['VisitStatsResponse'],
): VisitStatsResponse {
  return {
    available: body.available,
    periods: body.periods.map((period) => ({
      period: period.period,
      visits: toNumber(period.visits),
      botVisits: toNumber(period.botVisits),
      averageSeconds: toNumber(period.averageSeconds),
      totalSeconds: toNumber(period.totalSeconds),
      topPages: period.topPages.map((page) => ({
        name: page.name,
        visits: toNumber(page.visits),
      })),
      topPlaces: period.topPlaces.map((place) => ({
        ...place,
        visits: toNumber(place.visits),
      })),
    })),
    latest: body.latest.map(toVisitLine),
    latestNext: body.latestNext,
    lifetime: {
      visits: toNumber(body.lifetime.visits),
      totalSeconds: toNumber(body.lifetime.totalSeconds),
      lastRolledAt: body.lifetime.lastRolledAt,
      regions: body.lifetime.regions.map((region) => ({
        country: region.country,
        region: region.region,
        visits: toNumber(region.visits),
        totalSeconds: toNumber(region.totalSeconds),
        pages: region.pages.map((page) => ({
          path: page.path,
          visits: toNumber(page.visits),
          totalSeconds: toNumber(page.totalSeconds),
        })),
      })),
    },
  };
}

export const PERIOD_LABELS: Readonly<Record<string, string>> = {
  today: 'Today',
  '7d': 'Last 7 days',
  '30d': 'Last 30 days',
};

export const UNKNOWN_PLACE = 'Unknown place';

export function periodLabel(period: string): string {
  return PERIOD_LABELS[period] ?? period;
}

// "Fort Lauderdale, Florida, US"; the parts the lookup did not find are left
// out.
export function placeLabel(
  city: string | null,
  region: string | null,
  country: string | null,
): string {
  const parts: string[] = [city, region, country].filter(
    (part): part is string => part !== null && part.trim() !== '',
  );
  return parts.length === 0 ? UNKNOWN_PLACE : parts.join(', ');
}

// "45 s", "3 min 12 s", "2 h 5 min".
export function formatSeconds(seconds: number): string {
  const whole: number = Math.max(
    0,
    Math.round(Number.isFinite(seconds) ? seconds : 0),
  );
  if (whole < 60) {
    return `${whole.toString()} s`;
  }
  const minutes: number = Math.floor(whole / 60);
  if (minutes < 60) {
    return `${minutes.toString()} min ${(whole % 60).toString()} s`;
  }
  const hours: string = Math.floor(minutes / 60).toString();
  const rest: string = (minutes % 60).toString();
  return `${hours} h ${rest} min`;
}

export function formatCount(count: number): string {
  return count.toLocaleString('en-US');
}

export function visitsWord(count: number): string {
  return `${formatCount(count)} ${count === 1 ? 'visit' : 'visits'}`;
}

// The periods in the order today, 7 days, 30 days, whatever order the server
// sent them in.
export function orderedPeriods(periods: readonly VisitPeriod[]): VisitPeriod[] {
  const order: string[] = Object.keys(PERIOD_LABELS);
  return [...periods].sort(
    (first, second) =>
      order.indexOf(first.period) - order.indexOf(second.period),
  );
}

// True when the server has nothing to show yet: no recent visits and no
// lifetime totals.
export function hasNoVisits(stats: VisitStatsResponse): boolean {
  return (
    stats.latest.length === 0 &&
    stats.lifetime.visits === 0 &&
    stats.periods.every(
      (period) => period.visits === 0 && period.botVisits === 0,
    )
  );
}
