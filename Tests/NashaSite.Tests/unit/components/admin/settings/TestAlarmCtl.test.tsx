/*
 * Module Name
 *
 *      TestAlarmCtl.test.tsx
 *
 * Abstract
 *
 *      Tests: TestAlarmCardView.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import {
  sampleFinishedTestAlarm,
  sampleFinishedWithEmailOnly,
  sampleFinishedWithNotRung,
  sampleTestAlarmIdle,
  sampleTestAlarmRunning,
  sampleTestAlarmWithHistory,
} from './fixtures';
import {
  TestAlarmCardView,
  type TestAlarmViewProps,
} from '@site/components/admin/settings/TestAlarmCtl';

const noop = () => undefined;

function render(patch: Partial<TestAlarmViewProps> = {}) {
  return renderToStaticMarkup(
    <TestAlarmCardView
      settingKey="Nasha:Alerts:SendTest"
      label="Send test alarm now"
      response={sampleTestAlarmIdle}
      loadFailed={false}
      phase="idle"
      notice={null}
      timeZone="America/New_York"
      onAsk={noop}
      onSend={noop}
      onCancel={noop}
      {...patch}
    />,
  );
}

describe('TestAlarmCardView', () => {
  it('has one enabled button and says no test has been sent yet', () => {
    const html = render();
    expect(html).toContain('>Send test alarm now</button>');
    expect(html).not.toContain('disabled=""');
    expect(html).toContain('No test alarm has been sent yet.');
  });

  it('asks first, saying plainly that it rings the phones of everyone on the list', () => {
    const html = render({ phase: 'confirm' });
    expect(html).toContain('ring the phones of everyone on the alert list');
    expect(html).toContain('>Ring the phones</button>');
    expect(html).toContain('>Cancel</button>');
  });

  it('shows who has acknowledged and who has not while a test runs, and disables the button', () => {
    const html = render({ response: sampleTestAlarmRunning });
    expect(html).toContain('Running now');
    expect(html).toContain('Waiting for acknowledgements: 1 of 2 so far.');
    expect(html).toContain('acknowledged at 12:00');
    expect(html).toContain('rung, not acknowledged yet');
    expect(html).toContain('disabled=""');
    expect(html).toContain('aria-busy="true"');
  });

  it('lists the last results with the outcome in words', () => {
    const html = render({ response: sampleTestAlarmWithHistory });
    expect(html).toContain('Last results');
    expect(html).toContain('1 of 2 acknowledged. No acknowledgement from Ben.');
    expect(html).toContain('did not acknowledge');
  });

  it('names an email-only person without counting them, and never prints an address', () => {
    const html = render({
      response: {
        current: sampleFinishedWithEmailOnly,
        previous: [],
        cooldownSeconds: 120,
      },
    });
    expect(html).toContain(
      'Everyone acknowledged the test alarm. Email only, not rung: Lars.',
    );
    expect(html).toContain('Lars: email only, not rung.');
    expect(html).not.toMatch(/@/);
  });

  it('names a listed person who was not rung, with the reason, and never an id', () => {
    const html = render({
      response: {
        current: sampleFinishedWithNotRung,
        previous: [],
        cooldownSeconds: 120,
      },
    });
    expect(html).toContain('Not rung: Lars.');
    expect(html).toContain('could not be rung: No longer on the team.');
    expect(html).not.toMatch(/@|[0-9a-f]{8}-[0-9a-f]{4}/i);
  });

  it("shows the server's error text plainly, and a load failure", () => {
    const html = render({
      response: null,
      loadFailed: true,
      notice: {
        tone: 'bad',
        text: 'Nobody on the alert list has a working Pushover subscription, so no test alarm was sent.',
      },
    });
    expect(html).toContain(
      'Nobody on the alert list has a working Pushover subscription',
    );
    expect(html).toContain('The test alarm status could not be loaded.');
  });

  it('says whose subscription was removed, and shows an email that failed and a receipt that could not be read', () => {
    const html = render({
      response: {
        current: {
          ...sampleFinishedTestAlarm,
          clearedKeys: ['Cy'],
          emails: [
            {
              label: 'Ada',
              sent: false,
              failure: 'The alarm email is not set up.',
            },
          ],
          problems: [
            "Pushover's receipt could not be read, so an acknowledgement may be missing here.",
          ],
        },
        previous: [],
        cooldownSeconds: 120,
      },
    });
    expect(html).toContain(
      'Cy: the Pushover subscription no longer works and was removed',
    );
    expect(html).toContain('The information email to Ada could not be sent');
    expect(html).toContain('The alarm email is not set up.');
    expect(html).toContain('receipt could not be read');
  });

  it('never prints a key, an email address or an acknowledged_by', () => {
    const html = render({ response: sampleTestAlarmRunning });
    expect(html).not.toMatch(/@|acknowledged_by|pushoverKey/i);
  });
});
