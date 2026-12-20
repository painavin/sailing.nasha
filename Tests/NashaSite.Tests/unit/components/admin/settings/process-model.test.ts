/*
 * Module Name
 *
 *      process-model.test.ts
 *
 * Abstract
 *
 *      Tests: the Process positions notices; the Process positions status line.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { sampleLastRun, sampleRun } from './fixtures';
import type {
  ProcessLast,
  ProcessOutcome,
} from '@site/components/admin/settings/process-api';
import {
  finishedSince,
  MAX_POLLS,
  noticeOfFailure,
  noticeOfFinished,
  noticeOfQueued,
  noticeOfRun,
  POLL_MS,
  REPROCESS_QUESTION,
  statusLines,
  STILL_RUNNING_NOTICE,
  watchStep,
} from '@site/components/admin/settings/process-model';

type Run = NonNullable<ProcessLast['last']>;

const withRun = (patch: Partial<Run>): Run => ({ ...sampleRun, ...patch });

type Failure = Exclude<ProcessOutcome, { ok: true }>;

describe('the Process positions notices', () => {
  it('shows a finished run in good tone with the server words as they are', () => {
    expect(noticeOfRun(withRun({}))).toEqual({
      tone: 'good',
      text: 'Done: 13 legs and 13 stays; 10 public passages; stats updated.',
    });
  });

  it('keeps the done line and a stored stopped summary in plain words', () => {
    const done = noticeOfRun(
      withRun({
        message: 'Done: 3 legs and 4 stays; stats updated.',
      }),
    );
    expect(done.tone).toBe('good');
    expect(done.text).toBe('Done: 3 legs and 4 stays; stats updated.');
    const stopped = noticeOfRun(
      withRun({
        status: 'stopped',
        message:
          'An earlier run stopped part way. Press Process positions to run it again.',
      }),
    );
    expect(stopped).toEqual({
      tone: 'neutral',
      text: 'An earlier run stopped part way. Press Process positions to run it again.',
    });
  });

  it('shows a failed run in bad tone', () => {
    expect(
      noticeOfRun(withRun({ status: 'failed', message: 'Failed at step 1.' }))
        .tone,
    ).toBe('bad');
  });

  it('says what each refusal means', () => {
    const fail = (kind: Exclude<Failure['kind'], 'confirmHidden'>) =>
      noticeOfFailure({ ok: false, kind });
    expect(fail('forbidden').text).toBe('Only the owner can do this.');
    expect(fail('unauthorized').text).toContain('signed out');
    expect(fail('confirm').text).toContain('confirmed');
    expect(
      noticeOfFailure({ ok: false, kind: 'confirmHidden', message: 'x' }).text,
    ).toContain('confirmed');
    expect(fail('failed').tone).toBe('bad');
    expect(fail('failed').text).toContain('may not have been queued');
  });

  it('says triggered, in the server words, when the press was queued', () => {
    expect(
      noticeOfQueued({
        status: 'queued',
        message: 'Triggered: the reprocess is queued.',
        reprocess: true,
      }),
    ).toEqual({ tone: 'neutral', text: 'Triggered: the reprocess is queued.' });
  });

  it('asks the reprocess question the guide gives', () => {
    expect(REPROCESS_QUESTION).toBe(
      'Reprocess all stored segments with the current settings?',
    );
  });
});

describe('the Process positions status line', () => {
  it('gives the last run, its words and the delay in words', () => {
    const lines = statusLines(sampleLastRun);
    expect(lines[0]).toMatch(
      /^Last run finished .+ Done: 13 legs and 13 stays/,
    );
    expect(lines.at(-1)).toBe(
      'The next run starts about 5 minutes after new positions arrive.',
    );
  });

  it('says how far the last run read when the server sends it', () => {
    const last = sampleLastRun.last;
    if (last === null) {
      throw new Error('the sample has a last run');
    }
    const lines = statusLines({
      ...sampleLastRun,
      last: { ...last, processedUpTo: '2026-12-19T10:20:00Z' },
    });
    expect(lines[1]).toMatch(/^Processed up to .+\.$/);
    expect(statusLines(sampleLastRun).join('|')).not.toContain(
      'Processed up to',
    );
  });

  it('says a run is going, or queued, before anything else', () => {
    expect(statusLines({ ...sampleLastRun, running: true })[0]).toBe(
      'A run is going now.',
    );
    expect(statusLines({ ...sampleLastRun, requested: true })[0]).toContain(
      'queued',
    );
    expect(statusLines(sampleLastRun)[0]).not.toContain('queued');
  });

  it('says how many GPS fixes arrived late and that only a Reprocess takes them in, and nothing when none did', () => {
    expect(statusLines({ ...sampleLastRun, lateGpsFixes: 1 })).toContain(
      '1 GPS fix arrived that is older than the newest segment: run Reprocess.',
    );
    expect(statusLines({ ...sampleLastRun, lateGpsFixes: 3 })).toContain(
      '3 GPS fixes arrived that are older than the newest segment: run Reprocess.',
    );
    expect(statusLines(sampleLastRun).join(' ')).not.toContain('Reprocess');
  });

  it('says so when nothing has run yet', () => {
    expect(statusLines({ ...sampleLastRun, last: null })[0]).toBe(
      'No run has finished yet.',
    );
  });
});

describe('following a press until it finishes', () => {
  const before = sampleRun.finishedAt;
  const newer = { ...sampleRun, finishedAt: '2026-12-10T15:09:00+00:00' };

  it('is not finished while the press is queued or running, or while the finished time is the old one', () => {
    expect(
      finishedSince({ ...sampleLastRun, requested: true, last: newer }, before),
    ).toBe(false);
    expect(
      finishedSince({ ...sampleLastRun, running: true, last: newer }, before),
    ).toBe(false);
    expect(finishedSince(sampleLastRun, before)).toBe(false);
  });

  it('is finished once nothing is queued or running and the finished time moved on, or there was no run before', () => {
    expect(finishedSince({ ...sampleLastRun, last: newer }, before)).toBe(true);
    expect(finishedSince(sampleLastRun, null)).toBe(true);
    expect(finishedSince({ ...sampleLastRun, last: null }, null)).toBe(false);
  });

  it('shows the finished run in the tone of its status', () => {
    expect(noticeOfFinished({ ...sampleLastRun, last: newer }).tone).toBe(
      'good',
    );
    const failed = {
      ...newer,
      status: 'failed',
      message:
        'The reprocess failed at step 1 (Passage log). It was not retried.',
    };
    expect(noticeOfFinished({ ...sampleLastRun, last: failed }).tone).toBe(
      'bad',
    );
  });

  it('keeps asking while queued, stops with the result when finished, and gives up after the last ask', () => {
    const queued = { ...sampleLastRun, requested: true };
    expect(watchStep(queued, before, 0)).toBe('keepWatching');
    expect(watchStep(queued, before, MAX_POLLS - 1)).toBe('keepWatching');
    expect(watchStep(queued, before, MAX_POLLS)).toBe('gaveUp');
    expect(
      watchStep({ ...sampleLastRun, last: newer }, before, MAX_POLLS),
    ).toBe('finished');
  });

  it('asks about every five seconds for about three minutes, then says it is still running', () => {
    expect(POLL_MS).toBe(5000);
    expect((POLL_MS * MAX_POLLS) / 60000).toBe(3);
    expect(STILL_RUNNING_NOTICE.text).toBe(
      'Still running. The card will show the result when you come back.',
    );
  });
});
