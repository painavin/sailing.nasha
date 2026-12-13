// What the Process positions row says, from the server's answers. Plain words and counts only; the server composes the result.
import type { ProcessLast, ProcessOutcome, ProcessRun } from './process-api';

export const REBUILD_QUESTION = 'Rebuild all stored segments with the current settings?';

export interface Notice {
  tone: 'good' | 'neutral' | 'bad';
  text: string;
}

export function noticeOfRun(run: ProcessRun): Notice {
  return {
    tone: run.status === 'failed' ? 'bad' : run.status === 'done' ? 'good' : 'neutral',
    text: run.message,
  };
}

export function noticeOfFailure(outcome: Exclude<ProcessOutcome, { ok: true }>): Notice {
  switch (outcome.kind) {
    case 'busy':
      return {
        tone: 'neutral',
        text: 'A run is already going. Wait for it to finish, then press the button again.',
      };
    case 'unauthorized':
      return { tone: 'bad', text: 'You are signed out. Sign in again, then try again.' };
    case 'forbidden':
      return { tone: 'bad', text: 'Only the owner can do this.' };
    case 'confirm':
      return { tone: 'bad', text: 'A rebuild has to be confirmed first. Nothing was changed.' };
    case 'confirmHidden':
      return { tone: 'bad', text: 'A rebuild has to be confirmed first. Nothing was changed.' };
    default:
      return {
        tone: 'bad',
        text: 'The server did not answer, so the run may not have finished. Check the last run below, then try again.',
      };
  }
}

const when = (iso: string) =>
  new Date(iso).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });

// The status line: whether a run is going or queued, the last run with its counts, and the delay in words.
export function statusLines(last: ProcessLast): string[] {
  const lines: string[] = [];
  if (last.running) {
    lines.push('A run is going now.');
  } else if (last.requested) {
    lines.push('A run is queued: it starts when the wait after new positions is over.');
  }
  // The API sends a whole number; the generated type allows a numeric string too.
  const n = Number(last.lateGpsFixes);
  if (n > 0) {
    lines.push(
      n === 1
        ? '1 GPS fix arrived that is older than the newest segment: run Rebuild.'
        : `${String(n)} GPS fixes arrived that are older than the newest segment: run Rebuild.`,
    );
  }
  lines.push(
    last.last === null
      ? 'No run has finished yet.'
      : `Last run finished ${when(last.last.finishedAt)}. ${last.last.message}`,
  );
  lines.push(last.nextRun);
  return lines;
}
