/*
 * Module Name
 *
 *      camera.test.ts
 *
 * Abstract
 *
 *      Tests: the timelapse camera.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  INITIAL_CAMERA,
  onFollowToggle,
  onPlayingChange,
  onUserMove,
  onYearChange,
} from '@site/components/timelapse/camera';

describe('the timelapse camera', () => {
  it('starts in the overview, not following, with nothing asked of the map', () => {
    expect(INITIAL_CAMERA).toEqual({ following: false, fitRequest: 0 });
  });

  it('Play follows the playhead and asks for no zoom out', () => {
    expect(onPlayingChange(INITIAL_CAMERA, false, true)).toEqual({
      following: true,
      fitRequest: 0,
    });
  });

  it('Pause, or the end of the last Leg, stops following and asks for the whole year again', () => {
    const playing = onPlayingChange(INITIAL_CAMERA, false, true);

    expect(onPlayingChange(playing, true, false)).toEqual({
      following: false,
      fitRequest: 1,
    });
  });

  it('changes nothing when the player did not change', () => {
    expect(onPlayingChange(INITIAL_CAMERA, false, false)).toBe(INITIAL_CAMERA);
  });

  it('Follow is a toggle that never moves the overview request', () => {
    const on = onFollowToggle(INITIAL_CAMERA);

    expect(on).toEqual({ following: true, fitRequest: 0 });
    expect(onFollowToggle(on)).toEqual({ following: false, fitRequest: 0 });
  });

  it('a hand move ends Follow and leaves the map where it was put (no zoom out)', () => {
    const following = onFollowToggle(INITIAL_CAMERA);

    expect(onUserMove(following)).toEqual({ following: false, fitRequest: 0 });
    expect(onUserMove(INITIAL_CAMERA)).toBe(INITIAL_CAMERA);
  });

  it('a new year ends Follow and fits the new year', () => {
    const following = onFollowToggle(INITIAL_CAMERA);

    expect(onYearChange(following)).toEqual({
      following: false,
      fitRequest: 1,
    });
  });
});
