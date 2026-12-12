// The phone's Play ribbon and Passage picker (below lg): what they say, what they are called, and that they offer nothing
// the Passages list does not already show.
import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import type { TrackFeature } from '../map/types';
import { passageItems } from './passage-items';
import { PassagePicker, passageOptions } from './PassagePicker';
import { PlayRibbon } from './PlayRibbon';
import { sampleStay } from './stay-fixtures';
import { SLOT, TITLED_CARD } from './layout';
import type { Player } from './use-player';

function leg(id: string, legIdx: number, startedAt: string): TrackFeature {
  return {
    type: 'Feature',
    id,
    geometry: {
      type: 'LineString',
      coordinates: [
        [-30, 1],
        [-29.9, 1.1],
      ],
    },
    properties: { startedAt, endedAt: startedAt, times: [startedAt, startedAt], legIdx },
  };
}

function player(overrides: Partial<Player> = {}): Player {
  return {
    timeMs: 0,
    playing: false,
    speed: 100,
    setSpeed: () => undefined,
    setTimeMs: () => undefined,
    toggle: () => undefined,
    ...overrides,
  };
}

const ribbonProps = {
  startMs: 0,
  endMs: 8 * 3_600_000,
  formatTime: (ms: number) => `T${ms.toString()}`,
};

describe('the Play ribbon', () => {
  it('has named controls of at least 44 px, shown only below lg', () => {
    const html = renderToStaticMarkup(<PlayRibbon {...ribbonProps} player={player()} />);

    expect(html).toContain('aria-label="Play"');
    expect(html).toContain('aria-label="Voyage time"');
    expect(html).toContain('aria-valuetext="T0"');
    expect(html).toContain('aria-label="Playback speed 100×. Change speed"');
    expect(html).toContain('size-11');
    expect(html).toContain('min-h-11 min-w-11');
    expect(html).toContain('lg:hidden');
    expect(html).toContain('Boat time');
  });

  it('turns the Play button into Pause while it plays', () => {
    const html = renderToStaticMarkup(
      <PlayRibbon {...ribbonProps} player={player({ playing: true })} />,
    );

    expect(html).toContain('aria-label="Pause playback"');
  });

  it('writes the time with the function it is given, as the Play card does', () => {
    const html = renderToStaticMarkup(
      <PlayRibbon {...ribbonProps} player={player({ timeMs: 3_600_000 })} />,
    );

    expect(html).toContain('T3600000');
  });
});

describe('the Passage picker', () => {
  const items = passageItems(
    [leg('leg-0', 0, '2026-01-01T00:00:00Z'), leg('leg-1', 1, '2026-01-05T00:00:00Z')],
    [sampleStay('stay-0', '2026-01-02T00:00:00Z', { kind: 'Anchor' })],
  );

  it('lists the newest first, with only what the list rows show', () => {
    const options = passageOptions(items, 'leg-1', 'UTC');

    expect(options.map((option) => option.value)).toEqual(['leg-1', 'stay-0', 'leg-0']);
    expect(options.map((option) => option.label)).toEqual([
      'Leg 2 · 5 Jan',
      'Stay at anchor · 2 Jan',
      'Leg 1 · 1 Jan',
    ]);
  });

  it('offers a disabled "Pick a passage" only while none is open', () => {
    const none = passageOptions(items, null, 'UTC');

    expect(none[0]).toEqual({ value: '', label: 'Pick a passage', disabled: true });
    expect(passageOptions(items, 'leg-0', 'UTC').some((option) => option.value === '')).toBe(false);
  });

  it('is a labelled select with a touch target of 44 px, selected on the open passage', () => {
    const html = renderToStaticMarkup(
      <PassagePicker
        label="Past passages"
        items={items}
        selectedId="stay-0"
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );

    expect(html).toContain('Past passages');
    expect(html).toContain('<select');
    expect(html).toContain('min-h-11');
    expect(html).toMatch(/<option value="stay-0" selected="">/);
  });
});

describe('the cards the phone does without', () => {
  it('hides the Passages list and the Play card below lg and leaves them as they were on desktop', () => {
    expect(SLOT.passage).toContain('max-lg:hidden');
    expect(SLOT.play).toContain('max-lg:hidden');
  });

  it('wears the same card as the Stats timelapse, whose pieces it shares', () => {
    expect(TITLED_CARD.box).toBe('rounded-[20px] border border-line bg-surface p-5 sm:p-6');
    expect(TITLED_CARD.header).toContain('justify-between');
  });
});
