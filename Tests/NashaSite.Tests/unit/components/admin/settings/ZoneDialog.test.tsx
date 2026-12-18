/*
 * Module Name
 *
 *      ZoneDialog.test.tsx
 *
 * Abstract
 *
 *      Tests: ZoneDialogView.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import {
  MAP_PARTIAL,
  MAP_UNAVAILABLE,
  ZoneDialogView,
  type ZoneDialogViewProps,
} from '@site/components/admin/settings/ZoneDialog';
import {
  draftOf,
  EMPTY_DRAFT,
} from '@site/components/admin/settings/zone-draft';

const noop = () => undefined;

function render(patch: Partial<ZoneDialogViewProps> = {}) {
  return renderToStaticMarkup(
    <ZoneDialogView
      title="Add privacy zone"
      draft={EMPTY_DRAFT}
      problem={null}
      mapSlot={<div data-testid="fake-map" />}
      mapNote={null}
      onChange={noop}
      onSlide={noop}
      onSubmit={noop}
      onCancel={noop}
      {...patch}
    />,
  );
}

// Made-up position in open ocean.
const SAMPLE = { name: 'Test zone', lat: 10, lon: 20, radiusNm: 25 };

describe('ZoneDialogView', () => {
  it('shows the map slot above name, latitude, longitude, radius, its slider and both buttons', () => {
    const html = render();
    expect(html.indexOf('fake-map')).toBeLessThan(html.indexOf('>Name<'));
    for (const text of [
      '>Name</label>',
      '>Latitude (-90 to 90)</label>',
      '>Longitude (-180 to 180)</label>',
      '>Radius (nautical miles)</label>',
      '>Save zone</button>',
      '>Cancel</button>',
      'aria-label="Radius slider"',
    ]) {
      expect(html).toContain(text);
    }
  });

  it('starts a new zone with the default radius and empty position fields', () => {
    const html = render();
    expect(html).toContain('value="25"');
    expect(html).not.toContain('aria-valuetext="');
  });

  it('prefills an edited zone and names the slider value in words', () => {
    const html = render({ draft: draftOf(SAMPLE) });
    expect(html).toContain('value="Test zone"');
    expect(html).toContain('value="10"');
    expect(html).toContain('value="20"');
    expect(html).toContain('aria-valuetext="25 nautical miles"');
  });

  it('keeps the slider and the radius field on the same value', () => {
    const html = render({ draft: { ...EMPTY_DRAFT, radius: '500' } });
    expect(html).toContain('value="100"');
    expect(html).toContain('value="500"');
  });

  it('says a problem in an alert and a missing map in plain words', () => {
    const html = render({
      problem: 'Latitude must be a number from -90 to 90.',
      mapNote: MAP_UNAVAILABLE,
    });
    expect(html).toContain('role="alert"');
    expect(html).toContain('Latitude must be a number from -90 to 90.');
    expect(html).toContain(
      'The map could not load; enter the position as numbers.',
    );
    expect(MAP_PARTIAL).toContain('enter the position as numbers');
  });
});
