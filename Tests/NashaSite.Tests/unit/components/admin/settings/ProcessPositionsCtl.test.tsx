/*
 * Module Name
 *
 *      ProcessPositionsCtl.test.tsx
 *
 * Abstract
 *
 *      Tests: ProcessPositionsView.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { sampleLastRun } from './fixtures';
import {
  ProcessPositionsView,
  type ProcessViewProps,
} from '@site/components/admin/settings/ProcessPositionsCtl';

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
      onAskReprocess={noop}
      onReprocess={noop}
      onCancel={noop}
      {...patch}
    />,
  );
}

describe('ProcessPositionsView', () => {
  it('has a Process button and a Reprocess button, both enabled when idle', () => {
    const html = render();
    expect(html).toContain('>Process positions</button>');
    expect(html).toContain('>Reprocess…</button>');
    expect(html).not.toContain('disabled=""');
    expect(html).not.toContain('Reprocess all stored segments');
  });

  it('shows the confirmation panel for a reprocess', () => {
    const html = render({ phase: 'confirm' });
    expect(html).toContain(
      'Reprocess all stored segments with the current settings?',
    );
    expect(html).toContain('>Reprocess</button>');
    expect(html).toContain('>Cancel</button>');
  });

  it("asks a second time, with the server's count, when a reprocess would lose the id of hidden passages", () => {
    const warning =
      '2 hidden passages have no matching leg after this reprocess (no leg starts at the same time). A leg over the same time is hidden in its place; check the passages afterwards and hide again any that you want hidden. Confirm to reprocess anyway.';
    const html = render({ phase: 'confirmHidden', hiddenWarning: warning });
    expect(html).toContain('2 hidden passages have no matching leg');
    expect(html).toContain('hide again any that you want hidden');
    expect(html).toContain('>Reprocess anyway</button>');
    expect(html).toContain('>Cancel</button>');
    expect(html).not.toContain('Reprocess all stored segments');
    // The Reprocess… button waits while either question is open.
    expect(html).toContain('disabled=""');
  });

  it('disables both buttons only while the press itself is in flight', () => {
    const html = render({ phase: 'sending' });
    expect(html).toContain('Sending the request…');
    expect(html).toContain('aria-busy="true"');
    expect(html.match(/disabled=""/g)).toHaveLength(2);
  });

  it('says it was triggered and holds nothing: no spinner, no busy state, buttons enabled', () => {
    const html = render({
      phase: 'watching',
      notice: {
        tone: 'neutral',
        text: 'Triggered: processing is queued and runs in the background.',
      },
      last: { ...sampleLastRun, requested: true },
    });
    expect(html).toContain(
      'Triggered: processing is queued and runs in the background.',
    );
    expect(html).toContain(
      'A run is queued: it starts when the queue picks it up.',
    );
    expect(html).toContain('aria-busy="false"');
    expect(html).not.toContain('disabled=""');
    expect(html).not.toContain('Sending the request');
  });

  it('shows an aborted reprocess as an error alert in the server words', () => {
    const html = render({
      failure: {
        message:
          'The reprocess failed at step 1 (Passage log). It was not retried. The passages may be incomplete: check them and run Reprocess again.',
        at: '2026-12-10T15:09:00+00:00',
      },
    });
    expect(html).toContain('role="alert"');
    expect(html).toContain(
      'The reprocess failed at step 1 (Passage log). It was not retried.',
    );
    expect(html).not.toContain('Nothing was left half done');
    expect(render()).not.toContain('process-failure');
  });

  it('says a queued reprocess is a reprocess, and that a running one is going', () => {
    expect(
      render({
        last: { ...sampleLastRun, requested: true, reprocessRequested: true },
      }),
    ).toContain('A reprocess is queued');
    const running = render({
      last: { ...sampleLastRun, running: true, reprocessRequested: true },
    });
    expect(running).toContain('A reprocess is going now.');
    expect(running.match(/disabled=""/g)).toHaveLength(2);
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
    expect(html).toContain(
      'The next run starts about 5 minutes after new positions arrive.',
    );
  });

  it('says when the last run could not be loaded', () => {
    expect(render({ last: null, loadFailed: true })).toContain(
      'The last run could not be loaded.',
    );
  });
});
