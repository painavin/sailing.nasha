/*
 * Module Name
 *
 *      rules.test.ts
 *
 * Abstract
 *
 *      Tests: people come from the settings, never the code; the boat’s time
 *      zone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  MORE_PEOPLE,
  SAMPLE_PEOPLE,
  sampleDetails,
  sampleSettings,
} from './fixtures';
import {
  mergePane,
  summariesOf,
  type Pane,
} from '@site/components/logbook/data/logbook-api';
import {
  UNKNOWN_MEMBER,
  assigneeName,
  assigneesOf,
  boatTimeZoneOf,
  createRequestSequence,
  parseListState,
  serializeListState,
  taskAssigneeName,
  visibleAttachments,
  visibleNote,
} from '@site/components/logbook/data/model';
import {
  SIGN_IN_REDIRECT_WINDOW_MS,
  mayRedirectToSignIn,
} from '@site/components/logbook/data/session';
import {
  BOAT_TIME_ZONE_FALLBACK,
  agoText,
} from '@site/components/logbook/data/time';

const owner = sampleSettings('owner');
const crew = sampleSettings('crew');
const watermakerNotes = sampleDetails('owner')[0]?.latestNotes ?? [];

describe('people come from the settings, never the code', () => {
  it('reads the assignees through one mapping', () => {
    expect(assigneesOf(owner)).toEqual(SAMPLE_PEOPLE);
  });

  it('accepts any key the settings list, and falls back to Everyone for one it doesn’t', () => {
    const many = sampleSettings('owner', [...SAMPLE_PEOPLE, ...MORE_PEOPLE]);
    expect(assigneesOf(many)).toHaveLength(5);
    expect(parseListState('?who=u-5be3', many).who).toBe('u-5be3');
    expect(parseListState('?who=u-5be3', owner).who).toBeNull();
    expect(parseListState('?who=navin', many).who).toBeNull();
    expect(serializeListState(parseListState('?who=nobody', many))).toBe('');
  });

  it('names a key no longer in the list from the API, else “Unknown member”', () => {
    expect(assigneeName(owner, 'u-81c2')).toBe('Sam Example');
    expect(assigneeName(owner, null)).toBeNull();
    expect(assigneeName(owner, 'u-gone')).toBe(UNKNOWN_MEMBER);
    expect(assigneeName(owner, 'u-gone', 'Pat Example')).toBe('Pat Example');
    const task = sampleDetails('owner')[0]?.tasks[0];
    if (task !== undefined) {
      expect(taskAssigneeName(owner, { ...task, assignedTo: 'u-gone' })).toBe(
        UNKNOWN_MEMBER,
      );
      const withName = {
        ...task,
        assignedTo: 'u-gone',
        assignedToName: 'Pat Example',
      };
      expect(taskAssigneeName(owner, withName)).toBe('Pat Example');
    }
  });
});

describe('the boat’s time zone', () => {
  it('comes from the settings when the API sends a real zone', () => {
    expect(boatTimeZoneOf({ ...owner, boatTimeZone: 'Atlantic/Azores' })).toBe(
      'Atlantic/Azores',
    );
  });

  it('falls back until then, or when the zone isn’t real', () => {
    expect(boatTimeZoneOf(owner)).toBe(BOAT_TIME_ZONE_FALLBACK);
    expect(boatTimeZoneOf(null)).toBe(BOAT_TIME_ZONE_FALLBACK);
    expect(boatTimeZoneOf({ ...owner, boatTimeZone: 'Mars/Olympus' })).toBe(
      BOAT_TIME_ZONE_FALLBACK,
    );
  });

  it('never calls a time still to come “today”', () => {
    const now = new Date('2026-12-08T15:00:00Z');
    expect(agoText('2026-12-09T15:00:00Z', BOAT_TIME_ZONE_FALLBACK, now)).toBe(
      'tomorrow',
    );
    expect(agoText('2026-12-12T15:00:00Z', BOAT_TIME_ZONE_FALLBACK, now)).toBe(
      'in 4 days',
    );
  });
});

describe('money attachments', () => {
  const withReceipt = watermakerNotes[0];

  it('drops receipts and invoices for Crew even when the API sent them', () => {
    expect(withReceipt?.attachments.some((item) => item.isMoney)).toBe(true);
    if (withReceipt !== undefined) {
      expect(
        visibleAttachments(withReceipt, false).some((item) => item.isMoney),
      ).toBe(false);
      expect(visibleNote(withReceipt, false).attachments).toHaveLength(1);
      expect(visibleNote(withReceipt, true).attachments).toHaveLength(2);
      expect(crew.canSeeMoney).toBe(false);
    }
  });
});

describe('only the latest answer counts', () => {
  it('drops an older response that arrives after a newer one', async () => {
    const sequence = createRequestSequence();
    const applied: string[] = [];
    let finishOlder: (value: string) => void = () => undefined;
    const older = new Promise<string>((resolve) => {
      finishOlder = resolve;
    });
    const olderIsLatest = sequence.start();
    const olderDone = older.then((value) => {
      if (olderIsLatest()) {
        applied.push(value);
      }
    });
    const newerIsLatest = sequence.start();
    await Promise.resolve('newer').then((value) => {
      if (newerIsLatest()) {
        applied.push(value);
      }
    });
    finishOlder('older');
    await olderDone;
    expect(applied).toEqual(['newer']);
  });
});

describe('sign-in after a 401', () => {
  const now = 1_800_000_000_000;

  it('redirects once when the person is signed out', () => {
    expect(mayRedirectToSignIn(true, null, now)).toBe(true);
  });

  it('never redirects while still signed in, which would loop', () => {
    expect(mayRedirectToSignIn(false, null, now)).toBe(false);
  });

  it('doesn’t redirect again soon after the last time', () => {
    expect(mayRedirectToSignIn(true, String(now - 1000), now)).toBe(false);
    expect(
      mayRedirectToSignIn(
        true,
        String(now - SIGN_IN_REDIRECT_WINDOW_MS - 1),
        now,
      ),
    ).toBe(true);
    expect(mayRedirectToSignIn(true, 'garbage', now)).toBe(true);
    // A mark from the future (a clock change) doesn't block sign-in for ever.
    expect(mayRedirectToSignIn(true, String(now + 60_000), now)).toBe(true);
  });
});

describe('the project list (stream A’s contract)', () => {
  const details = sampleDetails('crew');

  it('maps list items with task summaries and counts straight across', () => {
    const items = details.map((detail) => ({
      project: detail.project,
      tasks: detail.tasks.map(
        ({ id, name, status, assignedTo, assignedToName, dueDate }) => ({
          id,
          name,
          status,
          assignedTo,
          assignedToName,
          dueDate,
        }),
      ),
      tasksTotal: detail.tasks.length,
      noteCount: detail.notesTotal,
      photoCount: '2',
      documentCount: 1,
    }));
    const summaries = summariesOf(items);
    expect(summaries.map((summary) => summary.project.id)).toEqual(
      details.map((detail) => detail.project.id),
    );
    expect(summaries[0]).toMatchObject({
      notesTotal: 7,
      photoCount: 2,
      documentCount: 1,
    });
    expect(summariesOf([])).toEqual([]);
  });
});

describe('merging a loaded page into the pane', () => {
  const template = sampleDetails('crew').map((detail) => detail.project)[0];
  if (template === undefined) {
    throw new Error('no sample project');
  }
  const page = (
    ids: string[],
    total: number,
    nextCursor: string | null,
  ): Pane => ({
    view: 'Completed',
    total,
    nextCursor,
    items: ids.map((id) => ({
      project: { ...template, id },
      tasks: [],
      notesTotal: 0,
      photoCount: 0,
      documentCount: 0,
      lastActivity: '2026-01-01T00:00:00Z',
    })),
  });
  const idsOf = (pane: Pane) => pane.items.map((item) => item.project.id);

  it('appends the new projects in order and takes the newest total and cursor', () => {
    const merged = mergePane(
      page(['a', 'b'], 5, 'c1'),
      page(['c', 'd'], 5, 'c2'),
    );
    expect(idsOf(merged)).toEqual(['a', 'b', 'c', 'd']);
    expect(merged).toMatchObject({ total: 5, nextCursor: 'c2' });
  });

  it('never shows a project twice, even if the server repeats one', () => {
    expect(
      idsOf(mergePane(page(['a', 'b'], 4, 'c1'), page(['b', 'c'], 4, null))),
    ).toEqual(['a', 'b', 'c']);
  });

  it('ends the pane when the server sends no cursor, and follows a changed total', () => {
    const merged = mergePane(page(['a'], 3, 'c1'), page(['b'], 2, null));
    expect(merged).toMatchObject({ total: 2, nextCursor: null });
  });
});
