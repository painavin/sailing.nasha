/*
 * Module Name
 *
 *      alerts-model.ts
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md
 *
 * Abstract
 *
 *      The alarm channel pages' pure rules: the return link's query, the words
 *      for each outcome, and which address the browser may be sent to. No
 *      network and no DOM, so Vitest can test them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { rolesAtLeast } from '../../lib/site-tabs';
import type { PushoverReturnRequest } from './alerts-api';

export const RETURN_PATH = '/alerts/subscribed/';
export const ACCOUNT_PATH = '/account/';

// The four roles that can subscribe; the server checks the same on every call.
export const ALERT_ROLES: readonly string[] = rolesAtLeast('crew');

export function canSubscribe(roles: readonly string[]): boolean {
  return roles.some((role) => ALERT_ROLES.includes(role));
}

// The browser is only ever sent to Pushover's own subscribe page, whatever the
// server says.
const PUSHOVER_ADDRESS = /^https:\/\/pushover\.net\/subscribe\/[A-Za-z0-9-]+\?/;

export function isPushoverAddress(address: string): boolean {
  return PUSHOVER_ADDRESS.test(address);
}

// What came back on the address: our random value, and Pushover's own fields.
// Null when there is no random value at all.
export function parseReturnQuery(search: string): PushoverReturnRequest | null {
  const params = new URLSearchParams(search);
  const rand = params.get('rand');
  if (rand === null || rand.trim() === '') {
    return null;
  }
  return {
    rand,
    pushoverUserKey: params.get('pushover_user_key') ?? '',
    unsubscribed: params.get('pushover_unsubscribed') === '1',
    declined: params.get('declined') === '1',
  };
}

export type ReturnState =
  | 'working'
  | 'subscribed'
  | 'unsubscribed'
  | 'declined'
  | 'invalid'
  | 'signedOut'
  | 'notAllowed'
  | 'failed';

export const INVALID_LINK =
  'That link is no longer valid. Go back to your account and press Subscribe again.';

const RETURN_TEXT: Record<ReturnState, string> = {
  working: 'Checking your subscription…',
  subscribed: 'You are subscribed. Alarms will ring your phone.',
  unsubscribed: 'You are unsubscribed.',
  declined: 'You did not subscribe.',
  invalid: INVALID_LINK,
  signedOut:
    'You are not signed in, so nothing was saved. Sign in, go to your account and press Subscribe again.',
  notAllowed:
    'Only Crew, Lookout, Editor and Owner can get alarms. Nothing was saved.',
  failed:
    'Something went wrong and your subscription may not have been saved. Go back to your account to check, and press Subscribe again if it says you are not subscribed.',
};

export function returnText(state: ReturnState): string {
  return RETURN_TEXT[state];
}

// The server says the outcome in one word.
export function stateOfOutcome(outcome: string): ReturnState {
  return outcome === 'subscribed' ||
    outcome === 'unsubscribed' ||
    outcome === 'declined'
    ? outcome
    : 'failed';
}

export function stateOfFailure(kind: string): ReturnState {
  switch (kind) {
    case 'unauthorized':
      return 'signedOut';
    case 'forbidden':
      return 'notAllowed';
    case 'validation':
      return 'invalid';
    default:
      return 'failed';
  }
}

// The date a person subscribed, for the status line.
export function subscribedSince(since: string | null | undefined): string {
  if (since === null || since === undefined) {
    return 'Subscribed';
  }
  const when = new Date(since);
  return Number.isNaN(when.getTime())
    ? 'Subscribed'
    : `Subscribed since ${when.toLocaleDateString(undefined, { dateStyle: 'medium' })}`;
}

export const NOT_SUBSCRIBED = 'Not subscribed';

// The Owner has not yet set the address Pushover gave them: the server says so;
// any other message is shown as it is.
export function problemText(
  detail: string | null | undefined,
  fallback: string,
): string {
  return detail !== null && detail !== undefined && detail.trim() !== ''
    ? detail
    : fallback;
}
