/*
 * Module Name
 *
 *      people-list.test.ts
 *
 * Abstract
 *
 *      Tests: summaryText; the small texts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { samplePeopleAnswer } from './fixtures';
import {
  alsoText,
  appendPage,
  cleanSearch,
  guestsToggleText,
  matchText,
  parsePeopleList,
  remainingOf,
  shownText,
  showMoreLabel,
  summaryText,
  type PeopleList,
} from '@site/components/admin/settings/people-list';

function listOf(counts: Record<string, number>): PeopleList {
  const roles = ['owner', 'editor', 'crew', 'lookout', 'guest'];
  return {
    total: roles.reduce((sum, role) => sum + (counts[role] ?? 0), 0),
    matching: 0,
    groups: roles.map((role) => ({
      role,
      total: counts[role] ?? 0,
      matching: counts[role] ?? 0,
      included: true,
      people: [],
      next: null,
    })),
  };
}

describe('summaryText', () => {
  it('reads "N people: 1 Owner, 0 Editors, 3 Crew, 1 Lookout, 12 Guests" with Guests last', () => {
    expect(
      summaryText(
        listOf({ owner: 1, editor: 0, crew: 3, lookout: 1, guest: 12 }),
      ),
    ).toBe('17 people: 1 Owner, 0 Editors, 3 Crew, 1 Lookout, 12 Guests');
  });

  it('shows a zero for each working role but leaves Guests out when there are none', () => {
    expect(summaryText(listOf({ owner: 1 }))).toBe(
      '1 person: 1 Owner, 0 Editors, 0 Crew, 0 Lookouts',
    );
    expect(summaryText(listOf({}))).toBe(
      '0 people: 0 Owners, 0 Editors, 0 Crew, 0 Lookouts',
    );
  });

  it('is singular for one and plural for the rest, and never says "no role"', () => {
    const text = summaryText(
      listOf({ owner: 2, editor: 1, lookout: 2, guest: 1 }),
    );
    expect(text).toBe(
      '6 people: 2 Owners, 1 Editor, 0 Crew, 2 Lookouts, 1 Guest',
    );
    expect(text.toLowerCase()).not.toContain('no role');
  });
});

describe('the small texts', () => {
  it('counts matches', () => {
    expect(matchText(3, 40)).toBe('3 of 40 match');
    expect(matchText(1, 40)).toBe('1 of 40 matches');
    expect(matchText(0, 40)).toBe('0 of 40 match');
  });

  it('labels the Guests button and the show more button', () => {
    expect(guestsToggleText(12, false)).toBe('12 Guests, show them');
    expect(guestsToggleText(1, true)).toBe('1 Guest, hide them');
    expect(showMoreLabel(25)).toBe('Show 10 more');
    expect(showMoreLabel(4)).toBe('Show 4 more');
    expect(shownText(20, 130, 'guest')).toBe('Showing 20 of 130 Guests');
  });

  it('trims the search and stops at the server limit', () => {
    expect(cleanSearch('  José  ')).toBe('José');
    expect(cleanSearch('x'.repeat(80))).toHaveLength(50);
    expect(cleanSearch('   ')).toBe('');
  });

  it('says what else a person holds beyond the group they are listed under', () => {
    expect(alsoText(['crew', 'lookout'], 'crew')).toBe('also lookout');
    expect(alsoText(['owner'], 'owner')).toBe('');
    expect(alsoText([], 'guest')).toBe('');
  });
});

describe('parsePeopleList', () => {
  it('accepts the answer shape and nothing else', () => {
    expect(parsePeopleList(listOf({ owner: 1 }))).not.toBeNull();
    expect(parsePeopleList([])).toBeNull();
    expect(parsePeopleList(null)).toBeNull();
    expect(parsePeopleList('x')).toBeNull();
    expect(parsePeopleList({ total: 1 })).toBeNull();
  });
});

describe('paging a group', () => {
  const guestPage = (after?: string) => {
    const params = new URLSearchParams({ role: 'guest', take: '10' });
    if (after) {
      params.set('after', after);
    }
    const [group] = samplePeopleAnswer(params).groups;
    if (!group) {
      throw new Error('no guest group');
    }
    return group;
  };

  it('appends the next page and counts what is left', () => {
    const first = guestPage();
    expect(first.people).toHaveLength(10);
    expect(remainingOf(first)).toBe(15);
    const second = appendPage(first, guestPage(first.next ?? undefined));
    expect(second.people).toHaveLength(20);
    expect(remainingOf(second)).toBe(5);
    const third = appendPage(second, guestPage(second.next ?? undefined));
    expect(third.people).toHaveLength(25);
    expect(third.next).toBeNull();
    expect(remainingOf(third)).toBe(0);
    expect(new Set(third.people.map((person) => person.name)).size).toBe(25);
  });
});

describe('the sample server answer used by the page tests', () => {
  it('leaves the Guests rows out of the first load and puts them in a search', () => {
    const first = samplePeopleAnswer(new URLSearchParams());
    expect(first.groups.map((group) => group.people.length)).toEqual([
      1, 0, 3, 1, 0,
    ]);
    expect(first.groups[4]?.included).toBe(false);
    const searched = samplePeopleAnswer(new URLSearchParams({ q: 'jose' }));
    expect(searched.matching).toBe(1);
    expect(searched.groups[4]?.people.map((person) => person.name)).toEqual([
      'José García',
    ]);
  });
});
