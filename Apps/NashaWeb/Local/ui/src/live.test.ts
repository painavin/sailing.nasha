import { describe, expect, it } from 'vitest';
import { liveKindOf } from './live';
import type { Segment } from './types';

const segment = (
  kind: 'Leg' | 'Stay',
  firstIdx: number,
  lastIdx: number,
  movingSeconds = 0,
): Segment => ({
  id: `${kind}${String(firstIdx)}`,
  kind,
  start: '',
  end: '',
  firstIdx,
  lastIdx,
  gpsFixes: lastIdx - firstIdx + 1,
  distanceM: 0,
  movingSeconds,
  stoppedSeconds: 0,
  open: true,
  centre: null,
  radiusM: null,
});

describe('what the live run is, as a person reads it', () => {
  it('is loading while the live run is, and Unknown with no open segment', () => {
    expect(liveKindOf(undefined, [], 600)).toBeUndefined();
    expect(liveKindOf(null, [], 600)).toBe('Unknown');
  });

  it('is Unknown while the open segment is still the one the final run has closed', () => {
    expect(liveKindOf(segment('Stay', 0, 252), [segment('Stay', 0, 252)], 600)).toBe('Unknown');
  });

  it('is Unknown for an open Leg with less than the moving time confirmed, and a Leg after', () => {
    const closed = [segment('Stay', 0, 252)];

    expect(liveKindOf(segment('Leg', 253, 255, 0), closed, 600)).toBe('Unknown');
    expect(liveKindOf(segment('Leg', 253, 256, 600), closed, 600)).toBe('Leg');
  });

  it('is a Stay once the open Stay is a new one, and never anything but Leg, Stay or Unknown', () => {
    const closed = [segment('Leg', 0, 10)];

    expect(liveKindOf(segment('Stay', 11, 40), closed, 600)).toBe('Stay');
  });
});
