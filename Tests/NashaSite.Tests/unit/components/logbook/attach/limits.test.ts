/*
 * Module Name
 *
 *      limits.test.ts
 *
 * Abstract
 *
 *      Tests: mediaLimitsOf; megabytesText.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  DEFAULT_MEDIA_LIMITS,
  mediaLimitsOf,
  megabytesText,
} from '@site/components/logbook/attach/limits';
import { photoLadder } from '@site/components/logbook/attach/photo';

describe('mediaLimitsOf', () => {
  it('uses the served limits', () => {
    expect(
      mediaLimitsOf({
        media: {
          maxPhotoBytes: 1_500_000,
          maxPdfBytes: 20 * 1024 * 1024,
          photoLongEdgePx: 3000,
        },
      }),
    ).toEqual({
      maxPhotoBytes: 1_500_000,
      maxPdfBytes: 20 * 1024 * 1024,
      photoLongEdgePx: 3000,
    });
  });

  it('uses the settings defaults before the response has arrived, never another number', () => {
    expect(mediaLimitsOf(null)).toEqual(DEFAULT_MEDIA_LIMITS);
    expect(DEFAULT_MEDIA_LIMITS).toEqual({
      maxPhotoBytes: 1_000_000,
      maxPdfBytes: 52_428_800,
      photoLongEdgePx: 2048,
    });
  });

  it('replaces a value that is not a positive number with its default', () => {
    const limits = mediaLimitsOf({
      media: { maxPhotoBytes: 0, maxPdfBytes: Number.NaN, photoLongEdgePx: -5 },
    });
    expect(limits).toEqual(DEFAULT_MEDIA_LIMITS);
  });
});

describe('megabytesText', () => {
  it('writes whole and half megabytes', () => {
    expect(megabytesText(1_000_000, 1_000_000)).toBe('1 MB');
    expect(megabytesText(1_500_000, 1_000_000)).toBe('1.5 MB');
    expect(megabytesText(50 * 1024 * 1024, 1024 * 1024)).toBe('50 MB');
  });
});

describe('photoLadder', () => {
  it('puts the served long edge on top of the lower rungs', () => {
    expect(photoLadder(4096)).toEqual([4096, 2048, 1792, 1536, 1280, 1024]);
    expect(photoLadder(2048)).toEqual([2048, 1792, 1536, 1280, 1024]);
  });

  it('drops every rung at or above the top and stays strictly descending', () => {
    expect(photoLadder(1500)).toEqual([1500, 1280, 1024]);
    expect(photoLadder(1024)).toEqual([1024]);
    for (const top of [1024, 1100, 1536, 1800, 4096]) {
      const ladder = photoLadder(top);
      expect(
        ladder.every(
          (edge, rungIdx) => rungIdx === 0 || edge < (ladder[rungIdx - 1] ?? 0),
        ),
      ).toBe(true);
    }
  });
});
