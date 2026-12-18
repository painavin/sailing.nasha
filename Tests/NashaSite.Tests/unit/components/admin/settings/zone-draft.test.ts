/*
 * Module Name
 *
 *      zone-draft.test.ts
 *
 * Abstract
 *
 *      Tests: a new zone and an edited one; a click on the map.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  centreOf,
  draftOf,
  EMPTY_DRAFT,
  pickedDraft,
  problemOf,
  radiusText,
  radiusToSlider,
  shapeOf,
  SLIDER_MAX,
  sliderToRadius,
  wrapLongitude,
  zoneOf,
} from '@site/components/admin/settings/zone-draft';

// Made-up positions in open ocean, never a real place.
const SAMPLE = { name: 'Test zone', lat: 10, lon: 20, radiusNm: 25 };

describe('a new zone and an edited one', () => {
  it('starts empty with the default radius of 25 nm', () => {
    expect(EMPTY_DRAFT).toEqual({ name: '', lat: '', lon: '', radius: '25' });
    expect(shapeOf(EMPTY_DRAFT)).toBeNull();
    expect(centreOf(EMPTY_DRAFT)).toBeNull();
  });

  it('prefills from the zone and gives the same zone back', () => {
    const draft = draftOf(SAMPLE);
    expect(draft).toEqual({
      name: 'Test zone',
      lat: '10',
      lon: '20',
      radius: '25',
    });
    expect(zoneOf(draft)).toEqual(SAMPLE);
    expect(shapeOf(draft)).toEqual({ lon: 20, lat: 10, radiusNm: 25 });
  });
});

describe('a click on the map', () => {
  it('fills latitude and longitude, rounded to 4 decimals, and keeps name and radius', () => {
    const picked = pickedDraft(
      { ...EMPTY_DRAFT, name: 'Test zone' },
      20.123456,
      10.987654,
    );
    expect(picked).toEqual({
      name: 'Test zone',
      lat: '10.9877',
      lon: '20.1235',
      radius: '25',
    });
  });

  it('moves the marker by clicking again', () => {
    const first = pickedDraft(EMPTY_DRAFT, 20, 10);
    const second = pickedDraft(first, 21.5, 11.5);
    expect(centreOf(second)).toEqual({ lon: 21.5, lat: 11.5 });
  });

  it('wraps a click on a repeated copy of the world into -180 to 180', () => {
    expect(pickedDraft(EMPTY_DRAFT, 190, 0).lon).toBe('-170');
    expect(pickedDraft(EMPTY_DRAFT, -190, 0).lon).toBe('170');
    expect(wrapLongitude(180)).toBe(-180);
    expect(wrapLongitude(0)).toBe(0);
  });
});

describe('typing in the fields', () => {
  it('moves the marker only when both are usable numbers in range', () => {
    expect(centreOf({ ...EMPTY_DRAFT, lat: '10', lon: '20' })).toEqual({
      lon: 20,
      lat: 10,
    });
    expect(centreOf({ ...EMPTY_DRAFT, lat: '10', lon: '' })).toBeNull();
    expect(centreOf({ ...EMPTY_DRAFT, lat: '-', lon: '20' })).toBeNull();
    expect(centreOf({ ...EMPTY_DRAFT, lat: '91', lon: '20' })).toBeNull();
    expect(centreOf({ ...EMPTY_DRAFT, lat: '10', lon: '-181' })).toBeNull();
  });

  it('accepts the values right on the limits', () => {
    expect(centreOf({ ...EMPTY_DRAFT, lat: '90', lon: '180' })).not.toBeNull();
    expect(
      centreOf({ ...EMPTY_DRAFT, lat: '-90', lon: '-180' }),
    ).not.toBeNull();
  });

  it('draws a circle only for a radius in range', () => {
    const at = (radius: string) =>
      shapeOf({ ...EMPTY_DRAFT, lat: '10', lon: '20', radius });
    expect(at('0.1')).not.toBeNull();
    expect(at('500')).not.toBeNull();
    expect(at('0.09')).toBeNull();
    expect(at('500.1')).toBeNull();
    expect(at('')).toBeNull();
  });
});

describe('the radius slider', () => {
  it('spans 0.1 to 500 nm and puts the default of 25 nm inside the track', () => {
    expect(sliderToRadius(0)).toBe(0.1);
    expect(sliderToRadius(SLIDER_MAX)).toBe(500);
    expect(sliderToRadius(-5)).toBe(0.1);
    expect(sliderToRadius(SLIDER_MAX + 5)).toBe(500);
    const position = radiusToSlider('25');
    expect(position).toBeGreaterThan(0);
    expect(position).toBeLessThan(SLIDER_MAX);
    expect(Math.abs(sliderToRadius(position) - 25)).toBeLessThan(2);
  });

  it('changes the radius on every step in either direction, so an arrow key is never swallowed', () => {
    for (let position = 1; position <= SLIDER_MAX; position++) {
      expect(sliderToRadius(position)).toBeGreaterThan(
        sliderToRadius(position - 1),
      );
    }
  });

  it('stays within one step of itself when the radius field is read back', () => {
    for (let position = 0; position <= SLIDER_MAX; position++) {
      const back = radiusToSlider(String(sliderToRadius(position)));
      expect(Math.abs(back - position)).toBeLessThanOrEqual(1);
    }
  });

  it('parks at the ends for text that is not a radius', () => {
    expect(radiusToSlider('')).toBe(0);
    expect(radiusToSlider('abc')).toBe(0);
    expect(radiusToSlider('0.1')).toBe(0);
    expect(radiusToSlider('9999')).toBe(SLIDER_MAX);
  });

  it('says the unit in words', () => {
    expect(radiusText(25)).toBe('25 nautical miles');
    expect(radiusText(1)).toBe('1 nautical mile');
  });
});

describe('validation', () => {
  const full = draftOf(SAMPLE);

  it('passes a good zone', () => {
    expect(problemOf(full, [])).toBeNull();
  });

  it('asks for a name, then checks the others for a duplicate (ignoring case)', () => {
    expect(problemOf({ ...full, name: '  ' }, [])).toBe(
      'Give the zone a name of 1 to 60 characters.',
    );
    expect(problemOf({ ...full, name: 'TEST ZONE' }, [SAMPLE])).toBe(
      'Another zone already has that name.',
    );
  });

  it('names the range of latitude, longitude and radius', () => {
    expect(problemOf({ ...full, lat: '' }, [])).toBe(
      'Latitude must be a number from -90 to 90.',
    );
    expect(problemOf({ ...full, lon: '180.5' }, [])).toBe(
      'Longitude must be a number from -180 to 180.',
    );
    expect(problemOf({ ...full, radius: '0.05' }, [])).toBe(
      'The radius must be from 0.1 to 500 nautical miles.',
    );
    expect(problemOf({ ...full, radius: '500' }, [])).toBeNull();
  });
});
