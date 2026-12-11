// Which passage is picked. undefined: nothing chosen yet, so the newest opens; null: the visitor put it away, so none is open.
import type { TrackFeature } from '../map/types';

export type Pick = string | null | undefined;

export const PICK_A_PASSAGE = 'Pick a passage to play it.';

export function resolveSelected(legs: readonly TrackFeature[], pick: Pick): TrackFeature | null {
  if (pick === null) {
    return null;
  }
  return legs.find((leg) => leg.id === pick) ?? legs[legs.length - 1] ?? null;
}

// A second click on the open passage puts it away; any other passage opens.
export function pickFromRow(openId: string | null, clickedId: string): Pick {
  return clickedId === openId ? null : clickedId;
}

// The map: a click on a passage opens it, a click on empty map goes back to the newest as before.
export function pickFromMap(id: string | null): Pick {
  return id ?? undefined;
}
