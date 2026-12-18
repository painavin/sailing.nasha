/*
 * Module Name
 *
 *      passage-items.ts
 *
 * Abstract
 *
 *      The Passages list holds Legs and Stays together, oldest first; both
 *      audiences build it from the same two lists.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { StayPoint, TrackFeature } from '../map/types';

export type PassageItem =
  | { type: 'leg'; id: string; startedAt: string; feature: TrackFeature }
  | { type: 'stay'; id: string; startedAt: string; stay: StayPoint };

// A Leg and a Stay that start together keep the Leg first, so the order is the
// same on every load.
export function passageItems(
  legs: readonly TrackFeature[],
  stays: readonly StayPoint[],
): PassageItem[] {
  const items: PassageItem[] = [
    ...legs.map((feature) => ({
      type: 'leg' as const,
      id: feature.id,
      startedAt: feature.properties.startedAt,
      feature,
    })),
    ...stays.map((stay) => ({
      type: 'stay' as const,
      id: stay.id,
      startedAt: stay.startedAt,
      stay,
    })),
  ];
  return items.sort(
    (first, second) =>
      Date.parse(first.startedAt) - Date.parse(second.startedAt) ||
      (first.type === second.type ? 0 : first.type === 'leg' ? -1 : 1),
  );
}
