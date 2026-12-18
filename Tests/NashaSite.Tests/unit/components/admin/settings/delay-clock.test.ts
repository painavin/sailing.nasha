/*
 * Module Name
 *
 *      delay-clock.test.ts
 *
 * Abstract
 *
 *      Tests: the public delay as a clock time.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  DELAY_MAX_MINUTES,
  DELAY_STEP_MINUTES,
  formatClock,
  parseClock,
  sliderOf,
  spokenClock,
} from '@site/components/admin/settings/delay-clock';

describe('the public delay as a clock time', () => {
  it.each([
    ['00:00', 0],
    ['00:01', 1],
    ['24:00', 1440],
    ['12:30', 750],
    ['72:00', 4320],
    ['1:05', 65],
    [' 24:00 ', 1440],
  ])('reads %s as %s minutes', (text, minutes) => {
    expect(parseClock(text)).toBe(minutes);
  });

  it.each([
    '72:01',
    '73:00',
    '1:5',
    '24:60',
    'ab',
    '',
    '24',
    '-1:00',
    '1:2:3',
    '24.5',
  ])('refuses %j', (text) => {
    expect(parseClock(text)).toBeNull();
  });

  it('writes two-digit hours and minutes and reads its own output back', () => {
    for (const minutes of [0, 1, 59, 60, 61, 1440, 4319, DELAY_MAX_MINUTES]) {
      expect(parseClock(formatClock(minutes))).toBe(minutes);
    }
    expect(formatClock(0)).toBe('00:00');
    expect(formatClock(1440)).toBe('24:00');
    expect(formatClock(4320)).toBe('72:00');
  });

  it('says the time in words with the right plurals', () => {
    expect(spokenClock(1440)).toBe('24 hours 0 minutes');
    expect(spokenClock(61)).toBe('1 hour 1 minute');
    expect(spokenClock(0)).toBe('0 hours 0 minutes');
  });

  it('moves the slider in 5 minute steps and keeps any minute in the field', () => {
    expect(DELAY_STEP_MINUTES).toBe(5);
    expect(sliderOf('12:30')).toBe(750);
    expect(sliderOf('12:32')).toBe(750);
    expect(sliderOf('12:33')).toBe(755);
    expect(sliderOf('72:00')).toBe(DELAY_MAX_MINUTES);
    expect(sliderOf('00:02')).toBe(0);
  });

  it('parks the slider at Off for text that is not a time', () => {
    expect(sliderOf('ab')).toBe(0);
    expect(sliderOf('72:01')).toBe(0);
    expect(sliderOf('')).toBe(0);
  });
});
