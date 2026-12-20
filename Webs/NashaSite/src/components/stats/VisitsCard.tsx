/*
 * Module Name
 *
 *      VisitsCard.tsx
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      The Owner's visits card on the Stats page: visits and time spent for
 *      today, 7 and 30 days, the busiest pages
 *      and places, the latest visits and the lifetime totals per region. It
 *      draws nothing for anyone else.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The page is public, so the card checks the role after sign-in and asks for no
// visit data before that. The
// server answers 404 for every other role, and the card then draws nothing.
import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { boatTime } from '../where/playback';
import {
  LatestLoader,
  type FetchLatest,
  type LatestState,
} from './visits-latest';
import {
  fetchBoatTimeZone,
  fetchVisitLatest,
  fetchVisitStats,
  isSignedInOwner,
} from './visits-api';
import {
  formatCount,
  formatSeconds,
  hasNoVisits,
  orderedPeriods,
  periodLabel,
  placeLabel,
  visitsWord,
  type VisitLine,
  type VisitPeriod,
  type VisitStatsResponse,
} from './visits-model';

export const VISITS_LOADING = 'Loading the visits…';
export const VISITS_FAILED =
  'The visits could not be loaded. Try again in a moment.';
export const VISITS_LOCAL =
  'No visit data in Local: Application Insights is not running here.';
export const VISITS_EMPTY = 'No visits have been recorded yet.';

export type VisitsState =
  | { phase: 'checking' }
  | { phase: 'hidden' }
  | { phase: 'loading' }
  | { phase: 'failed' }
  | { phase: 'ready'; stats: VisitStatsResponse; timeZone: string };

function useVisits(): VisitsState {
  const [state, setState] = useState<VisitsState>({ phase: 'checking' });
  useEffect(() => {
    const controller = new AbortController();
    void (async () => {
      const owner: boolean = await isSignedInOwner();
      if (controller.signal.aborted) {
        return;
      }
      if (!owner) {
        setState({ phase: 'hidden' });
        return;
      }
      setState({ phase: 'loading' });
      const [outcome, timeZone] = await Promise.all([
        fetchVisitStats(controller.signal),
        fetchBoatTimeZone(),
      ]);
      if (outcome.kind === 'aborted') {
        return;
      }
      if (outcome.kind === 'none') {
        setState({ phase: 'hidden' });
      } else if (outcome.kind === 'failed') {
        setState({ phase: 'failed' });
      } else {
        setState({ phase: 'ready', stats: outcome.stats, timeZone });
      }
    })();
    return () => {
      controller.abort();
    };
  }, []);
  return state;
}

const CARD = 'rounded-2xl border border-line bg-surface p-6 text-ink sm:p-8';
const TABLE = 'w-full border-collapse text-left text-sm';
const HEAD_CELL = 'border-b border-line py-2 pr-4 font-semibold';
const CELL = 'border-b border-line py-2 pr-4 align-top';
// A list that scrolls inside the card, so the page does not keep growing.
const SCROLL_BOX =
  'max-h-96 overflow-auto overscroll-contain rounded-md border border-line px-3';
const STICKY_HEAD = `${HEAD_CELL} sticky top-0 bg-surface`;
const NUMBER_CELL = `${CELL} text-right tabular-nums`;
const MUTED = 'text-ink-muted';

function PeriodTile({ period }: { period: VisitPeriod }) {
  return (
    <div className="flex flex-col-reverse">
      <dt className={`mt-1 text-sm ${MUTED}`}>
        {periodLabel(period.period)}: average{' '}
        {formatSeconds(period.averageSeconds)} a page ·{' '}
        {formatCount(period.botVisits)}{' '}
        {period.botVisits === 1 ? 'bot' : 'bots'} not counted
      </dt>
      <dd className="text-3xl font-bold tabular-nums">
        {formatCount(period.visits)}
        <span className="ml-1 text-base font-medium">visits</span>
      </dd>
    </div>
  );
}

function TopTables({ period }: { period: VisitPeriod }) {
  return (
    <div className="grid gap-8 md:grid-cols-2">
      <table className={TABLE}>
        <caption className="mb-2 text-left text-base font-semibold">
          Top pages, {periodLabel(period.period).toLowerCase()}
        </caption>
        <thead>
          <tr>
            <th scope="col" className={HEAD_CELL}>
              Page
            </th>
            <th scope="col" className={`${HEAD_CELL} text-right`}>
              Visits
            </th>
          </tr>
        </thead>
        <tbody>
          {period.topPages.length === 0 ? (
            <tr>
              <td colSpan={2} className={`${CELL} ${MUTED}`}>
                None in this period.
              </td>
            </tr>
          ) : (
            period.topPages.map((page) => (
              <tr key={page.name}>
                <td className={`${CELL} break-all`}>{page.name}</td>
                <td className={NUMBER_CELL}>{formatCount(page.visits)}</td>
              </tr>
            ))
          )}
        </tbody>
      </table>
      <table className={TABLE}>
        <caption className="mb-2 text-left text-base font-semibold">
          Top places, {periodLabel(period.period).toLowerCase()}
        </caption>
        <thead>
          <tr>
            <th scope="col" className={HEAD_CELL}>
              Place
            </th>
            <th scope="col" className={`${HEAD_CELL} text-right`}>
              Visits
            </th>
          </tr>
        </thead>
        <tbody>
          {period.topPlaces.length === 0 ? (
            <tr>
              <td colSpan={2} className={`${CELL} ${MUTED}`}>
                None in this period.
              </td>
            </tr>
          ) : (
            period.topPlaces.map((place) => {
              const label: string = placeLabel(
                place.city,
                place.region,
                place.country,
              );
              return (
                <tr key={label}>
                  <td className={CELL}>{label}</td>
                  <td className={NUMBER_CELL}>{formatCount(place.visits)}</td>
                </tr>
              );
            })
          )}
        </tbody>
      </table>
    </div>
  );
}

export const VISITS_OLDER_FAILED = 'Older visits could not be loaded.';
export const VISITS_END = 'That is every visit in the last 90 days.';

export type { FetchLatest };

// The first page comes with the stats; older ones load as the Owner scrolls
// or presses the button, one at a time.
export function LatestVisits({
  stats,
  timeZone,
  fetchPage = fetchVisitLatest,
}: {
  stats: VisitStatsResponse;
  timeZone: string;
  fetchPage?: FetchLatest;
}) {
  const [state, setState] = useState<LatestState | null>(null);
  const loader = useRef<LatestLoader | null>(null);
  const marker = useRef<HTMLDivElement>(null);
  const scroller = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const made = new LatestLoader(
      { lines: stats.latest, next: stats.latestNext },
      fetchPage,
      setState,
    );
    loader.current = made;
    return () => {
      made.dispose();
    };
  }, [stats, fetchPage]);

  const lines: readonly VisitLine[] = state?.lines ?? stats.latest;
  const next: string | null = state === null ? stats.latestNext : state.next;
  const loading: boolean = state?.loading ?? false;
  const failed: boolean = state?.failed ?? false;
  const loadOlder = useCallback((): void => {
    loader.current?.loadOlder();
  }, []);

  useEffect(() => {
    const node = marker.current;
    const box = scroller.current;
    if (
      next === null ||
      loading ||
      failed ||
      node === null ||
      box === null ||
      typeof IntersectionObserver === 'undefined'
    ) {
      return;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          loadOlder();
        }
      },
      { root: box, rootMargin: '0px 0px 240px 0px' },
    );
    observer.observe(node);
    return () => {
      observer.disconnect();
    };
  }, [next, loading, failed, loadOlder, lines.length]);

  return (
    <div>
      <div
        ref={scroller}
        role="region"
        aria-label="Latest visits, scrolls"
        tabIndex={0}
        className={SCROLL_BOX}
      >
        <table className={TABLE}>
          <caption className="mb-2 text-left text-base font-semibold">
            Latest visits (times in the boat&rsquo;s zone)
          </caption>
          <thead>
            <tr>
              <th scope="col" className={STICKY_HEAD}>
                Time
              </th>
              <th scope="col" className={STICKY_HEAD}>
                Place
              </th>
              <th scope="col" className={STICKY_HEAD}>
                Page
              </th>
              <th scope="col" className={`${STICKY_HEAD} text-right`}>
                Time on page
              </th>
              <th scope="col" className={STICKY_HEAD}>
                Bot
              </th>
            </tr>
          </thead>
          <tbody>
            {lines.map((visit, visitIdx) => (
              <tr key={`${visit.at}-${visitIdx.toString()}`}>
                <td className={`${CELL} whitespace-nowrap`}>
                  {boatTime(Date.parse(visit.at), timeZone)}
                </td>
                <td className={CELL}>
                  {placeLabel(visit.city, visit.region, visit.country)}
                </td>
                <td className={`${CELL} break-all`}>{visit.path}</td>
                <td className={NUMBER_CELL}>
                  {formatSeconds(visit.visibleSeconds)}
                </td>
                <td className={CELL}>{visit.isBot ? 'Bot' : ''}</td>
              </tr>
            ))}
          </tbody>
        </table>
        {next === null ? null : <div ref={marker} aria-hidden="true" />}
      </div>
      {next === null ? (
        <p className={`mt-3 text-sm ${MUTED}`}>{VISITS_END}</p>
      ) : (
        <div className="mt-4 flex flex-col items-start gap-2">
          {failed ? (
            <p className="text-sm font-semibold" role="alert">
              {VISITS_OLDER_FAILED}
            </p>
          ) : null}
          <button
            type="button"
            className="min-h-11 rounded-md border border-ink-muted/60 bg-surface px-5 py-2 font-semibold text-ink disabled:opacity-60"
            disabled={loading}
            onClick={loadOlder}
          >
            {loading ? 'Loading…' : failed ? 'Try again' : 'Load older visits'}
          </button>
        </div>
      )}
    </div>
  );
}

function Lifetime({ stats }: { stats: VisitStatsResponse }) {
  const { lifetime } = stats;
  return (
    <section aria-labelledby="visits-lifetime">
      <h3 id="visits-lifetime" className="text-lg font-semibold">
        Lifetime, by region
      </h3>
      <p className={`mt-1 text-sm ${MUTED}`}>
        {visitsWord(lifetime.visits)} and {formatSeconds(lifetime.totalSeconds)}{' '}
        on pages since the counting began. Open a region to see its pages.
      </p>
      {lifetime.regions.length === 0 ? (
        <p className="mt-3 text-sm">No lifetime totals yet.</p>
      ) : (
        <div
          role="region"
          aria-label="Lifetime, by region, scrolls"
          tabIndex={0}
          className={`${SCROLL_BOX} mt-3 py-3`}
        >
          <ul className="flex flex-col gap-2">
            {lifetime.regions.map((region) => {
              const label: string = placeLabel(
                null,
                region.region,
                region.country,
              );
              return (
                <li key={label}>
                  <details className="rounded-lg border border-line p-3">
                    <summary className="cursor-pointer rounded-md font-semibold">
                      {label}
                      <span className="ml-2 font-normal">
                        {visitsWord(region.visits)} ·{' '}
                        {formatSeconds(region.totalSeconds)}
                      </span>
                    </summary>
                    <table className={`${TABLE} mt-2`}>
                      <caption className="sr-only">
                        Pages visited from {label}
                      </caption>
                      <thead>
                        <tr>
                          <th scope="col" className={HEAD_CELL}>
                            Page
                          </th>
                          <th scope="col" className={`${HEAD_CELL} text-right`}>
                            Visits
                          </th>
                          <th scope="col" className={`${HEAD_CELL} text-right`}>
                            Time on page
                          </th>
                        </tr>
                      </thead>
                      <tbody>
                        {region.pages.map((page) => (
                          <tr key={page.path}>
                            <td className={`${CELL} break-all`}>{page.path}</td>
                            <td className={NUMBER_CELL}>
                              {formatCount(page.visits)}
                            </td>
                            <td className={NUMBER_CELL}>
                              {formatSeconds(page.totalSeconds)}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </details>
                </li>
              );
            })}
          </ul>
        </div>
      )}
    </section>
  );
}

function PeriodPicker({
  periods,
  chosen,
  onChoose,
}: {
  periods: readonly VisitPeriod[];
  chosen: string;
  onChoose: (period: string) => void;
}) {
  const name: string = useId();
  return (
    <fieldset className="flex flex-wrap items-center gap-x-5 gap-y-2">
      <legend className="mb-1 text-sm font-semibold">
        Pages and places for
      </legend>
      {periods.map((period) => (
        <label key={period.period} className="flex items-center gap-2 text-sm">
          <input
            type="radio"
            name={name}
            value={period.period}
            checked={period.period === chosen}
            onChange={() => {
              onChoose(period.period);
            }}
            className="size-4 accent-accent"
          />
          {periodLabel(period.period)}
        </label>
      ))}
    </fieldset>
  );
}

function Ready({
  stats,
  timeZone,
}: {
  stats: VisitStatsResponse;
  timeZone: string;
}) {
  const periods: VisitPeriod[] = orderedPeriods(stats.periods);
  const [chosen, setChosen] = useState<string>(
    periods.find((period) => period.period === '7d')?.period ??
      periods[0]?.period ??
      '',
  );
  const shown: VisitPeriod | undefined = periods.find(
    (period) => period.period === chosen,
  );
  return (
    <div className="mt-6 flex flex-col gap-8">
      <dl className="grid grid-cols-1 gap-x-6 gap-y-5 sm:grid-cols-3">
        {periods.map((period) => (
          <PeriodTile key={period.period} period={period} />
        ))}
      </dl>
      {shown !== undefined && (
        <div className="flex flex-col gap-4">
          <PeriodPicker
            periods={periods}
            chosen={chosen}
            onChoose={setChosen}
          />
          <TopTables period={shown} />
        </div>
      )}
      {stats.latest.length === 0 ? (
        <p className="text-sm">No visits in the last 90 days.</p>
      ) : (
        <LatestVisits stats={stats} timeZone={timeZone} />
      )}
      <Lifetime stats={stats} />
    </div>
  );
}

export function VisitsView({ state }: { state: VisitsState }) {
  if (state.phase === 'checking' || state.phase === 'hidden') {
    return null;
  }
  let body: React.ReactNode;
  if (state.phase === 'loading') {
    body = (
      <p role="status" className="mt-4 text-sm">
        {VISITS_LOADING}
      </p>
    );
  } else if (state.phase === 'failed') {
    body = (
      <p role="alert" className="mt-4 text-sm font-semibold">
        {VISITS_FAILED}
      </p>
    );
  } else if (!state.stats.available) {
    body = <p className="mt-4 text-sm">{VISITS_LOCAL}</p>;
  } else if (hasNoVisits(state.stats)) {
    body = <p className="mt-4 text-sm">{VISITS_EMPTY}</p>;
  } else {
    body = <Ready stats={state.stats} timeZone={state.timeZone} />;
  }
  return (
    <section aria-labelledby="visits-heading" data-visits-card className={CARD}>
      <h2 id="visits-heading" className="text-xl font-semibold tracking-tight">
        Visits to this site
      </h2>
      <p className={`mt-1 text-sm ${MUTED}`}>
        Pages, time spent and the visitor&rsquo;s city, region and country. Only
        you see this.
      </p>
      {body}
    </section>
  );
}

export default function VisitsCard() {
  return <VisitsView state={useVisits()} />;
}
