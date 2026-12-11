import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { sampleSetting, sampleTimeZones } from './fixtures';
import { TimeZoneSelect } from './TimeZoneCtl';
import { buildZoneGroups } from './time-zones';

const winter = new Date('2026-01-15T12:00:00Z');

const row = sampleSetting({
  key: 'Nasha:Tracking:Segments:BoatTimeZone',
  category: 'map',
  label: 'Time zone for nights',
  type: 'choice',
  value: 'America/New_York',
  choiceList: 'time-zones',
});

function render(value: string, groups = buildZoneGroups(sampleTimeZones, winter), editable = true) {
  return renderToStaticMarkup(
    <TimeZoneSelect
      setting={{ ...row, value, wired: editable }}
      groups={groups}
      failed={false}
      onPick={() => undefined}
    />,
  );
}

describe('TimeZoneSelect', () => {
  it('is one labelled menu whose option values are the ids and whose text is the readable label', () => {
    const html = render('America/New_York');
    expect(html).toContain('aria-labelledby="Nasha-Tracking-Segments-BoatTimeZone-label"');
    expect(html).toContain('<optgroup label="America">');
    expect(html).toContain('<optgroup label="Asia">');
    expect(html).toContain(
      '<option value="Asia/Kathmandu">(UTC+05:45) Kathmandu (Asia/Kathmandu)</option>',
    );
    expect(html).toContain('(UTC-05:00) New York (America/New_York)');
    expect(html.match(/<option /g)).toHaveLength(sampleTimeZones.length);
  });

  it('selects the stored id', () => {
    const html = render('Asia/Kolkata');
    expect(html).toMatch(/<option value="Asia\/Kolkata" selected="">/);
  });

  it('keeps a stored id that is not in the list as the first choice instead of dropping it', () => {
    const html = render('US/Eastern');
    expect(html).toContain('<option value="US/Eastern" selected="">US/Eastern</option>');
  });

  it('is disabled with only the stored id until the list arrives', () => {
    const html = renderToStaticMarkup(
      <TimeZoneSelect setting={row} groups={null} failed={false} onPick={() => undefined} />,
    );
    expect(html).toContain('disabled=""');
    expect(html).toContain('aria-busy="true"');
    expect(html.match(/<option /g)).toHaveLength(1);
  });

  it('says in plain words when the list did not load', () => {
    const html = renderToStaticMarkup(
      <TimeZoneSelect setting={row} groups={null} failed onPick={() => undefined} />,
    );
    expect(html).toContain('The list of time zones did not load.');
  });

  it('is disabled when the row cannot be edited', () => {
    expect(render('America/New_York', undefined, false)).toContain('disabled=""');
  });
});
