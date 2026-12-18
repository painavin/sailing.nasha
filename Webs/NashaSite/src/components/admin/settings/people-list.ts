/*
 * Module Name
 *
 *      people-list.ts
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md
 *
 * Abstract
 *
 *      "Who has which role" on the settings page: the text and the page-merging
 *      rules, with no React (the people list).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Schemas } from '../../../api/client';
import { toNumber } from '../../logbook/data/logbook-api';

export type PeopleList = Schemas['PeopleList'];
export type PeopleGroupPage = Schemas['PeopleGroupPage'];

export const PAGE_SIZE = 10;
// The server refuses a longer search, so the box stops at the same length.
export const MAX_SEARCH = 50;
export const SEARCH_DELAY_MS = 300;

export const GROUP_ORDER = [
  'owner',
  'editor',
  'crew',
  'lookout',
  'guest',
] as const;
export type GroupRole = (typeof GROUP_ORDER)[number];

const SINGULAR: Record<GroupRole, string> = {
  owner: 'Owner',
  editor: 'Editor',
  crew: 'Crew',
  lookout: 'Lookout',
  guest: 'Guest',
};
// Crew is the same either way, as in "3 Crew".
const PLURAL: Record<GroupRole, string> = {
  owner: 'Owners',
  editor: 'Editors',
  crew: 'Crew',
  lookout: 'Lookouts',
  guest: 'Guests',
};

export function isGroupRole(role: string): role is GroupRole {
  return (GROUP_ORDER as readonly string[]).includes(role);
}

export function roleLabel(role: GroupRole, count: number): string {
  return count === 1 ? SINGULAR[role] : PLURAL[role];
}

export function countOf(group: Pick<PeopleGroupPage, 'total'>): number {
  return toNumber(group.total);
}

// "5 people: 1 Owner, 0 Editors, 3 Crew, 1 Lookout, 12 Guests". Zeros show for
// the four working roles; Guests only when there are some.
export function summaryText(list: PeopleList): string {
  const total = toNumber(list.total);
  const parts = GROUP_ORDER.flatMap((role) => {
    const count = toNumber(
      list.groups.find((group) => group.role === role)?.total ?? 0,
    );
    return role === 'guest' && count === 0
      ? []
      : [`${String(count)} ${roleLabel(role, count)}`];
  });
  return `${String(total)} ${total === 1 ? 'person' : 'people'}: ${parts.join(', ')}`;
}

// "3 of 40 match" while a search is on.
export function matchText(matching: number, total: number): string {
  return `${String(matching)} of ${String(total)} ${matching === 1 ? 'matches' : 'match'}`;
}

export function shownText(shown: number, of: number, role: GroupRole): string {
  return `Showing ${String(shown)} of ${String(of)} ${roleLabel(role, of)}`;
}

export function showMoreLabel(remaining: number): string {
  return `Show ${String(Math.min(PAGE_SIZE, remaining))} more`;
}

// The guests button text: "12 Guests, show them" (and the matching "hide them"
// once open).
export function guestsToggleText(count: number, open: boolean): string {
  return `${String(count)} ${roleLabel('guest', count)}, ${open ? 'hide' : 'show'} them`;
}

export function cleanSearch(text: string): string {
  return text.trim().slice(0, MAX_SEARCH);
}

// Reads the first answer the settings call carries; anything of another shape
// is no list at all.
export function parsePeopleList(value: unknown): PeopleList | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return null;
  }
  const { total, matching, groups } = value as Record<string, unknown>;
  if (
    typeof total !== 'number' ||
    typeof matching !== 'number' ||
    !Array.isArray(groups)
  ) {
    return null;
  }
  return value as PeopleList;
}

// A page of a group appended to what is shown. The server's cursor is on the
// sort key, so there is nothing to de-duplicate.
export function appendPage(
  group: PeopleGroupPage,
  page: PeopleGroupPage,
): PeopleGroupPage {
  return { ...page, people: [...group.people, ...page.people] };
}

// The rows after the ones on screen are the group's matches minus what has been
// shown.
export function remainingOf(group: PeopleGroupPage): number {
  return Math.max(0, toNumber(group.matching) - group.people.length);
}

// "also lookout" for someone who holds more than the role they are listed
// under.
export function alsoText(roles: string[], listedUnder: string): string {
  const others = roles.filter((role) => role !== listedUnder);
  return others.length === 0 ? '' : `also ${others.join(', ')}`;
}
