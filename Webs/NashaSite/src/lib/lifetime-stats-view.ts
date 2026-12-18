/*
 * Module Name
 *
 *      lifetime-stats-view.ts
 *
 * Abstract
 *
 *      Fills the stats bar in the browser (StatsBar.astro). The markup is built
 *      with dashes; this swaps in the numbers, or says in plain words that they
 *      could not be loaded and leaves the dashes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { createApiClient } from '../api/client';
import { fetchLifetimeStats, LIFETIME_FAILED } from './lifetime-stats';
import { statItems } from './stat-items';
import type { LifetimeStats } from './lifetime-stats';

/**
 * The bit of an element this file writes to, so a test can pass a plain object.
 */
export interface TextTarget {
  textContent: string | null;
}

export interface StatsRoot {
  /**
   * One per counter, in statItems order: the value, then the unit's short and
   * (optional) spoken parts.
   */
  readonly counters: readonly {
    readonly value: TextTarget;
    readonly unitShort?: TextTarget;
    readonly unitSpoken?: TextTarget;
  }[];
  /** The live region: filled only when the load fails. */
  readonly status: TextTarget;
  setBusy(busy: boolean): void;
}

export function showStats(root: StatsRoot, stats: LifetimeStats): void {
  const items = statItems(stats);
  root.counters.forEach((counter, counterIdx) => {
    const item = items[counterIdx];
    if (item === undefined) {
      return;
    }
    counter.value.textContent = item.value;
    if (counter.unitShort && item.unit) {
      counter.unitShort.textContent = item.unit.short;
    }
    if (counter.unitSpoken && item.unit) {
      counter.unitSpoken.textContent = item.unit.spoken;
    }
  });
  root.status.textContent = '';
  root.setBusy(false);
}

export function showFailure(root: StatsRoot): void {
  root.status.textContent = LIFETIME_FAILED;
  root.setBusy(false);
}

function rootOf(element: Element): StatsRoot {
  const find = (selector: string): Element => {
    const found = element.querySelector(selector);
    if (found === null) {
      throw new Error(`Stats bar markup is missing ${selector}.`);
    }
    return found;
  };
  return {
    counters: [...element.querySelectorAll('[data-stat]')].map((counter) => {
      const unitShort = counter.querySelector('[data-stat-unit-short]');
      const unitSpoken = counter.querySelector('[data-stat-unit-spoken]');
      return {
        value: counter.querySelector('[data-stat-value]') ?? counter,
        ...(unitShort ? { unitShort } : {}),
        ...(unitSpoken ? { unitSpoken } : {}),
      };
    }),
    status: find('[data-stats-status]'),
    setBusy: (busy) => {
      find('[data-stats-list]').setAttribute('aria-busy', String(busy));
    },
  };
}

/**
 * Loads the numbers into every stats bar on the page. A failure is shown in
 * words, never swallowed.
 */
export async function loadLifetimeStats(document: Document): Promise<void> {
  const elements = [...document.querySelectorAll('[data-lifetime-stats]')];
  if (elements.length === 0) {
    return;
  }
  const result = await fetchLifetimeStats(createApiClient());
  for (const element of elements) {
    const root = rootOf(element);
    if (result.ok) {
      showStats(root, result.data);
    } else {
      showFailure(root);
    }
  }
}
