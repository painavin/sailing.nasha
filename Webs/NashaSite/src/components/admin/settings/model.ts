/*
 * Module Name
 *
 *      model.ts
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *
 * Abstract
 *
 *      The settings page's view of the API: types from the generated schema,
 *      and the pure helpers around them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Schemas } from '../../../api/client';
import { toNumber } from '../../logbook/data/logbook-api';

export type SettingView = Schemas['SettingView'];
export type CategoryView = Schemas['SettingCategoryView'];
export type ChangeView = Schemas['SettingChangeView'];

export const GROUPS = [
  'The boat',
  'The logbook',
  'People and alerts',
  'System',
] as const;

// The action rows that do something today.
export const PROCESS_KEY = 'Nasha:Tracking:ProcessNow';

// The Send a test alarm row, and the system-written boat time zone its times
// are shown in.
export const TEST_ALARM_KEY = 'Nasha:Alerts:SendTest';
export const BOAT_TIME_ZONE_KEY = 'Nasha:Logbook:BoatTimeZone';

export type Json =
  null | boolean | number | string | Json[] | { [key: string]: Json };

export interface ListItem {
  name: string;
  on?: boolean;
}

// The zone radius limits and the default; the server checks the same range
// (privacy zones).
export const ZONE_MIN_RADIUS_NM = 0.1;
export const ZONE_MAX_RADIUS_NM = 500;
export const ZONE_DEFAULT_RADIUS_NM = 25;

export interface Zone {
  name: string;
  lat: number;
  lon: number;
  radiusNm: number;
}

// Value and action rows that nothing reads or runs yet: shown greyed with a
// "Coming soon" badge and never editable.
export function isComingSoon(setting: SettingView): boolean {
  return (
    (setting.kind === 'value' || setting.kind === 'action') && !setting.wired
  );
}

export function isEditable(setting: SettingView): boolean {
  return setting.kind === 'value' && setting.wired;
}

// Lists, long text, the public delay slider, the Process positions row and the
// Test alarm row (buttons, a result and a status line) sit under their label
// instead of beside it.
export function isStacked(setting: SettingView): boolean {
  return (
    setting.type === 'list' ||
    setting.type === 'clockduration' ||
    (setting.kind === 'action' &&
      setting.key === PROCESS_KEY &&
      setting.wired) ||
    (setting.kind === 'action' &&
      setting.key === TEST_ALARM_KEY &&
      setting.wired) ||
    (setting.type === 'text' &&
      setting.kind !== 'fact' &&
      toNumber(setting.maxLength) > 120)
  );
}

export function numberOf(value: unknown): number {
  return typeof value === 'number' || typeof value === 'string'
    ? toNumber(value)
    : 0;
}

export function sizeOf(setting: SettingView): {
  min: number | null;
  max: number | null;
  maxItems: number;
} {
  return {
    min: setting.min === null ? null : toNumber(setting.min),
    max: setting.max === null ? null : toNumber(setting.max),
    maxItems: toNumber(setting.maxItems),
  };
}

// Words are all required, in any order, against the label, help, section,
// category, unit and keywords.
export function matchesQuery(
  setting: SettingView,
  query: string,
  categories: readonly CategoryView[],
): boolean {
  const category =
    categories.find((candidate) => candidate.id === setting.category)?.label ??
    '';
  const haystack = [
    setting.label,
    setting.help,
    setting.section,
    category,
    setting.unit ?? '',
    ...setting.keywords,
  ]
    .join(' ')
    .toLowerCase();
  return query
    .toLowerCase()
    .split(/\s+/)
    .filter((word) => word !== '')
    .every((word) => haystack.includes(word));
}

// The word drawn beside a companion's switch: its short label ("Public"), else
// its full label.
export function companionText(setting: SettingView): string {
  return setting.companionLabel ?? setting.label;
}

// Settings the page shows inside another setting's row
// (SettingView.companions), not as rows of their own.
export function companionKeys(settings: readonly SettingView[]): Set<string> {
  return new Set(settings.flatMap((setting) => setting.companions ?? []));
}

// The rows the page lists: every setting except the companions, which sit
// inside their parent's row.
export function listedRows(settings: readonly SettingView[]): SettingView[] {
  const inside = companionKeys(settings);
  return settings.filter((setting) => !inside.has(setting.key));
}

export function searchSettings(
  settings: readonly SettingView[],
  query: string,
  categories: readonly CategoryView[],
): SettingView[] {
  if (query.trim() === '') {
    return [];
  }
  // A companion that matches finds its parent's row, because that is where it
  // is shown.
  return listedRows(settings).filter(
    (setting) =>
      matchesQuery(setting, query, categories) ||
      (setting.companions ?? []).some((key) => {
        const companion = settings.find((candidate) => candidate.key === key);
        return (
          companion !== undefined && matchesQuery(companion, query, categories)
        );
      }),
  );
}

export function groupBy<T>(
  rows: readonly T[],
  key: (row: T) => string,
): [string, T[]][] {
  const groups: [string, T[]][] = [];
  for (const row of rows) {
    const name = key(row);
    const found = groups.find(([other]) => other === name);
    if (found) {
      found[1].push(row);
    } else {
      groups.push([name, [row]]);
    }
  }
  return groups;
}

// The ids the sidebar walks with the arrow keys: Home first, then the
// categories in order.
export function navOrder(categories: readonly CategoryView[]): string[] {
  return ['home', ...categories.map((category) => category.id)];
}

export function nextNavId(
  order: readonly string[],
  current: string,
  key: string,
): string | null {
  const at = Math.max(0, order.indexOf(current));
  switch (key) {
    case 'ArrowDown':
      return order[Math.min(order.length - 1, at + 1)] ?? null;
    case 'ArrowUp':
      return order[Math.max(0, at - 1)] ?? null;
    case 'Home':
      return order[0] ?? null;
    case 'End':
      return order[order.length - 1] ?? null;
    default:
      return null;
  }
}

export function asListItems(value: unknown): ListItem[] {
  if (!Array.isArray(value)) {
    return [];
  }
  return value.flatMap((item: unknown) => {
    if (typeof item === 'string') {
      return [{ name: item }];
    }
    if (
      typeof item === 'object' &&
      item !== null &&
      'name' in item &&
      typeof item.name === 'string'
    ) {
      return [{ name: item.name, on: 'on' in item ? item.on === true : false }];
    }
    return [];
  });
}

export function asZones(value: unknown): Zone[] {
  if (!Array.isArray(value)) {
    return [];
  }
  return value.flatMap((item: unknown) => {
    if (typeof item !== 'object' || item === null) {
      return [];
    }
    const record = item as Record<string, unknown>;
    return typeof record.name === 'string'
      ? [
          {
            name: record.name,
            lat: numberOf(record.lat),
            lon: numberOf(record.lon),
            radiusNm: numberOf(record.radiusNm),
          },
        ]
      : [];
  });
}

export interface ZoneDiff {
  removed: string[];
  shrunk: string[];
}

// The same rule as the server's PrivacyZones.Diff: removing, moving or
// shrinking a zone can make positions public.
export function zoneRisk(
  before: readonly Zone[],
  after: readonly Zone[],
): ZoneDiff {
  const kept = new Map(after.map((zone) => [zone.name.toLowerCase(), zone]));
  const removed: string[] = [];
  const shrunk: string[] = [];
  for (const zone of before) {
    const next = kept.get(zone.name.toLowerCase());
    if (!next) {
      removed.push(zone.name);
    } else if (
      next.radiusNm < zone.radiusNm ||
      next.lat !== zone.lat ||
      next.lon !== zone.lon
    ) {
      shrunk.push(zone.name);
    }
  }
  return { removed, shrunk };
}

// Client-side checks of a zone being typed; the server checks again.
export function zoneProblem(
  zone: Zone,
  others: readonly Zone[],
): string | null {
  const name = zone.name.trim();
  if (name === '' || name.length > 60) {
    return 'Give the zone a name of 1 to 60 characters.';
  }
  if (
    others.some(
      (other) => other.name.trim().toLowerCase() === name.toLowerCase(),
    )
  ) {
    return 'Another zone already has that name.';
  }
  if (!Number.isFinite(zone.lat) || zone.lat < -90 || zone.lat > 90) {
    return 'Latitude must be a number from -90 to 90.';
  }
  if (!Number.isFinite(zone.lon) || zone.lon < -180 || zone.lon > 180) {
    return 'Longitude must be a number from -180 to 180.';
  }
  if (
    !Number.isFinite(zone.radiusNm) ||
    zone.radiusNm < ZONE_MIN_RADIUS_NM ||
    zone.radiusNm > ZONE_MAX_RADIUS_NM
  ) {
    return `The radius must be from ${String(ZONE_MIN_RADIUS_NM)} to ${String(ZONE_MAX_RADIUS_NM)} nautical miles.`;
  }
  return null;
}

// A date input holds yyyy-mm-dd; the setting is that day at midnight UTC.
export function instantToDate(value: unknown): string {
  return typeof value === 'string' ? value.slice(0, 10) : '';
}

export function dateToInstant(date: string): string {
  return `${date}T00:00:00Z`;
}

export function showValue(setting: SettingView): string {
  const { value } = setting;
  if (Array.isArray(value)) {
    return `${String(value.length)} ${value.length === 1 ? 'entry' : 'entries'}`;
  }
  if (typeof value === 'boolean') {
    return value ? 'On' : 'Off';
  }
  return display(value);
}

// Text for a value of any kind, without ever printing "[object Object]".
export function display(value: unknown): string {
  if (typeof value === 'string') {
    return value;
  }
  if (typeof value === 'number' || typeof value === 'boolean') {
    return String(value);
  }
  return value === null || value === undefined ? '' : JSON.stringify(value);
}
