/*
 * Module Name
 *
 *      alert-people.test.ts
 *
 * Abstract
 *
 *      Tests: the alert list order; who can be added and who is shown.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import type { AlertPerson } from '@site/components/alerts/alerts-api';
import {
  addable,
  addId,
  checkLine,
  emailText,
  EMAIL_SHAPE,
  idsOf,
  listed,
  moveId,
  pushoverText,
  reachText,
  removeId,
  TOKEN_SHAPE,
  tokenText,
} from '@site/components/admin/settings/alert-people';

function person(
  overrides: Partial<AlertPerson> & Pick<AlertPerson, 'personId'>,
): AlertPerson {
  return {
    name: `Person ${overrides.personId}`,
    roles: ['crew'],
    pushover: { subscribed: true, since: '2026-12-01T12:00:00+00:00' },
    email: null,
    onList: false,
    position: null,
    eligible: true,
    ...overrides,
  };
}

describe('the alert list order', () => {
  it('reads the stored ids and ignores anything that is not text', () => {
    expect(idsOf(['a', 'b'])).toEqual(['a', 'b']);
    expect(idsOf([1, null, 'c'])).toEqual(['c']);
    expect(idsOf(undefined)).toEqual([]);
    expect(idsOf('a')).toEqual([]);
  });

  it('moves a person up and down by one, and not past either end', () => {
    expect(moveId(['a', 'b', 'c'], 'b', -1)).toEqual(['b', 'a', 'c']);
    expect(moveId(['a', 'b', 'c'], 'b', 1)).toEqual(['a', 'c', 'b']);
    expect(moveId(['a', 'b', 'c'], 'a', -1)).toEqual(['a', 'b', 'c']);
    expect(moveId(['a', 'b', 'c'], 'c', 1)).toEqual(['a', 'b', 'c']);
    expect(moveId(['a', 'b'], 'z', 1)).toEqual(['a', 'b']);
  });

  it('removes and adds without changing the others or repeating anyone', () => {
    expect(removeId(['a', 'b', 'c'], 'b')).toEqual(['a', 'c']);
    expect(addId(['a'], 'b')).toEqual(['a', 'b']);
    expect(addId(['a', 'b'], 'b')).toEqual(['a', 'b']);
  });

  it('never changes the list it was given', () => {
    const ids = ['a', 'b'];
    moveId(ids, 'a', 1);
    removeId(ids, 'a');
    addId(ids, 'c');
    expect(ids).toEqual(['a', 'b']);
  });
});

describe('who can be added and who is shown', () => {
  const people = [
    person({ personId: 'a' }),
    person({ personId: 'b', pushover: { subscribed: false, since: null } }),
    person({ personId: 'c', eligible: false }),
    person({ personId: 'd' }),
  ];

  it('offers anyone who has subscribed, can be alerted and is not on the list', () => {
    expect(
      addable(people, ['d']).map((candidate) => candidate.personId),
    ).toEqual(['a']);
    expect(addable(people, [])).toHaveLength(2);
  });

  it('shows the list in its own order, and an unknown id as a person to remove', () => {
    const shown = listed(people, ['d', 'zzz', 'a']);
    expect(shown.map((candidate) => candidate.personId)).toEqual([
      'd',
      'zzz',
      'a',
    ]);
    expect(shown[1]?.name).toBe('Someone no longer on the site');
    expect(shown.map((candidate) => reachText(candidate))[1]).toMatch(
      /Remove them from the list/,
    );
  });

  it('warns about a listed person nothing can reach', () => {
    expect(
      reachText(
        person({ personId: 'x', pushover: { subscribed: false, since: null } }),
      ),
    ).toMatch(/Nothing can reach/);
    expect(reachText(person({ personId: 'x' }))).toBeNull();
    expect(
      reachText(
        person({
          personId: 'x',
          pushover: { subscribed: false, since: null },
          email: 's•••@example.com',
        }),
      ),
    ).toBeNull();
  });
});

describe('what a channel says', () => {
  it('says the Pushover state and the masked email, never more', () => {
    expect(pushoverText(person({ personId: 'a' }))).toMatch(
      /^Subscribed since /,
    );
    expect(
      pushoverText(
        person({ personId: 'a', pushover: { subscribed: false, since: null } }),
      ),
    ).toBe('Not subscribed');
    expect(
      emailText(person({ personId: 'a', email: 's•••@example.com' })),
    ).toBe('s•••@example.com');
    expect(emailText(person({ personId: 'a' }))).toBe('No email');
  });

  it('reports each check result in plain words', () => {
    expect(checkLine('Sam', 'ok', null)).toBe('Sam: works');
    expect(checkLine('Sam', 'cleared', null)).toMatch(
      /no longer accepts their subscription, so it was removed/,
    );
    expect(checkLine('Sam', 'error', 'timed out')).toBe(
      'Sam: could not be checked (timed out)',
    );
    expect(checkLine('Sam', 'error', null)).toBe('Sam: could not be checked');
  });

  it('says when the token was set and never anything of it', () => {
    expect(tokenText(false, null)).toBe('Not set');
    expect(tokenText(true, null)).toBe('Set');
    expect(tokenText(true, '2026-12-01T12:00:00+00:00')).toMatch(
      /^Set on .*2026/,
    );
  });

  it('checks the shape of a token and of an email before asking the server', () => {
    expect(TOKEN_SHAPE.test('a'.repeat(30))).toBe(true);
    expect(TOKEN_SHAPE.test('a'.repeat(29))).toBe(false);
    expect(TOKEN_SHAPE.test(`${'a'.repeat(29)}-`)).toBe(false);
    expect(EMAIL_SHAPE.test('person@example.com')).toBe(true);
    expect(EMAIL_SHAPE.test('person@example')).toBe(false);
  });
});
