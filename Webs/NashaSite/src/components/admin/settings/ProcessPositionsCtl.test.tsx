import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { sampleLastRun } from './fixtures';
import { ProcessPositionsView, type ProcessViewProps } from './ProcessPositionsCtl';

const noop = () => undefined;

function render(patch: Partial<ProcessViewProps> = {}) {
  return renderToStaticMarkup(
    <ProcessPositionsView
      settingKey="Nasha:Tracking:ProcessNow"
      label="Process positions"
      last={sampleLastRun}
      loadFailed={false}
      phase="idle"
      notice={null}
      onProcess={noop}
      onAskRebuild={noop}
      onRebuild={noop}
      onCancel={noop}
      {...patch}
    />,
  );
}

describe('ProcessPositionsView', () => {
  it('has a Process button and a Rebuild button, both enabled when idle', () => {
    const html = render();
    expect(html).toContain('>Process positions</button>');
    expect(html).toContain('>Rebuild…</button>');
    expect(html).not.toContain('disabled=""');
    expect(html).not.toContain('Rebuild all stored segments');
  });

  it('shows the confirmation panel for a rebuild', () => {
    const html = render({ phase: 'confirm' });
    expect(html).toContain('Rebuild all stored segments with the current settings?');
    expect(html).toContain('>Rebuild</button>');
    expect(html).toContain('>Cancel</button>');
  });

  it("asks a second time, with the server's count, when a rebuild would lose the id of hidden passages", () => {
    const warning =
      '2 hidden passages have no matching leg after this rebuild (no leg starts at the same time). A leg over the same time is hidden in its place; check the passages afterwards and hide again any that you want hidden. Confirm to rebuild anyway.';
    const html = render({ phase: 'confirmHidden', hiddenWarning: warning });
    expect(html).toContain('2 hidden passages have no matching leg');
    expect(html).toContain('hide again any that you want hidden');
    expect(html).toContain('>Rebuild anyway</button>');
    expect(html).toContain('>Cancel</button>');
    expect(html).not.toContain('Rebuild all stored segments');
    // The Rebuild… button waits while either question is open.
    expect(html).toContain('disabled=""');
  });

  it('shows a running state and disables both buttons while it runs', () => {
    const html = render({ phase: 'running' });
    expect(html).toContain('Processing…');
    expect(html).toContain('aria-busy="true"');
    expect(html.match(/disabled=""/g)).toHaveLength(2);
  });

  it('disables the buttons while a run started elsewhere is going', () => {
    const html = render({ last: { ...sampleLastRun, running: true } });
    expect(html.match(/disabled=""/g)).toHaveLength(2);
    expect(html).toContain('A run is going now.');
  });

  it('shows the result in plain words and the status line', () => {
    const html = render({
      notice: { tone: 'good', text: 'Done: 1 leg and 2 stays; stats updated.' },
    });
    expect(html).toContain('Done: 1 leg and 2 stays; stats updated.');
    expect(html).toContain('The next run starts about 5 minutes after new positions arrive.');
  });

  it('says when the last run could not be loaded', () => {
    expect(render({ last: null, loadFailed: true })).toContain('The last run could not be loaded.');
  });
});
