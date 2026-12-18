/*
 * Module Name
 *
 *      test-alarm-model.ts
 *
 * Abstract
 *
 *      What the Test alarm row says, from the server's answers: plain words,
 *      times in the boat's zone, the server's own text for an error.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ApiFailure } from '../../logbook/data/logbook-api';
import type { TestAlarmPersonView, TestAlarmView } from './test-alarm-api';

export const CONFIRM_QUESTION =
  'This will ring the phones of everyone on the alert list, loudly, until each of them acknowledges it. Send the test alarm now?';

// How often the row asks again while a test runs; each ask also lets the server
// read Pushover's receipts.
export const POLL_MS = 6000;

export interface Notice {
  tone: 'good' | 'neutral' | 'bad';
  text: string;
}

// A time in the boat's zone; a zone this browser does not know falls back to
// UTC and says so.
export function formatBoatTime(iso: string, timeZone: string): string {
  const at = new Date(iso);
  const options: Intl.DateTimeFormatOptions = {
    dateStyle: 'medium',
    timeStyle: 'short',
  };
  try {
    return at.toLocaleString(undefined, { ...options, timeZone });
  } catch {
    return `${at.toLocaleString(undefined, { ...options, timeZone: 'UTC' })} UTC`;
  }
}

export function formatBoatClock(iso: string, timeZone: string): string {
  const at = new Date(iso);
  try {
    return at.toLocaleTimeString(undefined, { timeStyle: 'short', timeZone });
  } catch {
    return `${at.toLocaleTimeString(undefined, { timeStyle: 'short', timeZone: 'UTC' })} UTC`;
  }
}

export type PersonTone = 'good' | 'waiting' | 'bad';

export interface PersonLine {
  label: string;
  text: string;
  tone: PersonTone;
}

export function personLine(
  person: TestAlarmPersonView,
  timeZone: string,
): PersonLine {
  switch (person.state) {
    case 'acknowledged':
      return {
        label: person.label,
        text:
          person.acknowledgedAt === null
            ? 'acknowledged'
            : `acknowledged at ${formatBoatClock(person.acknowledgedAt, timeZone)}`,
        tone: 'good',
      };
    case 'sent':
      return {
        label: person.label,
        text: 'rung, not acknowledged yet',
        tone: 'waiting',
      };
    case 'pending':
      return {
        label: person.label,
        text: 'waiting to be sent',
        tone: 'waiting',
      };
    case 'expired':
      return { label: person.label, text: 'did not acknowledge', tone: 'bad' };
    default:
      return {
        label: person.label,
        text: `could not be rung${person.failure ? `: ${person.failure}` : ''}`,
        tone: 'bad',
      };
  }
}

export function outcomeTone(view: TestAlarmView): Notice['tone'] {
  if (view.status === 'running') {
    return 'neutral';
  }
  return view.outcome === 'allAcknowledged' ? 'good' : 'bad';
}

// The server's own words when it refuses, else a plain line for the status.
export function failureNotice(failure: ApiFailure): Notice {
  const detail =
    failure.problem?.detail ?? failure.problem?.errors.confirm?.[0] ?? null;
  switch (failure.status) {
    case 401:
      return {
        tone: 'bad',
        text: 'You are signed out. Sign in again, then try again.',
      };
    case 403:
      return { tone: 'bad', text: 'Only the owner can send a test alarm.' };
    case 409:
    case 429:
      return {
        tone: 'neutral',
        text: detail ?? 'A test alarm cannot be sent right now.',
      };
    case 0:
      return {
        tone: 'bad',
        text: 'The server did not answer, so the test alarm may or may not have been sent. Look at the status below before trying again.',
      };
    default:
      return {
        tone: 'bad',
        text:
          detail ??
          'The test alarm could not be sent. Nothing was confirmed as delivered.',
      };
  }
}

// What the card shows about people whose Pushover subscription Pushover said no
// longer works.
export function emailOnlyLine(names: readonly string[]): string | null {
  return names.length === 0
    ? null
    : `${names.join(', ')}: email only, not rung. An email cannot be acknowledged, so it is not part of the result.`;
}

export function clearedLine(names: readonly string[]): string | null {
  if (names.length === 0) {
    return null;
  }
  const who = names.join(', ');
  return `${who}: the Pushover subscription no longer works and was removed. They need to subscribe again from their Account page.`;
}
