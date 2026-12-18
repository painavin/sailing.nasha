/*
 * Module Name
 *
 *      delay-clock.ts
 *
 * Abstract
 *
 *      The public delay as a clock time (docs/guides/settings-reference.md owns
 *      the range): whole minutes, shown and typed as hh:mm. Plain functions, so
 *      the parse, the format and the slider's step are tested without a
 *      browser.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export const DELAY_MAX_MINUTES = 72 * 60;

// The slider moves in 5 minute steps; the field takes any whole minute.
export const DELAY_STEP_MINUTES = 5;

export const DELAY_MESSAGE = 'Use a time from 00:00 to 72:00.';

export const RULES_OFF_NOTICE =
  'Public privacy rules are switched off. Everyone can see every passage, including the one in progress. Privacy zones and the hold-back are ignored.';

const CLOCK = /^(\d{1,2}):([0-5]\d)$/;

export function formatClock(minutes: number): string {
  const whole = Math.max(0, Math.round(minutes));
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${pad(Math.floor(whole / 60))}:${pad(whole % 60)}`;
}

// null for anything that is not hh:mm from 00:00 to 72:00 (minutes always two
// numerals, so "1:5" is not read as 1:50 or 1:05).
export function parseClock(text: string): number | null {
  const match = CLOCK.exec(text.trim());
  if (match === null) {
    return null;
  }
  const minutes = Number(match[1]) * 60 + Number(match[2]);
  return minutes <= DELAY_MAX_MINUTES ? minutes : null;
}

// "24 hours 0 minutes": what a screen reader says for the slider and what the
// readout shows.
export function spokenClock(minutes: number): string {
  const whole = Math.max(0, Math.round(minutes));
  const hours = Math.floor(whole / 60);
  const rest = whole % 60;
  return `${String(hours)} ${hours === 1 ? 'hour' : 'hours'} ${String(rest)} ${rest === 1 ? 'minute' : 'minutes'}`;
}

// The slider position for a field's text: the nearest step, and the Off end for
// text that is not a time.
export function sliderOf(text: string): number {
  const minutes = parseClock(text);
  if (minutes === null) {
    return 0;
  }
  return Math.min(
    DELAY_MAX_MINUTES,
    Math.round(minutes / DELAY_STEP_MINUTES) * DELAY_STEP_MINUTES,
  );
}
