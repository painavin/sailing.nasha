/*
 * Module Name
 *
 *      controls.test.tsx
 *
 * Abstract
 *
 *      Tests: the number stepper unit; a run-time file choice.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { Control, NoticeLine } from '@site/components/admin/settings/controls';
import { Row } from '@site/components/admin/settings/SettingsApp';
import { sampleSetting } from './fixtures';
import type { SettingView } from '@site/components/admin/settings/model';
import type { SettingsModel } from '@site/components/admin/settings/use-settings';

const model = {
  status: {},
  settings: [],
  save: () => undefined,
  invalid: () => undefined,
  clear: () => undefined,
};

function render(setting: SettingView) {
  return renderToStaticMarkup(
    <Control setting={setting} model={model as unknown as SettingsModel} />,
  );
}

const stepper = sampleSetting({
  key: 'Nasha:Stats:Demo',
  category: 'map',
  label: 'Demo wait',
  type: 'int',
  value: 5,
  default: 5,
  min: 1,
  max: 60,
  unit: 'minutes',
});

describe('the number stepper unit', () => {
  it('puts the unit under the number box, in the same wrapper, after the minus, number and plus', () => {
    const html = render(stepper);
    const wrapper = html.indexOf('data-stepper');
    const minus = html.indexOf('Decrease Demo wait');
    const input = html.indexOf('<input');
    const plus = html.indexOf('Increase Demo wait');
    const unit = html.indexOf('>minutes</span>');
    expect(wrapper).toBeGreaterThanOrEqual(0);
    expect(wrapper).toBeLessThan(minus);
    expect(minus).toBeLessThan(input);
    expect(input).toBeLessThan(plus);
    expect(plus).toBeLessThan(unit);
    expect(html).toContain('inline-flex flex-col items-center');
  });

  it('keeps the minus, number and plus on one line and the unit as its own row', () => {
    const html = render(stepper);
    expect(html).toMatch(
      /<div class="inline-flex items-center gap-1\.5">\s*<button/,
    );
    expect(html).toMatch(
      /<\/button><\/div><span id="[^"]+" class="text-center text-sm text-ink-muted">minutes<\/span>/,
    );
  });

  it('still announces the unit: the number box is described by it', () => {
    const html = render(stepper);
    const unitId =
      /<span id="([^"]+)" class="text-center[^"]*">minutes<\/span>/.exec(
        html,
      )?.[1];
    expect(unitId).toBeTruthy();
    expect(html).toContain(unitId ?? 'missing');
    expect(/aria-describedby="[^"]*"/.exec(html)?.[0]).toContain(
      unitId ?? 'missing',
    );
  });

  it('looks as before when the setting has no unit', () => {
    const html = render({ ...stepper, unit: null });
    expect(html).not.toContain('text-ink-muted">');
    expect(html).not.toContain('minutes');
    expect(html).toContain('Increase Demo wait');
  });
});

const fileChoice = sampleSetting({
  key: 'Nasha:Basemap:TilesFile',
  category: 'map',
  label: 'Basemap file in use',
  type: 'choice',
  value: '',
  default: '',
  choices: ['', 'maptiles-20261209.pmtiles'],
});

describe('a run-time file choice', () => {
  it('is a disabled menu with a plain line when the container has no files', () => {
    const setting = {
      ...fileChoice,
      choices: [''],
      notice: {
        text: 'No map files in the basemap container yet. Copy one in first (runbook: basemap refresh).',
        warning: false,
        locked: true,
      },
    };
    const html = render(setting);
    expect(html).toContain('disabled=""');
    const line = renderToStaticMarkup(<NoticeLine setting={setting} />);
    expect(line).toContain('No map files in the basemap container yet.');
    expect(line).not.toContain('Warning:');
  });

  it('shows a warning with the same words when nothing is chosen, and the menu stays usable', () => {
    const setting = {
      ...fileChoice,
      notice: {
        text: 'No basemap file is chosen.',
        warning: true,
        locked: false,
      },
    };
    expect(render(setting)).not.toContain('disabled=""');
    expect(render(setting)).toContain('Not chosen');
    const line = renderToStaticMarkup(<NoticeLine setting={setting} />);
    expect(line).toContain('No basemap file is chosen.');
    expect(line).toContain('Warning: ');
  });

  it('shows nothing under the row when all is well', () => {
    expect(renderToStaticMarkup(<NoticeLine setting={fileChoice} />)).toBe('');
  });
});

describe('a read-only fact such as the About values', () => {
  const fact = sampleSetting({
    key: 'Nasha:About:Version',
    category: 'about',
    label: 'Version',
    kind: 'fact',
    value: '0.26.1214.1553',
    wired: false,
  });

  it('is right-aligned with tabular numerals and still holds the value as plain text', () => {
    const html = render(fact);
    expect(html).toContain('0.26.1214.1553');
    expect(html).toContain('justify-end');
    expect(html).toContain('text-right');
    expect(html).toContain('tabular-nums');
    expect(html).toContain('flex-wrap');
  });
});

describe('a fact row in the settings list', () => {
  const fact = sampleSetting({
    key: 'Nasha:About:Version',
    category: 'about',
    label: 'Version',
    kind: 'fact',
    value: '0.26.1214.1553',
    wired: false,
  });
  const rowHtml = (setting: SettingView) =>
    renderToStaticMarkup(
      <Row
        setting={setting}
        model={model as unknown as SettingsModel}
        flash={false}
      />,
    );

  it('is one horizontal row at every width: the label block first and flexible, the value last on the right', () => {
    const html = rowHtml(fact);
    expect(html).toContain('flex-row items-start justify-between');
    expect(html).not.toContain('flex-col');
    expect(html.indexOf('>Version<')).toBeLessThan(
      html.indexOf('0.26.1214.1553'),
    );
    expect(html).toContain('min-w-0 flex-1');
    expect(html).toMatch(/max-w-\[60%\] min-w-0 pt-0\.5 text-right/);
  });

  it('leaves an editable row and a stacked list exactly as they are', () => {
    const editable = rowHtml(stepper);
    expect(editable).toContain('flex-col');
    expect(editable).not.toContain('max-w-[60%]');
    const list = rowHtml({
      ...fact,
      key: 'Nasha:People:RoleList',
      type: 'list',
    });
    expect(list).toContain('flex flex-col gap-3');
    expect(list).not.toContain('max-w-[60%]');
  });
});
