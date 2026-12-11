import { describe, expect, it } from 'vitest';
import { sampleLastRun, sampleRun } from './fixtures';
import type { ProcessLast, ProcessOutcome } from './process-api';
import { noticeOfFailure, noticeOfRun, REBUILD_QUESTION, statusLines } from './process-model';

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

  it('keeps the skipped public step and the stopped budget in plain words', () => {
    const skipped = noticeOfRun(
      withRun({
        message:
          'Done: 3 legs and 4 stays; stats updated. Skipped the public step: no privacy zone is saved.',
      }),
    );
    expect(skipped.tone).toBe('good');
    expect(skipped.text).toContain('Skipped the public step: no privacy zone is saved.');
    const stopped = noticeOfRun(
      withRun({
        status: 'stopped',
        message: 'Stopped after step 2 of 3 because the time ran out.',
      }),
    );
    expect(stopped).toEqual({
      tone: 'neutral',
      text: 'Stopped after step 2 of 3 because the time ran out.',
    });
  });

  it('shows a failed run in bad tone', () => {
    expect(noticeOfRun(withRun({ status: 'failed', message: 'Failed at step 1.' })).tone).toBe(
      'bad',
    );
  });

  it('says what each refusal means', () => {
    const fail = (kind: Exclude<Failure['kind'], 'confirmHidden'>) =>
      noticeOfFailure({ ok: false, kind });
    expect(fail('busy').text).toContain('already going');
    expect(fail('forbidden').text).toBe('Only the owner can do this.');
    expect(fail('unauthorized').text).toContain('signed out');
    expect(fail('confirm').text).toContain('confirmed');
    expect(noticeOfFailure({ ok: false, kind: 'confirmHidden', message: 'x' }).text).toContain(
      'confirmed',
    );
    expect(fail('failed').tone).toBe('bad');
    expect(fail('failed').text).toContain('may not have finished');
  });

  it('asks the rebuild question the guide gives', () => {
    expect(REBUILD_QUESTION).toBe('Rebuild all stored segments with the current settings?');
  });
});

describe('the Process positions status line', () => {
  it('gives the last run, its words and the delay in words', () => {
    const lines = statusLines(sampleLastRun);
    expect(lines[0]).toMatch(/^Last run finished .+ Done: 13 legs and 13 stays/);
    expect(lines.at(-1)).toBe('The next run starts about 5 minutes after new positions arrive.');
  });

  it('says a run is going, or queued, before anything else', () => {
    expect(statusLines({ ...sampleLastRun, running: true })[0]).toBe('A run is going now.');
    expect(statusLines({ ...sampleLastRun, requested: true })[0]).toContain('queued');
    expect(statusLines(sampleLastRun)[0]).not.toContain('queued');
  });

  it('says so when nothing has run yet', () => {
    expect(statusLines({ ...sampleLastRun, last: null })[0]).toBe('No run has finished yet.');
  });
});
