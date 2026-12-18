/*
 * Module Name
 *
 *      time.test.ts
 *
 * Abstract
 *
 *      Tests: boat time.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  BOAT_TIME_ZONE_FALLBACK,
  agoText,
  boatDay,
  daysBetween,
  formatDay,
  formatStamp,
  fromDateInput,
  toDateInput,
  todayOnBoat,
} from '@site/components/logbook/data/time';

const TZ = BOAT_TIME_ZONE_FALLBACK;
const NOW = new Date('2026-12-08T15:00:00Z');

describe('boat time', () => {
  it('falls back to Florida while the settings carry no time zone', () => {
    expect(BOAT_TIME_ZONE_FALLBACK).toBe('America/New_York');
  });

  it('reads the calendar day on the boat, not in UTC', () => {
    // 02:00 UTC on the 9th is still the evening of the 8th in Florida.
    expect(boatDay('2026-12-09T02:00:00Z', TZ)).toBe('2026-12-08');
    expect(boatDay('2026-12-09T05:00:00Z', TZ)).toBe('2026-12-09');
  });

  it('counts whole days between calendar days', () => {
    expect(daysBetween('2026-12-08', '2026-12-05')).toBe(-3);
    expect(daysBetween('2026-12-31', '2027-01-01')).toBe(1);
    // Across the March clock change.
    expect(daysBetween('2027-03-13', '2027-03-15')).toBe(2);
  });

  it('formats days and stamps in boat time, with the year only outside this one', () => {
    expect(formatDay('2026-12-20T17:00:00Z', TZ, NOW)).toBe('20 Dec');
    expect(formatDay('2027-01-31T17:00:00Z', TZ, NOW)).toBe('31 Jan 2027');
    expect(formatDay(null, TZ, NOW)).toBe('—');
    expect(formatStamp('2026-12-07T22:40:00Z', TZ)).toBe('7 Dec 2026, 17:40');
  });

  it('says how long ago something happened', () => {
    expect(agoText('2026-12-08T13:15:00Z', TZ, NOW)).toBe('today 08:15');
    expect(agoText('2026-12-07T22:40:00Z', TZ, NOW)).toBe('yesterday');
    expect(agoText('2026-12-05T15:00:00Z', TZ, NOW)).toBe('3 days ago');
  });

  it('gives today on the boat', () => {
    expect(todayOnBoat(new Date('2026-12-09T03:00:00Z'), TZ)).toBe(
      '2026-12-08',
    );
  });

  it('stores a picked date as noon boat time, so it reads back as the same day', () => {
    expect(fromDateInput('2026-12-15', TZ)).toBe('2026-12-15T17:00:00.000Z');
    // Summer time: UTC-4.
    expect(fromDateInput('2027-07-04', TZ)).toBe('2027-07-04T16:00:00.000Z');
    expect(toDateInput(fromDateInput('2027-03-14', TZ), TZ)).toBe('2027-03-14');
    expect(fromDateInput('', TZ)).toBeNull();
    expect(fromDateInput('15/12/2026', TZ)).toBeNull();
    expect(toDateInput(null, TZ)).toBe('');
  });

  it('keeps the day when the boat moves a few zones', () => {
    const stored = fromDateInput('2026-12-15', TZ) ?? '';
    expect(boatDay(stored, 'America/Los_Angeles')).toBe('2026-12-15');
    expect(boatDay(stored, 'Atlantic/Azores')).toBe('2026-12-15');
  });
});
