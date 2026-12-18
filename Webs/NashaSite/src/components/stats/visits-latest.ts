/*
 * Module Name
 *
 *      visits-latest.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 12
 *
 * Abstract
 *
 *      The latest-visits list of the Stats card: the first page and then
 *      older ones, one load at a time, none repeated, a late answer
 *      dropped once the list is gone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { VisitLatestOutcome } from './visits-api';
import type { VisitLine } from './visits-model';

export type FetchLatest = (
  before: string,
  signal: AbortSignal,
) => Promise<VisitLatestOutcome>;

export interface LatestState {
  readonly lines: readonly VisitLine[];
  // The "before" of the next page; null when every visit is shown.
  readonly next: string | null;
  readonly loading: boolean;
  readonly failed: boolean;
}

export class LatestLoader {
  private current: LatestState;
  private controller: AbortController | null = null;

  constructor(
    first: { lines: readonly VisitLine[]; next: string | null },
    private readonly fetchPage: FetchLatest,
    private readonly onChange: (state: LatestState) => void,
  ) {
    this.current = {
      lines: first.lines,
      next: first.next,
      loading: false,
      failed: false,
    };
  }

  get state(): LatestState {
    return this.current;
  }

  // Does nothing while a load is on its way or when nothing is older.
  loadOlder(): void {
    const { next, loading } = this.current;
    if (loading || next === null) {
      return;
    }
    const mine = new AbortController();
    this.controller = mine;
    this.set({ ...this.current, loading: true, failed: false });
    void this.fetchPage(next, mine.signal).then((outcome) => {
      if (mine.signal.aborted || outcome.kind === 'aborted') {
        return;
      }
      if (outcome.kind === 'failed') {
        this.set({ ...this.current, loading: false, failed: true });
        return;
      }
      this.set({
        lines: [...this.current.lines, ...outcome.page.lines],
        next: outcome.page.next,
        loading: false,
        failed: false,
      });
    });
  }

  dispose(): void {
    this.controller?.abort();
  }

  private set(state: LatestState): void {
    this.current = state;
    this.onChange(state);
  }
}
