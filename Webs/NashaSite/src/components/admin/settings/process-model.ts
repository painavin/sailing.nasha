/*
 * Module Name
 *
 *      process-model.ts
 *
 * Abstract
 *
 *      What the Process positions row says, from the server's answers. Plain
 *      words and counts only; the server composes the result.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type {
  ProcessLast,
  ProcessOutcome,
  ProcessQueued,
  ProcessRun,
} from './process-api';

export const REPROCESS_QUESTION =
  'Reprocess all stored segments with the current settings?';

export interface Notice {
  tone: 'good' | 'neutral' | 'bad';
  text: string;
}

// How often the card asks for the last run after a press, and how many asks it
// makes (about three minutes) before it stops.
export const POLL_MS = 5000;

export const MAX_POLLS = 36;

export const STILL_RUNNING_NOTICE: Notice = {
  tone: 'neutral',
  text: 'Still running. The card will show the result when you come back.',
};

// The server's "triggered" words: the press only queued the work.
export function noticeOfQueued(queued: ProcessQueued): Notice {
  return { tone: 'neutral', text: queued.message };
}

// A press has finished once nothing is running or queued and the finished time
// is not the one the card saw when it was pressed.
export function finishedSince(
  last: ProcessLast,
  baseline: string | null,
): boolean {
  return (
    !last.running &&
    !last.requested &&
    last.last !== null &&
    last.last.finishedAt !== baseline
  );
}

// What a followed press does after each answer: stop with the result, stop
// after MAX_POLLS asks, or keep asking.
export function watchStep(
  last: ProcessLast,
  baseline: string | null,
  polls: number,
): 'finished' | 'gaveUp' | 'keepWatching' {
  if (finishedSince(last, baseline)) {
    return 'finished';
  }
  return polls >= MAX_POLLS ? 'gaveUp' : 'keepWatching';
}

export function noticeOfFinished(last: ProcessLast): Notice {
  return last.last === null ? STILL_RUNNING_NOTICE : noticeOfRun(last.last);
}

export function noticeOfRun(run: ProcessRun): Notice {
  return {
    tone:
      run.status === 'failed'
        ? 'bad'
        : run.status === 'done'
          ? 'good'
          : 'neutral',
    text: run.message,
  };
}

export function noticeOfFailure(
  outcome: Exclude<ProcessOutcome, { ok: true }>,
): Notice {
  switch (outcome.kind) {
    case 'unauthorized':
      return {
        tone: 'bad',
        text: 'You are signed out. Sign in again, then try again.',
      };
    case 'forbidden':
      return { tone: 'bad', text: 'Only the owner can do this.' };
    case 'confirm':
      return {
        tone: 'bad',
        text: 'A reprocess has to be confirmed first. Nothing was changed.',
      };
    case 'confirmHidden':
      return {
        tone: 'bad',
        text: 'A reprocess has to be confirmed first. Nothing was changed.',
      };
    default:
      return {
        tone: 'bad',
        text: 'The server did not answer, so the request may not have been queued. Check the status below, then try again.',
      };
  }
}

const when = (iso: string) =>
  new Date(iso).toLocaleString(undefined, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });

// The status line: whether a run is going or queued, the last run with its
// counts, and the delay in words.
export function statusLines(last: ProcessLast): string[] {
  const lines: string[] = [];
  if (last.running) {
    lines.push(
      last.reprocessRequested
        ? 'A reprocess is going now.'
        : 'A run is going now.',
    );
  } else if (last.requested) {
    lines.push(
      last.reprocessRequested
        ? 'A reprocess is queued: it starts when the queue picks it up.'
        : 'A run is queued: it starts when the queue picks it up.',
    );
  }
  // The API sends a whole number; the generated type allows a numeric string
  // too.
  const n = Number(last.lateGpsFixes);
  if (n > 0) {
    lines.push(
      n === 1
        ? '1 GPS fix arrived that is older than the newest segment: run Reprocess.'
        : `${String(n)} GPS fixes arrived that are older than the newest segment: run Reprocess.`,
    );
  }
  lines.push(
    last.last === null
      ? 'No run has finished yet.'
      : `Last run finished ${when(last.last.finishedAt)}. ${last.last.message}`,
  );
  // The newest GPS fix time the last run read up to (a time, no position).
  if (last.last?.processedUpTo) {
    lines.push(`Processed up to ${when(last.last.processedUpTo)}.`);
  }
  lines.push(last.nextRun);
  return lines;
}
