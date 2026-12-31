/*
 * Module Name
 *
 *      ReadingsDialogs.test.tsx
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      Tests: the Add reading dialog adapts to the kind of series (a value
 *      with its unit, or a start and a length for an event) and shows the Last
 *      line; the Add a meter dialog offers the kinds, categories and audiences;
 *      who gets the correction icon.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { AddReadingDialog } from '@site/components/readings/AddReadingDialog';
import { canCorrect } from '@site/components/readings/ReadingsCard';
import { SeriesDialog } from '@site/components/readings/SeriesDialog';
import {
  NO_ROLES,
  type CallerRoles,
} from '@site/components/readings/readings-api';
import type { SeriesRow } from '@site/components/readings/readings-model';

const NOW = Date.parse('2026-12-21T12:00:00Z');

const COUNTER: SeriesRow = {
  id: 'm-aaaaaaaa',
  name: 'Port engine hours',
  kind: 'Counter',
  unit: 'h',
  category: 'Engines',
  value: 412,
  at: '2026-12-09T12:00:00Z',
  source: 'Manual',
  audience: 'Crew',
};

const EVENT: SeriesRow = {
  ...COUNTER,
  id: 'm-bbbbbbbb',
  name: 'Bilge pump runs',
  kind: 'Event',
  unit: 's',
  category: 'Other',
  value: 40,
  at: '2026-12-21T11:00:00Z',
  source: 'Push',
  runsLast24Hours: 2,
};

function add(series: SeriesRow[], initialId?: string): string {
  return renderToStaticMarkup(
    <AddReadingDialog
      series={series}
      {...(initialId === undefined ? {} : { initialId })}
      timeZone="America/New_York"
      now={() => NOW}
      onClose={() => undefined}
      onSaved={() => undefined}
    />,
  );
}

const roles = (found: Partial<CallerRoles>): CallerRoles => ({
  ...NO_ROLES,
  ...found,
});

describe('Add reading dialog', () => {
  it('labels the value with the unit, shows the Last line and the boat time', () => {
    const html = add([COUNTER]);

    expect(html).toContain('Add a reading');
    expect(html).toContain('Reading (h)');
    expect(html).toContain('Last: 412 h, manual, 12 days ago');
    expect(html).toContain('When (boat time)');
    expect(html).toContain('inputMode="decimal"');
    expect(html).toContain('datetime-local');
    expect(html).toContain('2026-12-21T07:00');
    expect(html).toContain('>Save<');
    expect(html).toContain('>Cancel<');
  });

  it('preselects the series it was opened from', () => {
    const html = add([COUNTER, EVENT], 'm-bbbbbbbb');

    expect(html).toMatch(/<option[^>]*value="m-bbbbbbbb"[^>]*selected/);
    expect(html).toContain('Length (seconds)');
    expect(html).toContain('Started (boat time)');
    expect(html).toContain('Last run: 40 s');
  });

  it('offers only the series its filter accepts', () => {
    const html = renderToStaticMarkup(
      <AddReadingDialog
        series={[COUNTER, EVENT]}
        filter={(row) => row.kind === 'Counter'}
        timeZone="America/New_York"
        now={() => NOW}
        onClose={() => undefined}
        onSaved={() => undefined}
      />,
    );

    expect(html).toContain(COUNTER.name);
    expect(html).not.toContain(EVENT.name);
  });

  it('offers Add a meter only when the Owner passes it in', () => {
    expect(add([COUNTER])).not.toContain('Add a meter');
    expect(
      renderToStaticMarkup(
        <AddReadingDialog
          series={[COUNTER]}
          timeZone="America/New_York"
          now={() => NOW}
          onAddMeter={() => undefined}
          onClose={() => undefined}
          onSaved={() => undefined}
        />,
      ),
    ).toContain('Add a meter');
  });

  it('is a modal dialog that names itself and has a close button', () => {
    const html = add([COUNTER]);

    expect(html).toContain('<dialog');
    expect(html).toContain('aria-labelledby');
    expect(html).toContain('aria-label="Close add a reading"');
  });
});

describe('Add a meter dialog', () => {
  const html = renderToStaticMarkup(
    <SeriesDialog
      seenPaths={['environment.wind.speedTrue']}
      onClose={() => undefined}
      onSaved={() => undefined}
    />,
  );

  it('offers the three kinds, six categories and five audiences', () => {
    expect(html).toContain('Add a meter');
    for (const kind of ['Counter', 'Gauge', 'Event']) {
      expect(html).toContain(`>${kind}:`);
    }
    for (const category of [
      'Engines',
      'Power',
      'Water',
      'Fuel',
      'Refrigeration',
      'Other',
    ]) {
      expect(html).toContain(`>${category}<`);
    }
    for (const audience of ['Public', 'Crew', 'Lookout', 'Editor', 'Owner']) {
      expect(html).toContain(`>${audience}: `);
    }
  });

  it('starts as Crew and Other, with the kind free to choose', () => {
    expect(html).toMatch(/<option[^>]*value="Crew"[^>]*selected/);
    expect(html).toMatch(/<option[^>]*value="Other"[^>]*selected/);
    expect(html).not.toMatch(/<select[^>]*id="[^"]*-kind"[^>]*\sdisabled=""/);
  });

  it('keeps the kind of a meter being edited and fills its values', () => {
    const editing = renderToStaticMarkup(
      <SeriesDialog
        editing={{ ...COUNTER, audience: 'Owner' }}
        seenPaths={[]}
        onClose={() => undefined}
        onSaved={() => undefined}
      />,
    );

    expect(editing).toContain('Edit the meter');
    expect(editing).toMatch(/<select[^>]*id="[^"]*-kind"[^>]*\sdisabled=""/);
    expect(editing).toContain('value="Port engine hours"');
    expect(editing).toMatch(/<option[^>]*value="Owner"[^>]*selected/);
    expect(editing).toMatch(/<option[^>]*value="Engines"[^>]*selected/);
  });
});

describe('the correction icon', () => {
  it('is for an Editor on a manual reading and the Owner on any', () => {
    const manual = COUNTER;
    const boat = { ...COUNTER, source: 'Push' as const };

    expect(canCorrect(manual, roles({ editor: true }))).toBe(true);
    expect(canCorrect(boat, roles({ editor: true }))).toBe(false);
    expect(canCorrect(boat, roles({ editor: true, owner: true }))).toBe(true);
    expect(canCorrect(manual, roles({ crew: true }))).toBe(false);
    expect(canCorrect(manual, NO_ROLES)).toBe(false);
    expect(canCorrect({ ...manual, value: null }, roles({ owner: true }))).toBe(
      false,
    );
  });
});
