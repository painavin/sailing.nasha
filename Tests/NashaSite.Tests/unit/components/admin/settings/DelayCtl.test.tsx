/*
 * Module Name
 *
 *      DelayCtl.test.tsx
 *
 * Abstract
 *
 *      Tests: DelayCtl.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { DelayCtl } from '@site/components/admin/settings/DelayCtl';
import { RULES_OFF_NOTICE } from '@site/components/admin/settings/delay-clock';
import { sampleSetting } from './fixtures';
import type { SettingsModel } from '@site/components/admin/settings/use-settings';

const row = sampleSetting({
  key: 'Nasha:Public:DelayMinutes',
  category: 'public',
  label: 'Public delay after departure',
  type: 'clockduration',
  value: 1440,
  default: 1440,
  min: 0,
  max: 4320,
  unit: 'minutes',
});

const model = {
  status: {},
  save: () => undefined,
  invalid: () => undefined,
  clear: () => undefined,
};

function render(minutes: number, wired = true) {
  return renderToStaticMarkup(
    <DelayCtl
      setting={{ ...row, value: minutes, wired }}
      model={model as unknown as SettingsModel}
    />,
  );
}

describe('DelayCtl', () => {
  it('shows 24:00 in the field and on the slider, with a readout in words', () => {
    const html = render(1440);
    expect(html).toContain('value="24:00"');
    expect(html).toContain('type="range"');
    expect(html).toContain('value="1440"');
    expect(html).toContain('max="4320"');
    expect(html).toContain('24 hours 0 minutes');
    expect(html).toContain('aria-valuetext="24 hours 0 minutes"');
  });

  it('steps the slider by 5 minutes and labels its ends', () => {
    const html = render(1440);
    expect(html).toContain('step="5"');
    expect(html).toContain('min="0"');
    expect(html).toContain('>Off<');
    expect(html).toContain('>72:00<');
  });

  it('keeps the field exact when the minute is not on a step and puts the slider on the nearest step', () => {
    const html = render(752);
    expect(html).toContain('value="12:32"');
    expect(html).toContain('value="750"');
  });

  it('shows the privacy notice at 00:00 and not at 24:00, in a status region either way', () => {
    expect(render(0)).toContain(RULES_OFF_NOTICE);
    expect(render(0)).toContain('value="00:00"');
    expect(render(1440)).not.toContain(RULES_OFF_NOTICE);
    expect(render(1440)).toContain('role="status"');
  });

  it('disables both controls when the row is not editable', () => {
    expect(render(1440, false).match(/disabled=""/g)).toHaveLength(2);
  });
});
