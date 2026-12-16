/*
 * Module Name
 *
 *      use-touch.test.ts
 *
 * Abstract
 *
 *      Tests: isTouchDevice.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { isTouchDevice } from '@site/components/logbook/attach/use-touch';

function source(coarse: boolean): Pick<Window, 'matchMedia'> {
  return {
    matchMedia: (query: string) =>
      ({ matches: coarse && query === '(pointer: coarse)' }) as MediaQueryList,
  };
}

describe('isTouchDevice', () => {
  it('is true for a coarse pointer', () => {
    expect(isTouchDevice(source(true))).toBe(true);
  });
  it('is false for a fine pointer', () => {
    expect(isTouchDevice(source(false))).toBe(false);
  });
});
