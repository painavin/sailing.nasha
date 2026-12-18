/*
 * Module Name
 *
 *      visits-latest.test.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 12
 *
 * Abstract
 *
 *      The latest-visits loader: the next page appended, the end, a
 *      failure and its retry, no second load while one is on its way,
 *      and a late answer dropped after dispose.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import type { VisitLatestOutcome } from '@site/components/stats/visits-api';
import type { VisitLine } from '@site/components/stats/visits-model';
import {
  LatestLoader,
  type FetchLatest,
} from '@site/components/stats/visits-latest';

function line(minute: number): VisitLine {
  return {
    at: `2026-12-17T10:${String(minute).padStart(2, '0')}:00Z`,
    city: null,
    region: null,
    country: null,
    path: '/',
    visibleSeconds: 1,
    isBot: false,
  };
}

function ready(lines: VisitLine[], next: string | null): VisitLatestOutcome {
  return { kind: 'ready', page: { lines, next } };
}

interface Pending {
  fetchPage: FetchLatest;
  calls: { before: string; signal: AbortSignal }[];
  answer: (outcome: VisitLatestOutcome) => void;
}

// A fetch that answers when the test says so.
function pending(): Pending {
  const calls: Pending['calls'] = [];
  let resolve: (outcome: VisitLatestOutcome) => void = () => undefined;
  return {
    calls,
    fetchPage: (before, signal) => {
      calls.push({ before, signal });
      return new Promise<VisitLatestOutcome>((done) => {
        resolve = done;
      });
    },
    answer: (outcome) => {
      resolve(outcome);
    },
  };
}

const tick = (): Promise<void> => new Promise((done) => setTimeout(done, 0));

function loaderOver(fake: Pending, changes = vi.fn()): LatestLoader {
  return new LatestLoader(
    { lines: [line(5)], next: 'T5' },
    fake.fetchPage,
    changes,
  );
}

describe('LatestLoader', () => {
  it('starts with the first page and appends the next one', async () => {
    const fake = pending();
    const loader = loaderOver(fake);

    loader.loadOlder();
    expect(loader.state.loading).toBe(true);
    fake.answer(ready([line(4), line(3)], 'T3'));
    await tick();

    expect(fake.calls.map((call) => call.before)).toEqual(['T5']);
    expect(loader.state.lines.map((item) => item.at.slice(11, 16))).toEqual([
      '10:05',
      '10:04',
      '10:03',
    ]);
    expect(loader.state).toMatchObject({
      next: 'T3',
      loading: false,
      failed: false,
    });
  });

  it('ends when the page has no next, and then asks nothing more', async () => {
    const fake = pending();
    const loader = loaderOver(fake);
    loader.loadOlder();
    fake.answer(ready([line(4)], null));
    await tick();

    loader.loadOlder();

    expect(loader.state.next).toBeNull();
    expect(fake.calls).toHaveLength(1);
  });

  it('never loads again while a load is on its way', () => {
    const fake = pending();
    const loader = loaderOver(fake);

    loader.loadOlder();
    loader.loadOlder();
    loader.loadOlder();

    expect(fake.calls).toHaveLength(1);
  });

  it('says it failed, keeps the list, and retries the same page', async () => {
    const fake = pending();
    const loader = loaderOver(fake);
    loader.loadOlder();
    fake.answer({ kind: 'failed' });
    await tick();

    expect(loader.state).toMatchObject({ failed: true, loading: false });
    expect(loader.state.lines).toHaveLength(1);

    loader.loadOlder();
    expect(loader.state.failed).toBe(false);
    fake.answer(ready([line(4)], null));
    await tick();

    expect(fake.calls.map((call) => call.before)).toEqual(['T5', 'T5']);
    expect(loader.state.lines).toHaveLength(2);
  });

  it('drops an answer that arrives after the list is gone', async () => {
    const fake = pending();
    const changes = vi.fn();
    const loader = loaderOver(fake, changes);
    loader.loadOlder();
    changes.mockClear();

    loader.dispose();
    fake.answer(ready([line(4)], null));
    await tick();

    expect(fake.calls[0]?.signal.aborted).toBe(true);
    expect(changes).not.toHaveBeenCalled();
    expect(loader.state.lines).toHaveLength(1);
  });
});
