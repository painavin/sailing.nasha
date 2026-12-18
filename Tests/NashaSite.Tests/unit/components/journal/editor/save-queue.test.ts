/*
 * Module Name
 *
 *      save-queue.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 5.1
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      Tests: the editor's queue runs one call at a time in order, keeps only
 *      the newest waiting save, lets a publish replace waiting saves, and never
 *      lets an older save run after a newer one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { SaveQueue } from '@site/components/journal/editor/save-queue';

function gate() {
  let open: () => void = () => undefined;
  const opened = new Promise<void>((resolve) => {
    open = resolve;
  });
  return { opened, open };
}

describe('SaveQueue', () => {
  it('runs one call at a time, in order', async () => {
    const queue = new SaveQueue();
    const log: string[] = [];
    const first = gate();
    const a = queue.enqueue('other', async () => {
      log.push('a start');
      await first.opened;
      log.push('a end');
    });
    const b = queue.enqueue('other', () => {
      log.push('b');
      return Promise.resolve();
    });
    await Promise.resolve();
    expect(log).toEqual(['a start']);
    first.open();
    await Promise.all([a, b]);
    expect(log).toEqual(['a start', 'a end', 'b']);
  });

  it('keeps only the newest waiting save, so an older save cannot arrive after a newer one', async () => {
    const queue = new SaveQueue();
    const log: string[] = [];
    const hold = gate();
    const running = queue.enqueue('save', async () => {
      await hold.opened;
      log.push('running');
    });
    const old = queue.enqueue('save', () => {
      log.push('old');
      return Promise.resolve();
    });
    const newest = queue.enqueue('save', () => {
      log.push('newest');
      return Promise.resolve();
    });
    // The replaced one is done at once, without running.
    await old;
    hold.open();
    await Promise.all([running, newest]);
    expect(log).toEqual(['running', 'newest']);
  });

  it('lets a publish replace the saves waiting before it, and keeps other calls', async () => {
    const queue = new SaveQueue();
    const log: string[] = [];
    const hold = gate();
    const running = queue.enqueue('other', async () => {
      await hold.opened;
      log.push('running');
    });
    void queue.enqueue('save', () => {
      log.push('save');
      return Promise.resolve();
    });
    const upload = queue.enqueue('other', () => {
      log.push('upload');
      return Promise.resolve();
    });
    const publish = queue.enqueue('publish', () => {
      log.push('publish');
      return Promise.resolve();
    });
    hold.open();
    await Promise.all([running, upload, publish]);
    await queue.idle();
    expect(log).toEqual(['running', 'upload', 'publish']);
  });

  it('is idle only when nothing runs or waits', async () => {
    const queue = new SaveQueue();
    expect(queue.busy).toBe(false);
    const hold = gate();
    const job = queue.enqueue('other', () => hold.opened);
    expect(queue.busy).toBe(true);
    hold.open();
    await job;
    await queue.idle();
    expect(queue.busy).toBe(false);
  });
});
