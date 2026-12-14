import { describe, expect, it } from 'vitest';
import { quickRange, toApiTime } from './range';

const first = '2030-01-01T12:00:00+00:00';
const last = '2030-01-05T09:30:20.500+00:00';

describe('the input range', () => {
  it('prefills the last day, three days or all from the span of the stored GPS fixes', () => {
    expect(quickRange('day', first, last)).toEqual({
      from: '2030-01-04T09:30:21',
      to: '2030-01-05T09:30:21',
    });
    expect(quickRange('threeDays', first, last)).toEqual({
      from: '2030-01-02T09:30:21',
      to: '2030-01-05T09:30:21',
    });
    expect(quickRange('all', first, last)).toEqual({
      from: '2030-01-01T12:00:00',
      to: '2030-01-05T09:30:21',
    });
  });

  it('never starts before the first GPS fix and gives nothing when there are none', () => {
    expect(quickRange('threeDays', '2030-01-05T00:00:00+00:00', last)?.from).toBe(
      '2030-01-05T00:00:00',
    );
    expect(quickRange('day', null, null)).toBeNull();
  });

  it('ends one second after the last GPS fix, so that it is inside the exclusive end', () => {
    expect(quickRange('all', first, '2030-01-05T09:30:20+00:00')?.to).toBe('2030-01-05T09:30:21');
  });

  it('sends date-time input values as UTC', () => {
    expect(toApiTime('2030-01-05T09:30:21')).toBe('2030-01-05T09:30:21Z');
    expect(toApiTime('2030-01-05T09:30')).toBe('2030-01-05T09:30:00Z');
  });
});
