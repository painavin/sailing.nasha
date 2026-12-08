import { describe, expect, it } from 'vitest';
import { trackToSvgPath } from './track-svg';

const box = { width: 320, height: 200, padding: 16 };

function coordinates(path: string): [number, number][] {
  return [...path.matchAll(/[ML](-?[\d.]+) (-?[\d.]+)/g)].map((match) => [
    Number(match[1]),
    Number(match[2]),
  ]);
}

describe('trackToSvgPath', () => {
  it('is empty for no points', () => {
    expect(trackToSvgPath([], box)).toBe('');
  });

  it('starts with a move and continues with lines', () => {
    const path = trackToSvgPath(
      [
        { lat: 0, lon: 0 },
        { lat: 1, lon: 1 },
        { lat: 0, lon: 2 },
      ],
      box,
    );

    expect(path).toMatch(/^M[\d.]+ [\d.]+ L[\d.]+ [\d.]+ L[\d.]+ [\d.]+$/);
  });

  it('keeps every point inside the padded view box, north at the top', () => {
    const path = trackToSvgPath(
      [
        { lat: -30, lon: 80 },
        { lat: -28, lon: 84 },
        { lat: -33, lon: 88 },
      ],
      box,
    );
    const points = coordinates(path);

    for (const [x, y] of points) {
      expect(x).toBeGreaterThanOrEqual(box.padding);
      expect(x).toBeLessThanOrEqual(box.width - box.padding);
      expect(y).toBeGreaterThanOrEqual(box.padding);
      expect(y).toBeLessThanOrEqual(box.height - box.padding);
    }
    expect(points[1]?.[1]).toBeLessThan(points[2]?.[1] ?? 0);
  });

  it('copes with a single point', () => {
    expect(trackToSvgPath([{ lat: 10, lon: 10 }], box)).toMatch(/^M[\d.]+ [\d.]+$/);
  });
});
