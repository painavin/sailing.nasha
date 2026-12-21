/*
 * Module Name
 *
 *      use-meters.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 3
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      The counter series of Readings a maintenance job may follow, asked
 *      from the Readings answer once, and the line that names a job's meter
 *      with its latest reading and its age.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useState } from 'react';
import { fetchReadings, type SeriesRow } from '../../readings/readings-api';
import { valueWithUnit } from '../../readings/readings-model';
import { formatAge } from '../../where/playback';

export type MeterState =
  | { phase: 'loading' }
  | { phase: 'failed' }
  | { phase: 'ready'; series: SeriesRow[] };

// `reload` asks again, for example after a reading was added.
export function useMeters(enabled: boolean, reload = 0): MeterState {
  const [state, setState] = useState<MeterState>({ phase: 'loading' });
  useEffect(() => {
    if (!enabled) {
      return undefined;
    }
    const controller = new AbortController();
    void (async () => {
      const outcome = await fetchReadings(controller.signal);
      if (controller.signal.aborted) {
        return;
      }
      setState(
        outcome.ok
          ? {
              phase: 'ready',
              series: outcome.data.series.filter(
                (row) => row.kind === 'Counter',
              ),
            }
          : { phase: 'failed' },
      );
    })();
    return () => {
      controller.abort();
    };
  }, [enabled, reload]);
  return state;
}

// "Port engine hours, now 4350 h (2 days ago)"; the part after the name is
// left out when the series has no reading yet.
export function meterLine(row: SeriesRow, now: number): string {
  if (row.at === null) {
    return `${row.name}, no reading yet`;
  }
  const age = now - Date.parse(row.at);
  return `${row.name}, now ${valueWithUnit(row)} (${formatAge(Number.isNaN(age) ? 0 : age)})`;
}
