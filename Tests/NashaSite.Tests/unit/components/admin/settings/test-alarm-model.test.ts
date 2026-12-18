/*
 * Module Name
 *
 *      test-alarm-model.test.ts
 *
 * Abstract
 *
 *      Tests: personLine; times.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import type { ApiFailure } from '@site/components/logbook/data/logbook-api';
import {
  sampleAdaAcknowledged,
  sampleBenExpired,
  sampleBenRung,
  sampleFinishedTestAlarm,
  sampleRunningTestAlarm,
} from './fixtures';
import {
  clearedLine,
  emailOnlyLine,
  failureNotice,
  formatBoatClock,
  formatBoatTime,
  outcomeTone,
  personLine,
} from '@site/components/admin/settings/test-alarm-model';

const failure = (status: number, detail: string | null): ApiFailure => ({
  ok: false,
  kind: 'failed',
  status,
  problem: detail === null ? null : { title: null, detail, errors: {} },
});

describe('personLine', () => {
  it('says when someone acknowledged, in the boat time zone', () => {
    const line = personLine(sampleAdaAcknowledged, 'America/New_York');
    expect(line.tone).toBe('good');
    expect(line.text).toMatch(/^acknowledged at 12:00/);
  });

  it('says who has not acknowledged yet, and who never did', () => {
    expect(personLine(sampleBenRung, 'UTC')).toMatchObject({
      text: 'rung, not acknowledged yet',
      tone: 'waiting',
    });
    expect(personLine(sampleBenExpired, 'UTC')).toMatchObject({
      text: 'did not acknowledge',
      tone: 'bad',
    });
  });

  it("carries the server's text for a person who could not be rung", () => {
    const line = personLine(
      {
        label: 'Cy',
        state: 'failed',
        sentAt: null,
        acknowledgedAt: null,
        failure: 'Pushover is not working (HTTP 503).',
      },
      'UTC',
    );
    expect(line).toMatchObject({
      tone: 'bad',
      text: 'could not be rung: Pushover is not working (HTTP 503).',
    });
  });
});

describe('times', () => {
  it('shows a time in the boat zone and falls back to UTC, saying so, for an unknown zone', () => {
    expect(
      formatBoatClock('2026-12-11T17:00:00+00:00', 'America/New_York'),
    ).toMatch(/12:00/);
    expect(formatBoatClock('2026-12-11T17:00:00+00:00', 'Not/AZone')).toMatch(
      /UTC$/,
    );
    expect(formatBoatTime('2026-12-11T17:00:00+00:00', 'Not/AZone')).toMatch(
      /UTC$/,
    );
  });
});

describe('failureNotice', () => {
  it("shows the server's own words for a refusal", () => {
    expect(
      failureNotice(
        failure(409, 'A test alarm is already running. Wait for it to finish.'),
      ),
    ).toEqual({
      tone: 'neutral',
      text: 'A test alarm is already running. Wait for it to finish.',
    });
    expect(
      failureNotice(
        failure(
          429,
          'The last test alarm only just finished. Wait 90 more seconds before sending another.',
        ),
      ).text,
    ).toContain('Wait 90 more seconds');
    expect(
      failureNotice(
        failure(
          400,
          'Nobody on the alert list has a working Pushover subscription, so no test alarm was sent.',
        ),
      ).tone,
    ).toBe('bad');
  });

  it('says plainly when signed out, when not the owner, and when nothing answered', () => {
    expect(failureNotice(failure(401, null)).text).toContain('signed out');
    expect(failureNotice(failure(403, null)).text).toContain('Only the owner');
    expect(failureNotice(failure(0, null)).text).toContain(
      'may or may not have been sent',
    );
  });
});

describe('outcomes and cleared subscriptions', () => {
  it('is good only when everyone acknowledged', () => {
    expect(outcomeTone(sampleRunningTestAlarm)).toBe('neutral');
    expect(outcomeTone(sampleFinishedTestAlarm)).toBe('bad');
    expect(
      outcomeTone({ ...sampleFinishedTestAlarm, outcome: 'allAcknowledged' }),
    ).toBe('good');
  });

  it('names whose subscription was removed', () => {
    expect(emailOnlyLine([])).toBeNull();
    expect(emailOnlyLine(['Lars', 'Ola'])).toBe(
      'Lars, Ola: email only, not rung. An email cannot be acknowledged, so it is not part of the result.',
    );
    expect(clearedLine([])).toBeNull();
    expect(clearedLine(['Cy'])).toContain(
      'Cy: the Pushover subscription no longer works',
    );
  });
});
