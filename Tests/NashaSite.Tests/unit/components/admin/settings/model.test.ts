/*
 * Module Name
 *
 *      model.test.ts
 *
 * Abstract
 *
 *      Tests: companion settings shown inside another row; settings model.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { sampleCategories, sampleSetting, sampleSettingList } from './fixtures';
import {
  asListItems,
  asZones,
  companionText,
  dateToInstant,
  display,
  groupBy,
  instantToDate,
  isComingSoon,
  isEditable,
  isStacked,
  listedRows,
  matchesQuery,
  navOrder,
  nextNavId,
  searchSettings,
  zoneProblem,
  zoneRisk,
  type Zone,
} from '@site/components/admin/settings/model';

describe('companion settings shown inside another row', () => {
  const file = sampleSetting({
    key: 'T:File',
    category: 'map',
    label: 'Some file in use',
    companions: ['T:Public', 'T:Private'],
  });
  const publicSwitch = sampleSetting({
    key: 'T:Public',
    category: 'map',
    label: 'Draw them on the public map',
    type: 'bool',
  });
  const privateSwitch = sampleSetting({
    key: 'T:Private',
    category: 'map',
    label: 'Draw them on the private map',
    type: 'bool',
  });
  const all = [file, publicSwitch, privateSwitch];

  it('lists the parent and leaves the companions out as rows', () => {
    expect(listedRows(all).map((row) => row.key)).toEqual(['T:File']);
    expect(listedRows([publicSwitch]).map((row) => row.key)).toEqual([
      'T:Public',
    ]);
  });

  it('draws the short label beside the switch and the full label when there is none', () => {
    expect(companionText({ ...publicSwitch, companionLabel: 'Public' })).toBe(
      'Public',
    );
    expect(companionText(privateSwitch)).toBe('Draw them on the private map');
  });

  it('finds the parent row when only a companion matches the search', () => {
    expect(
      searchSettings(all, 'private map', sampleCategories).map(
        (row) => row.key,
      ),
    ).toEqual(['T:File']);
    expect(searchSettings(all, '', sampleCategories)).toEqual([]);
  });
});

function pick(key: string) {
  const found = sampleSettingList.find((row) => row.key === key);
  if (!found) {
    throw new Error(`The sample has no ${key}.`);
  }
  return found;
}

const zone = (name: string, lat = 10, lon = 20, radiusNm = 25): Zone => ({
  name,
  lat,
  lon,
  radiusNm,
});

describe('settings model', () => {
  it('marks unwired value rows Coming soon and only wired value rows editable', () => {
    const region = pick('Nasha:General:CruisingRegion');
    const port = pick('Nasha:General:ContactForwardTo');
    const version = pick('Nasha:About:Version');
    expect(isComingSoon(region)).toBe(false);
    expect(isEditable(region)).toBe(true);
    expect(isComingSoon(port)).toBe(true);
    expect(isEditable(port)).toBe(false);
    // An action is Coming soon until something runs it; a working one has no
    // badge and is never editable as a value.
    expect(isComingSoon(pick('Nasha:Tracking:ProcessNow'))).toBe(false);
    expect(isComingSoon(pick('Nasha:Data:Export'))).toBe(true);
    expect(isEditable(pick('Nasha:Tracking:ProcessNow'))).toBe(false);
    // A fact is shown as it is: no badge, never editable.
    expect(isComingSoon(version)).toBe(false);
    expect(isEditable(version)).toBe(false);
  });

  it('puts lists and long text under their label', () => {
    expect(
      isStacked(
        sampleSetting({
          key: 'a',
          category: 'general',
          label: 'A',
          type: 'list',
        }),
      ),
    ).toBe(true);
    expect(
      isStacked(
        sampleSetting({
          key: 'a',
          category: 'general',
          label: 'A',
          maxLength: 280,
        }),
      ),
    ).toBe(true);
    expect(
      isStacked(
        sampleSetting({
          key: 'a',
          category: 'general',
          label: 'A',
          maxLength: 40,
        }),
      ),
    ).toBe(false);
    // A read-only fact keeps the catalog's default text size of 500 but reads
    // on the label's line.
    expect(
      isStacked(
        sampleSetting({
          key: 'a',
          category: 'about',
          label: 'A',
          kind: 'fact',
          maxLength: 500,
        }),
      ),
    ).toBe(false);
  });

  it('finds a setting by any word of its label, help, section, category, unit or keywords', () => {
    const region = pick('Nasha:General:CruisingRegion');
    const delay = pick('Nasha:Public:DelayMinutes');
    expect(matchesQuery(region, 'cruising', sampleCategories)).toBe(true);
    expect(matchesQuery(region, 'season never', sampleCategories)).toBe(true);
    expect(matchesQuery(region, 'WHERE', sampleCategories)).toBe(true);
    expect(matchesQuery(delay, 'minutes', sampleCategories)).toBe(true);
    expect(matchesQuery(delay, 'privacy', sampleCategories)).toBe(true);
    expect(matchesQuery(delay, 'cruising', sampleCategories)).toBe(false);
  });

  it('searches every setting, wired or not, and returns nothing for a blank query', () => {
    expect(searchSettings(sampleSettingList, '  ', sampleCategories)).toEqual(
      [],
    );
    expect(
      searchSettings(sampleSettingList, 'contact form', sampleCategories).map(
        (row) => row.key,
      ),
    ).toEqual(['Nasha:General:ContactForwardTo']);
    expect(
      searchSettings(sampleSettingList, 'alerts wind', sampleCategories),
    ).toHaveLength(1);
  });

  it('groups rows in the order they first appear', () => {
    const groups = groupBy(sampleSettingList, (row) => row.category);
    expect(groups.map(([name]) => name)).toEqual([
      'general',
      'public',
      'map',
      'alerts',
      'about',
    ]);
    expect(groups[0]?.[1]).toHaveLength(3);
  });

  it('walks the sidebar with the arrow keys, Home and End, stopping at the ends', () => {
    const order = navOrder(sampleCategories);
    expect(order).toEqual([
      'home',
      'general',
      'public',
      'map',
      'alerts',
      'about',
    ]);
    expect(nextNavId(order, 'home', 'ArrowDown')).toBe('general');
    expect(nextNavId(order, 'about', 'ArrowDown')).toBe('about');
    expect(nextNavId(order, 'home', 'ArrowUp')).toBe('home');
    expect(nextNavId(order, 'alerts', 'Home')).toBe('home');
    expect(nextNavId(order, 'general', 'End')).toBe('about');
    expect(nextNavId(order, 'general', 'a')).toBeNull();
  });

  it('turns an instant into a date input value and back at midnight UTC', () => {
    expect(instantToDate('2025-01-01T00:00:00Z')).toBe('2025-01-01');
    expect(dateToInstant('2025-03-01')).toBe('2025-03-01T00:00:00Z');
    expect(instantToDate(null)).toBe('');
  });

  it('reads list items and zones from whatever the API sent', () => {
    expect(asListItems(['a', { name: 'b', on: true }, 3])).toEqual([
      { name: 'a' },
      { name: 'b', on: true },
    ]);
    expect(
      asZones([{ name: 'Z', lat: 1, lon: '2', radiusNm: 3 }, 'x']),
    ).toEqual([zone('Z', 1, 2, 3)]);
    expect(asZones('nope')).toEqual([]);
  });

  it('never prints [object Object]', () => {
    expect(display({ a: 1 })).toBe('{"a":1}');
    expect(display(null)).toBe('');
    expect(display(25)).toBe('25');
  });
});

describe('privacy zone rules', () => {
  const zoneA = zone('A', 1, 1, 25);
  const before = [zoneA, zone('B', 2, 2, 10)];

  it('flags a removed zone, a smaller radius and a moved zone, and nothing for an addition or growth', () => {
    expect(zoneRisk(before, [zoneA]).removed).toEqual(['B']);
    expect(zoneRisk(before, [zoneA, zone('B', 2, 2, 9.9)]).shrunk).toEqual([
      'B',
    ]);
    expect(zoneRisk(before, [zoneA, zone('B', 2.5, 2, 10)]).shrunk).toEqual([
      'B',
    ]);
    expect(zoneRisk(before, [...before, zone('C')])).toEqual({
      removed: [],
      shrunk: [],
    });
    expect(zoneRisk(before, [zoneA, zone('B', 2, 2, 50)])).toEqual({
      removed: [],
      shrunk: [],
    });
  });

  it.each([
    [zone('', 1, 1), 'name'],
    [zone('x'.repeat(61), 1, 1), 'name'],
    [zone('Z', 90.001, 1), 'Latitude'],
    [zone('Z', 1, -180.001), 'Longitude'],
    [zone('Z', 1, 1, 0.09), 'radius'],
    [zone('Z', 1, 1, 500.1), 'radius'],
    [zone('Z', Number.NaN, 1), 'Latitude'],
  ])('refuses %j (%s)', (candidate, word) => {
    expect(zoneProblem(candidate, [])).toContain(word);
  });

  it('accepts a zone right on every limit and refuses a repeated name', () => {
    expect(zoneProblem(zone('Z', -90, 180, 0.1), [])).toBeNull();
    expect(zoneProblem(zone('Z', 90, -180, 500), [])).toBeNull();
    expect(zoneProblem(zone('z'), [zone('Z')])).toContain('already');
  });
});
