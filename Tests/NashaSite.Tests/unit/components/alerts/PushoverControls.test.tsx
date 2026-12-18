/*
 * Module Name
 *
 *      PushoverControls.test.tsx
 *
 * Abstract
 *
 *      Tests: PushoverControlsView; SubscribedReturnView.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import {
  EXPLANATION,
  PushoverControlsView,
  type PushoverViewProps,
} from '@site/components/alerts/PushoverControls';
import { SubscribedReturnView } from '@site/components/alerts/SubscribedReturn';

function controls(overrides: Partial<PushoverViewProps> = {}): string {
  return renderToStaticMarkup(
    <PushoverControlsView
      idPrefix="t"
      state={{ kind: 'ready', status: { subscribed: false, since: null } }}
      busy={false}
      error={null}
      onBegin={() => undefined}
      {...overrides}
    />,
  );
}

describe('PushoverControlsView', () => {
  it('offers Subscribe to someone who is not subscribed, with the plain explanation', () => {
    const html = controls();
    expect(html).toContain('Not subscribed');
    expect(html).toMatch(/<button[^>]*>Subscribe<\/button>/);
    expect(html).not.toContain('>Unsubscribe<');
    expect(html).toContain(EXPLANATION);
    expect(EXPLANATION).toMatch(/sign in and confirm/);
    expect(EXPLANATION).toMatch(/every phone on your Pushover account/);
    expect(EXPLANATION).toMatch(/leave any time/);
  });

  it('offers Unsubscribe to someone who is, and says since when', () => {
    const html = controls({
      state: {
        kind: 'ready',
        status: { subscribed: true, since: '2026-12-01T12:00:00+00:00' },
      },
    });
    expect(html).toContain('Subscribed since');
    expect(html).toMatch(/<button[^>]*>Unsubscribe<\/button>/);
    expect(html).not.toMatch(/<button[^>]*>Subscribe<\/button>/);
  });

  it('has a polite status line, and no button while it does not know', () => {
    const html = controls({ state: { kind: 'loading' } });
    expect(html).toMatch(/<p id="t-status" role="status" aria-live="polite"/);
    expect(html).not.toContain('<button');
  });

  it('says plainly when the status could not be read', () => {
    expect(controls({ state: { kind: 'failed' } })).toContain(
      'Could not check your subscription',
    );
  });

  it('shows a failure as an alert and disables the button while busy', () => {
    const html = controls({
      busy: true,
      error: 'The Owner must set the Pushover subscription address first.',
    });
    expect(html).toMatch(
      /<p role="alert"[^>]*>The Owner must set the Pushover subscription address first\./,
    );
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Subscribe<\/button>/);
    expect(html).toContain('aria-busy="true"');
  });
});

describe('SubscribedReturnView', () => {
  it('shows the result in a polite status line with a link back to the account', () => {
    const html = renderToStaticMarkup(
      <SubscribedReturnView state="subscribed" />,
    );
    expect(html).toMatch(
      /role="status"[^>]*aria-live="polite"[^>]*>You are subscribed\. Alarms will ring your phone\./,
    );
    expect(html).toMatch(
      /<a [^>]*href="\/account\/"[^>]*>Back to your account<\/a>/,
    );
  });

  it.each([
    ['unsubscribed', 'You are unsubscribed.'],
    ['declined', 'You did not subscribe.'],
    [
      'invalid',
      'That link is no longer valid. Go back to your account and press Subscribe again.',
    ],
  ] as const)('says %s plainly', (state, text) => {
    expect(
      renderToStaticMarkup(<SubscribedReturnView state={state} />),
    ).toContain(text);
  });
});
