/*
 * Module Name
 *
 *      save-queue.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 5.1
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      The editor's one-at-a-time queue, so an older save never arrives after a
 *      newer one. Of the saves waiting only the newest is kept (a save carries
 *      the whole form); a publish also replaces them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export type QueueKind = 'save' | 'publish' | 'other';

interface Entry {
  kind: QueueKind;
  run: () => Promise<void>;
  done: () => void;
}

export class SaveQueue {
  private readonly waiting: Entry[] = [];

  private running = false;

  private idleWaiters: (() => void)[] = [];

  // Resolves when the job has run, or at once when a newer one took its place.
  enqueue(kind: QueueKind, run: () => Promise<void>): Promise<void> {
    return new Promise<void>((resolve) => {
      if (kind === 'save' || kind === 'publish') {
        // A save or a publish carries the whole form, so any save still waiting
        // is out of date.
        for (
          let waitingIdx = this.waiting.length - 1;
          waitingIdx >= 0;
          waitingIdx -= 1
        ) {
          const entry = this.waiting[waitingIdx];
          if (entry?.kind === 'save') {
            this.waiting.splice(waitingIdx, 1);
            entry.done();
          }
        }
      }
      this.waiting.push({ kind, run, done: resolve });
      void this.pump();
    });
  }

  get busy(): boolean {
    return this.running || this.waiting.length > 0;
  }

  // Resolves when nothing is running or waiting.
  idle(): Promise<void> {
    if (!this.busy) {
      return Promise.resolve();
    }
    return new Promise<void>((resolve) => {
      this.idleWaiters.push(resolve);
    });
  }

  private async pump(): Promise<void> {
    if (this.running) {
      return;
    }
    this.running = true;
    try {
      for (
        let next = this.waiting.shift();
        next !== undefined;
        next = this.waiting.shift()
      ) {
        try {
          await next.run();
        } finally {
          next.done();
        }
      }
    } finally {
      this.running = false;
      const waiters = this.idleWaiters;
      this.idleWaiters = [];
      waiters.forEach((wake) => {
        wake();
      });
    }
  }
}
