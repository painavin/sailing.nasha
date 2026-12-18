/*
 * Module Name
 *
 *      alert-people.ts
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md
 *
 * Abstract
 *
 *      The pure side of the "Who is alerted" card: the list order and what each
 *      person's channels say.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { AlertPerson } from '../../alerts/alerts-api';
import { NOT_SUBSCRIBED, subscribedSince } from '../../alerts/alerts-model';

export const RECIPIENTS_KEY = 'Nasha:Alerts:Recipients';

export const TOKEN_SHAPE = /^[A-Za-z0-9]{30}$/;

// A rough check so an obvious slip is caught before the server's own check; the
// server decides.
export const EMAIL_SHAPE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

// The list as the setting holds it: person ids in the order they are alerted.
export function idsOf(value: unknown): string[] {
  return Array.isArray(value)
    ? value.filter((item): item is string => typeof item === 'string')
    : [];
}

export function moveId(
  ids: readonly string[],
  id: string,
  direction: -1 | 1,
): string[] {
  const from = ids.indexOf(id);
  const to = from + direction;
  if (from < 0 || to < 0 || to >= ids.length) {
    return [...ids];
  }
  const next = [...ids];
  const moved = next[from];
  const other = next[to];
  if (moved === undefined || other === undefined) {
    return next;
  }
  next[from] = other;
  next[to] = moved;
  return next;
}

export function removeId(ids: readonly string[], id: string): string[] {
  return ids.filter((candidate) => candidate !== id);
}

export function addId(ids: readonly string[], id: string): string[] {
  return ids.includes(id) ? [...ids] : [...ids, id];
}

// "Anyone who has subscribed can be added": subscribed, able to be alerted, and
// not already on the list.
export function addable(
  people: readonly AlertPerson[],
  ids: readonly string[],
): AlertPerson[] {
  return people.filter(
    (person) =>
      person.pushover.subscribed &&
      person.eligible &&
      !ids.includes(person.personId),
  );
}

// The people on the list in the list's order; an id the server no longer knows
// still shows, so it can be removed.
export function listed(
  people: readonly AlertPerson[],
  ids: readonly string[],
): AlertPerson[] {
  return ids.map(
    (id) =>
      people.find((person) => person.personId === id) ?? {
        personId: id,
        name: 'Someone no longer on the site',
        roles: [],
        pushover: { subscribed: false, since: null },
        email: null,
        onList: true,
        position: null,
        eligible: false,
      },
  );
}

export function pushoverText(person: AlertPerson): string {
  return person.pushover.subscribed
    ? subscribedSince(person.pushover.since)
    : NOT_SUBSCRIBED;
}

export function emailText(person: AlertPerson): string {
  return person.email ?? 'No email';
}

// A person on the list who nothing can reach is worth saying out loud.
export function reachText(person: AlertPerson): string | null {
  if (!person.eligible) {
    return 'Cannot be alerted any more. Remove them from the list.';
  }
  return person.pushover.subscribed || person.email !== null
    ? null
    : 'Nothing can reach this person: they have not subscribed.';
}

export function checkLine(
  name: string,
  status: string,
  detail: string | null | undefined,
): string {
  switch (status) {
    case 'ok':
      return `${name}: works`;
    case 'cleared':
      return `${name}: Pushover no longer accepts their subscription, so it was removed`;
    default:
      return `${name}: could not be checked${detail ? ` (${detail})` : ''}`;
  }
}

export function tokenText(
  set: boolean,
  updatedAt: string | null | undefined,
): string {
  if (!set) {
    return 'Not set';
  }
  const when =
    updatedAt === null || updatedAt === undefined ? null : new Date(updatedAt);
  return when === null || Number.isNaN(when.getTime())
    ? 'Set'
    : `Set on ${when.toLocaleDateString(undefined, { dateStyle: 'medium' })}`;
}
