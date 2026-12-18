/*
 * Module Name
 *
 *      camera.ts
 *
 * Abstract
 *
 *      What the season timelapse's camera does, as pure steps: Play follows the
 *      playhead at the follow zoom, Pause (or the end of the last Leg) stops
 *      following and zooms out to the whole year, and a hand move of the map
 *      ends Follow.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export interface CameraState {
  following: boolean;
  // Bumped each time the map should fit the whole year's track again.
  fitRequest: number;
}

export const INITIAL_CAMERA: CameraState = { following: false, fitRequest: 0 };

export function onPlayingChange(
  state: CameraState,
  wasPlaying: boolean,
  playing: boolean,
): CameraState {
  if (playing === wasPlaying) {
    return state;
  }
  return playing
    ? { ...state, following: true }
    : { following: false, fitRequest: state.fitRequest + 1 };
}

export function onFollowToggle(state: CameraState): CameraState {
  return { ...state, following: !state.following };
}

// A pan or zoom by hand: Follow ends and the map stays where the visitor put
// it.
export function onUserMove(state: CameraState): CameraState {
  return state.following ? { ...state, following: false } : state;
}

export function onYearChange(state: CameraState): CameraState {
  return { following: false, fitRequest: state.fitRequest + 1 };
}
