import { describe, expect, it } from 'vitest';
import {
  buildZoneGroups,
  cityOf,
  formatOffset,
  offsetMinutes,
  regionOf,
  zoneOption,
} from './time-zones';

// A winter and a summer instant in the northern hemisphere, to see daylight saving move the offset.
const winter = new Date('2026-01-15T12:00:00Z');
const summer = new Date('2026-07-15T12:00:00Z');

describe('offsetMinutes and formatOffset', () => {
  it('reads whole-hour, half-hour and 45-minute zones', () => {
    expect(offsetMinutes('UTC', winter)).toBe(0);
    expect(offsetMinutes('America/New_York', winter)).toBe(-300);
    expect(offsetMinutes('Asia/Kolkata', winter)).toBe(330);
    expect(offsetMinutes('Asia/Kathmandu', winter)).toBe(345);
  });

  it('follows daylight saving: New York is UTC-05:00 in winter and UTC-04:00 in summer, India never moves', () => {
    expect(formatOffset(offsetMinutes('America/New_York', winter) ?? 0)).toBe('UTC-05:00');
    expect(formatOffset(offsetMinutes('America/New_York', summer) ?? 0)).toBe('UTC-04:00');
    expect(offsetMinutes('Asia/Kolkata', summer)).toBe(330);
    expect(offsetMinutes('Australia/Sydney', winter)).toBe(660);
    expect(offsetMinutes('Australia/Sydney', summer)).toBe(600);
  });

  it('formats signs, padding and minutes', () => {
    expect(formatOffset(0)).toBe('UTC+00:00');
    expect(formatOffset(-300)).toBe('UTC-05:00');
    expect(formatOffset(330)).toBe('UTC+05:30');
    expect(formatOffset(345)).toBe('UTC+05:45');
    expect(formatOffset(-570)).toBe('UTC-09:30');
    expect(formatOffset(840)).toBe('UTC+14:00');
  });

  it('returns null for an id this browser does not know, instead of throwing', () => {
    expect(offsetMinutes('Not/AZone', winter)).toBeNull();
  });
});

describe('labels', () => {
  it('names the city, then the id, after the offset', () => {
    expect(zoneOption('America/New_York', winter).label).toBe(
      '(UTC-05:00) New York (America/New_York)',
    );
    expect(zoneOption('Asia/Kolkata', winter).label).toBe('(UTC+05:30) Kolkata (Asia/Kolkata)');
    expect(zoneOption('Asia/Kathmandu', winter).label).toBe(
      '(UTC+05:45) Kathmandu (Asia/Kathmandu)',
    );
    expect(zoneOption('America/New_York', summer).label).toBe(
      '(UTC-04:00) New York (America/New_York)',
    );
  });

  it('uses the last part of a deep id as the city, and shows UTC once', () => {
    expect(cityOf('America/Argentina/Buenos_Aires')).toBe('Buenos Aires');
    expect(zoneOption('UTC', winter).label).toBe('(UTC+00:00) UTC');
    expect(regionOf('America/Argentina/Buenos_Aires')).toBe('America');
    expect(regionOf('UTC')).toBe('Other');
  });

  it('shows the id alone when the offset is unknown', () => {
    expect(zoneOption('Not/AZone', winter).label).toBe('AZone (Not/AZone)');
  });
});

describe('buildZoneGroups', () => {
  const ids = [
    'UTC',
    'Europe/London',
    'America/New_York',
    'America/Chicago',
    'America/Toronto',
    'Asia/Kolkata',
    'Asia/Kathmandu',
    'Asia/Dhaka',
    'America/Los_Angeles',
  ];

  it('groups by region in name order with Other last', () => {
    expect(buildZoneGroups(ids, winter).map((group) => group.region)).toEqual([
      'America',
      'Asia',
      'Europe',
      'Other',
    ]);
  });

  it('sorts inside a region by offset, then by city', () => {
    const america = buildZoneGroups(ids, winter).find((group) => group.region === 'America');
    expect(america?.options.map((option) => option.city)).toEqual([
      'Los Angeles',
      'Chicago',
      'New York',
      'Toronto',
    ]);
    const asia = buildZoneGroups(ids, winter).find((group) => group.region === 'Asia');
    expect(asia?.options.map((option) => option.id)).toEqual([
      'Asia/Kolkata',
      'Asia/Kathmandu',
      'Asia/Dhaka',
    ]);
  });

  it('keeps every id exactly once and places a zone the browser cannot read last in its region', () => {
    const groups = buildZoneGroups([...ids, 'Asia/Nowhere'], winter);
    expect(groups.flatMap((group) => group.options).map((option) => option.id)).toHaveLength(
      ids.length + 1,
    );
    expect(groups.find((group) => group.region === 'Asia')?.options.at(-1)?.id).toBe(
      'Asia/Nowhere',
    );
  });
});
