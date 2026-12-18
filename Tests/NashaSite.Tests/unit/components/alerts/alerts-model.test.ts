/*
 * Module Name
 *
 *      alerts-model.test.ts
 *
 * Abstract
 *
 *      Tests: parseReturnQuery; what each outcome says.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  canSubscribe,
  INVALID_LINK,
  isPushoverAddress,
  parseReturnQuery,
  problemText,
  returnText,
  stateOfFailure,
  stateOfOutcome,
  subscribedSince,
  type ReturnState,
} from '@site/components/alerts/alerts-model';

const FAKE_KEY = 'uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA';

describe('parseReturnQuery', () => {
  it('reads the random value and Pushover’s own fields', () => {
    expect(
      parseReturnQuery(`?rand=abc_DEF-123&pushover_user_key=${FAKE_KEY}`),
    ).toEqual({
      rand: 'abc_DEF-123',
      pushoverUserKey: FAKE_KEY,
      unsubscribed: false,
      declined: false,
    });
  });

  it('reads a leaving: a blank key and the unsubscribed flag', () => {
    expect(
      parseReturnQuery('?rand=abc&pushover_user_key=&pushover_unsubscribed=1'),
    ).toEqual({
      rand: 'abc',
      pushoverUserKey: '',
      unsubscribed: true,
      declined: false,
    });
  });

  it('reads a decline', () => {
    expect(parseReturnQuery('?rand=abc&declined=1')).toMatchObject({
      declined: true,
      pushoverUserKey: '',
    });
  });

  it.each(['', '?', '?rand=', '?rand=%20', `?pushover_user_key=${FAKE_KEY}`])(
    'has nothing to send without a random value: %j',
    (search) => {
      expect(parseReturnQuery(search)).toBeNull();
    },
  );

  it('treats only the number 1 as a flag', () => {
    expect(
      parseReturnQuery('?rand=abc&pushover_unsubscribed=true&declined=yes'),
    ).toMatchObject({
      unsubscribed: false,
      declined: false,
    });
  });
});

describe('what each outcome says', () => {
  it('says the four plain results', () => {
    expect(returnText('subscribed')).toBe(
      'You are subscribed. Alarms will ring your phone.',
    );
    expect(returnText('unsubscribed')).toBe('You are unsubscribed.');
    expect(returnText('declined')).toBe('You did not subscribe.');
    expect(returnText('invalid')).toBe(INVALID_LINK);
    expect(INVALID_LINK).toBe(
      'That link is no longer valid. Go back to your account and press Subscribe again.',
    );
  });

  it('tells a signed out person to sign in and press Subscribe again', () => {
    expect(returnText('signedOut')).toMatch(/not signed in/);
    expect(returnText('signedOut')).toMatch(/press Subscribe again/);
  });

  it('never names a requirement or decision number', () => {
    const states: ReturnState[] = [
      'working',
      'subscribed',
      'unsubscribed',
      'declined',
      'invalid',
      'signedOut',
      'notAllowed',
      'failed',
    ];
    for (const state of states) {
      expect(returnText(state)).not.toMatch(/decision|#\d|\b[A-Z]\d{1,2}\b/);
    }
  });

  it('maps the server’s word, and anything else is a failure, never a success', () => {
    expect(stateOfOutcome('subscribed')).toBe('subscribed');
    expect(stateOfOutcome('unsubscribed')).toBe('unsubscribed');
    expect(stateOfOutcome('declined')).toBe('declined');
    expect(stateOfOutcome('something else')).toBe('failed');
  });

  it('maps a refused call to its message', () => {
    expect(stateOfFailure('unauthorized')).toBe('signedOut');
    expect(stateOfFailure('forbidden')).toBe('notAllowed');
    expect(stateOfFailure('validation')).toBe('invalid');
    expect(stateOfFailure('failed')).toBe('failed');
    expect(stateOfFailure('notFound')).toBe('failed');
  });
});

describe('the browser only goes to Pushover', () => {
  it('accepts Pushover’s subscribe page with the return links on it', () => {
    expect(
      isPushoverAddress(
        'https://pushover.net/subscribe/SVNasha-abc123?success=x&failure=y',
      ),
    ).toBe(true);
  });

  it.each([
    'https://evil.example/subscribe/abc?success=x',
    'http://pushover.net/subscribe/abc?success=x',
    'https://pushover.net.evil.example/subscribe/abc?success=x',
    'https://pushover.net/other/abc?success=x',
    'https://pushover.net/subscribe/abc',
    'javascript:alert(1)',
    '',
  ])('refuses %j', (address) => {
    expect(isPushoverAddress(address)).toBe(false);
  });
});

describe('roles and dates', () => {
  it('lets the four working roles subscribe and nobody else', () => {
    for (const role of ['crew', 'lookout', 'editor', 'owner']) {
      expect(canSubscribe([role])).toBe(true);
    }
    expect(canSubscribe(['guest'])).toBe(false);
    expect(canSubscribe([])).toBe(false);
  });

  it('says since when, or just that they are subscribed', () => {
    expect(subscribedSince('2026-12-01T12:00:00+00:00')).toMatch(
      /^Subscribed since .*2026/,
    );
    expect(subscribedSince(null)).toBe('Subscribed');
    expect(subscribedSince('not a date')).toBe('Subscribed');
  });

  it('shows the server’s own words when it gave some', () => {
    expect(
      problemText(
        'The Owner must set the Pushover subscription address first.',
        'x',
      ),
    ).toBe('The Owner must set the Pushover subscription address first.');
    expect(problemText('  ', 'fallback')).toBe('fallback');
    expect(problemText(null, 'fallback')).toBe('fallback');
  });
});
