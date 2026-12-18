/*
 * Module Name
 *
 *      mobile.test.tsx
 *
 * Abstract
 *
 *      The phone's Play ribbon and Passage picker (below lg): what they say,
 *      what they are called, and that the picker offers nothing the Passages
 *      list does not already show.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import type { TrackFeature } from '@site/components/map/types';
import { passageItems } from '@site/components/where/passage-items';
import {
  chosenValue,
  nextIndex,
  rowSpeech,
} from '@site/components/ui/accordion-picker-nav';
import { AccordionPicker } from '@site/components/ui/AccordionPicker';
import {
  PassagePicker,
  passageAccordionItems,
} from '@site/components/where/PassagePicker';
import { PlayRibbon } from '@site/components/where/PlayRibbon';
import { sampleStay } from './stay-fixtures';
import { SLOT, TITLED_CARD } from '@site/components/where/layout';
import type { Player } from '@site/components/where/use-player';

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
    properties: {
      startedAt,
      endedAt: startedAt,
      times: [startedAt, startedAt],
      legIdx,
    },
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
    const html = renderToStaticMarkup(
      <PlayRibbon {...ribbonProps} player={player()} />,
    );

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
    [
      leg('leg-0', 0, '2026-01-01T00:00:00Z'),
      leg('leg-1', 1, '2026-01-05T00:00:00Z'),
    ],
    [sampleStay('stay-0', '2026-01-02T00:00:00Z', { kind: 'Anchor' })],
  );

  it('lists the newest first, with the title and the summary line the list rows show', () => {
    const accordion = passageAccordionItems(items, 'UTC');

    expect(accordion.map((item) => item.id)).toEqual([
      'leg-1',
      'stay-0',
      'leg-0',
    ]);
    expect(accordion.map((item) => item.label)).toEqual([
      'Leg 2',
      'Stay',
      'Leg 1',
    ]);
    expect(accordion[0]?.meta).toContain('5 Jan');
    expect(accordion[1]?.meta).toContain('At anchor');
    expect(accordion[1]?.kind).toBe('Stay, at anchor');
  });

  it('is a closed row naming the open passage, with a position, and no drop-down', () => {
    const html = renderToStaticMarkup(
      <PassagePicker
        listLabel="Past passages"
        items={items}
        selectedId="stay-0"
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );

    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('aria-controls=');
    expect(html).toContain('min-h-11');
    expect(html).toContain('Passage, Stay, at anchor, ');
    expect(html).toContain(', 2 of 3');
    expect(html).not.toContain('<select');
    expect(html).not.toContain('aria-label="Past passages"');
  });

  it('asks to pick one while none is open', () => {
    const html = renderToStaticMarkup(
      <PassagePicker
        listLabel="Passages"
        items={items}
        selectedId={null}
        onSelect={() => undefined}
        timeZone="UTC"
      />,
    );

    expect(html).toContain('Pick a passage');
  });
});

describe('the accordion picker', () => {
  it('renders the empty text instead of a row when there are no items', () => {
    const html = renderToStaticMarkup(
      <AccordionPicker
        items={[]}
        selectedId={null}
        onSelect={() => undefined}
        label="Passage"
        listLabel="Passages"
        emptyText={<p>No passages yet.</p>}
      />,
    );

    expect(html).toBe('<p>No passages yet.</p>');
  });

  it('reads a short list of years as "Year, 2026, 1 of 3" with no meta line', () => {
    const html = renderToStaticMarkup(
      <AccordionPicker
        items={['2026', '2025', '2024'].map((year) => ({
          id: year,
          label: year,
        }))}
        selectedId="2026"
        onSelect={() => undefined}
        label="Year"
        listLabel="Years"
        className="w-full sm:max-w-48"
      />,
    );

    expect(html).toContain('class="w-full sm:max-w-48"');
    expect(html).toContain('Year, ');
    expect(html).toContain('2026');
    expect(html).toContain(', 1 of 3');
  });

  it('moves within the list and stops at its ends', () => {
    expect(nextIndex(1, 5, 'ArrowDown')).toBe(2);
    expect(nextIndex(1, 5, 'ArrowUp')).toBe(0);
    expect(nextIndex(4, 5, 'ArrowDown')).toBe(4);
    expect(nextIndex(0, 5, 'ArrowUp')).toBe(0);
    expect(nextIndex(2, 5, 'Home')).toBe(0);
    expect(nextIndex(2, 5, 'End')).toBe(4);
    expect(nextIndex(0, 0, 'End')).toBe(-1);
    expect(nextIndex(-1, 3, 'ArrowDown')).toBe(0);
  });

  it('hands over the id, or null for the chosen item again only when it may be put away', () => {
    expect(chosenValue('b', 'a', false)).toEqual({ call: true, value: 'b' });
    expect(chosenValue('b', null, false)).toEqual({ call: true, value: 'b' });
    expect(chosenValue('a', 'a', false)).toEqual({ call: false });
    expect(chosenValue('a', 'a', true)).toEqual({ call: true, value: null });
    expect(chosenValue('b', 'a', true)).toEqual({ call: true, value: 'b' });
  });

  it('speaks "Passage, Leg, X to Y, 3 of 28" around the title', () => {
    expect(rowSpeech('Passage', 'Leg', 3, 28)).toEqual({
      before: 'Passage, Leg, ',
      after: ', 3 of 28',
    });
    expect(rowSpeech('Passage', undefined, 1, 2).before).toBe('Passage, ');
  });
});

describe('the cards the phone does without', () => {
  it('hides the Passages list and the Play card below lg and leaves them as they were on desktop', () => {
    expect(SLOT.passage).toContain('max-lg:hidden');
    expect(SLOT.play).toContain('max-lg:hidden');
  });

  it('wears the same card as the Stats timelapse, whose pieces it shares', () => {
    expect(TITLED_CARD.box).toBe(
      'rounded-[20px] border border-line bg-surface p-5 sm:p-6',
    );
    expect(TITLED_CARD.header).toContain('justify-between');
  });
});
