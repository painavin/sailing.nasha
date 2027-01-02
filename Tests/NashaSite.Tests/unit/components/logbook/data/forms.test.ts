/*
 * Module Name
 *
 *      forms.test.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      Tests: project form; project owner.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { sampleDetails, sampleSettings } from './fixtures';
import {
  LIMITS,
  emptyProjectForm,
  emptyTaskForm,
  noteCostFrom,
  noteCostText,
  noteSpentOnFrom,
  noteSpentOnText,
  projectFormFrom,
  projectRequestFrom,
  taskFormFrom,
  taskRequestFrom,
  validateNote,
  validateProject,
  validateTask,
  wasEdited,
  type ProjectForm,
} from '@site/components/logbook/data/forms';
import { BOAT_TIME_ZONE_FALLBACK as TZ } from '@site/components/logbook/data/time';

const owner = sampleSettings('owner');
// Crew aren't assignable, so currentAssignee is null and a new form starts on
// nobody.
const nobodyCurrent = sampleSettings('crew');
const NEW_MONEY = { timeZone: TZ, canSeeMoney: true, original: null };
const NEW_CREW = { timeZone: TZ, canSeeMoney: false, original: null };
const form = (changes: Partial<ProjectForm> = {}): ProjectForm => ({
  ...emptyProjectForm(owner),
  title: 'Replace the anchor light',
  ...changes,
});

describe('project form', () => {
  it('needs a title, and a reason while Blocked', () => {
    expect(validateProject(form({ title: '  ' }), true)).toHaveProperty(
      'title',
    );
    expect(validateProject(form({ status: 'Blocked' }), true)).toHaveProperty(
      'blockedReason',
    );
    expect(
      validateProject(
        form({ status: 'Blocked', blockedReason: 'Bulb on order' }),
        true,
      ),
    ).toEqual({});
  });

  it('keeps finish and due dates on or after the start', () => {
    const errors = validateProject(
      form({
        startDate: '2026-12-10',
        completedDate: '2026-12-09',
        dueDate: '2026-12-01',
      }),
      true,
    );
    expect(Object.keys(errors).sort()).toEqual(['completedDate', 'dueDate']);
    expect(
      validateProject(
        form({ startDate: '2026-12-10', dueDate: '2026-12-10' }),
        true,
      ),
    ).toEqual({});
  });

  it('checks lengths against the limits', () => {
    expect(
      validateProject(form({ title: 'x'.repeat(LIMITS.title + 1) }), true),
    ).toHaveProperty('title');
    expect(
      validateProject(form({ title: 'x'.repeat(LIMITS.title) }), true),
    ).toEqual({});
  });

  it('checks money only for those who see it', () => {
    expect(validateProject(form({ budget: 'lots' }), true)).toHaveProperty(
      'budget',
    );
    expect(validateProject(form({ budget: '-5' }), true)).toHaveProperty(
      'budget',
    );
    expect(validateProject(form({ budget: 'lots' }), false)).toEqual({});
  });

  it('sends money only for Editor and Owner', () => {
    const filled = form({ budget: '$1,200' });
    expect(projectRequestFrom(filled, NEW_MONEY).money).toEqual({
      budget: 1200,
    });
    // What was spent is the notes' total, so a request never carries it.
    expect(projectRequestFrom(filled, NEW_MONEY).money).not.toHaveProperty(
      'actualCost',
    );
    expect(projectRequestFrom(filled, NEW_MONEY).money).not.toHaveProperty(
      'spent',
    );
    expect(projectRequestFrom(filled, NEW_CREW).money).toBeNull();
  });

  it('drops a stale blocked reason once the project isn’t Blocked', () => {
    expect(
      projectRequestFrom(
        form({ status: 'Active', blockedReason: 'Old' }),
        NEW_MONEY,
      ).blockedReason,
    ).toBeNull();
    expect(
      projectRequestFrom(
        form({ status: 'Blocked', blockedReason: ' Rigger ' }),
        NEW_MONEY,
      ).blockedReason,
    ).toBe('Rigger');
  });

  it('turns picked dates into UTC instants at noon boat time', () => {
    const request = projectRequestFrom(
      form({ dueDate: '2026-12-20' }),
      NEW_MONEY,
    );
    expect(request.dueDate).toBe('2026-12-20T17:00:00.000Z');
    expect(request.startDate).toBeNull();
  });

  it('sends back untouched dates exactly as loaded', () => {
    const original = sampleDetails('owner')[0]?.project;
    expect(original).toBeDefined();
    if (original !== undefined) {
      const loaded = {
        ...original,
        startDate: '2026-11-10T03:15:00Z',
        money: { budget: 6800, spent: 5420 },
      };
      const request = projectRequestFrom(projectFormFrom(loaded, TZ), {
        timeZone: TZ,
        canSeeMoney: true,
        original: loaded,
      });
      expect(request.startDate).toBe('2026-11-10T03:15:00Z');
      expect(request.dueDate).toBe(loaded.dueDate);
      expect(request.money).not.toHaveProperty('currency');
      const moved = projectRequestFrom(
        { ...projectFormFrom(loaded, TZ), dueDate: '2026-12-24' },
        { timeZone: TZ, canSeeMoney: true, original: loaded },
      );
      expect(moved.dueDate).toBe('2026-12-24T17:00:00.000Z');
    }
    const task = sampleDetails('owner')[0]?.tasks[1];
    if (task !== undefined) {
      const loaded = { ...task, dueDate: '2026-12-10T05:00:00Z' };
      expect(
        taskRequestFrom(taskFormFrom(loaded, TZ), TZ, loaded).dueDate,
      ).toBe('2026-12-10T05:00:00Z');
    }
  });

  it('opens an existing project with its values in boat time', () => {
    const lifepo4 = sampleDetails('owner')[1]?.project;
    expect(lifepo4).toBeDefined();
    if (lifepo4 !== undefined) {
      expect(projectFormFrom(lifepo4, TZ)).toMatchObject({
        status: 'Blocked',
        blockedReason: 'Waiting for the Lynx Smart BMS; ships 15 Dec.',
        dueDate: '2026-12-05',
        budget: '9500',
      });
      expect(projectFormFrom(lifepo4, TZ)).not.toHaveProperty('actualCost');
    }
  });
});

describe('project owner', () => {
  it('starts a new project and a new task on the signed-in person, or nobody when they cannot be assigned', () => {
    expect(emptyProjectForm(owner).assignedTo).toBe('u-3f9a');
    expect(emptyTaskForm(owner).assignedTo).toBe('u-3f9a');
    expect(emptyProjectForm(nobodyCurrent).assignedTo).toBe('');
    expect(emptyTaskForm(nobodyCurrent).assignedTo).toBe('');
  });

  it('shows an existing project as stored, never as the signed-in person', () => {
    const details = sampleDetails('owner');
    const unassigned = details.find(
      (detail) => detail.project.assignedTo === null,
    );
    const assigned = details.find(
      (detail) => detail.project.assignedTo !== null,
    );
    if (unassigned === undefined || assigned === undefined) {
      throw new Error('the samples need an assigned and an unassigned project');
    }
    expect(projectFormFrom(unassigned.project, TZ).assignedTo).toBe('');
    expect(projectFormFrom(assigned.project, TZ).assignedTo).toBe('u-81c2');
  });

  it('accepts a listed person or nobody, refuses anyone else, and lets an unchanged one stay', () => {
    const check = (unchanged: string | null) => ({
      settings: owner,
      unchanged,
    });
    expect(
      validateProject(form({ assignedTo: 'u-81c2' }), true, check(null)),
    ).toEqual({});
    expect(
      validateProject(form({ assignedTo: '' }), true, check(null)),
    ).toEqual({});
    expect(
      validateProject(form({ assignedTo: 'bob' }), true, check(null)),
    ).toHaveProperty('assignedTo');
    expect(
      validateProject(form({ assignedTo: 'gone' }), true, check('gone')),
    ).toEqual({});
  });

  it('sends the key, or null for nobody', () => {
    expect(
      projectRequestFrom(form({ assignedTo: 'u-81c2' }), NEW_MONEY).assignedTo,
    ).toBe('u-81c2');
    expect(
      projectRequestFrom(form({ assignedTo: '' }), NEW_MONEY).assignedTo,
    ).toBeNull();
  });
});

describe('task form', () => {
  it('needs a name and a known assignee', () => {
    expect(validateTask(emptyTaskForm(nobodyCurrent), owner)).toHaveProperty(
      'name',
    );
    expect(
      validateTask(
        { ...emptyTaskForm(nobodyCurrent), name: 'Fit tee', assignedTo: 'bob' },
        owner,
      ),
    ).toHaveProperty('assignedTo');
    expect(
      validateTask(
        {
          ...emptyTaskForm(nobodyCurrent),
          name: 'Fit tee',
          assignedTo: 'u-81c2',
        },
        owner,
      ),
    ).toEqual({});
  });

  it('sends nobody as null and keeps the assignee key, never a name', () => {
    expect(
      taskRequestFrom(
        { ...emptyTaskForm(nobodyCurrent), name: ' Fit tee ' },
        TZ,
        null,
      ),
    ).toEqual({
      name: 'Fit tee',
      status: 'ToDo',
      dueDate: null,
      assignedTo: null,
      notes: null,
    });
    const task = sampleDetails('owner')[0]?.tasks[1];
    if (task !== undefined) {
      expect(taskRequestFrom(taskFormFrom(task, TZ), TZ, null)).toMatchObject({
        assignedTo: 'u-3f9a',
        dueDate: '2026-12-10T17:00:00.000Z',
      });
    }
  });
});

describe('notes', () => {
  it('needs text, within the limit', () => {
    expect(validateNote('   ')).toHaveProperty('text');
    expect(validateNote('x'.repeat(LIMITS.noteText + 1))).toHaveProperty(
      'text',
    );
    expect(validateNote('Tee fitted.')).toEqual({});
  });

  it('lets the text be empty when the note has an attachment', () => {
    expect(validateNote('', '', 1)).toEqual({});
    expect(validateNote('  \n ', '', 2)).toEqual({});
    expect(validateNote('', '', 0).text).toMatch(/photo, PDF or link/);
    expect(validateNote('x'.repeat(LIMITS.noteText + 1), '', 1)).toHaveProperty(
      'text',
    );
    expect(validateNote('', 'lots', 1)).toHaveProperty('cost');
  });

  it('checks a note’s cost like the budget: an amount, never negative, or empty', () => {
    expect(validateNote('Tee fitted.', '')).toEqual({});
    expect(validateNote('Tee fitted.', '$1,200.50')).toEqual({});
    expect(validateNote('Tee fitted.', '0')).toEqual({});
    expect(validateNote('Tee fitted.', '-1')).toEqual({
      cost: 'Enter an amount, such as 450, or leave it empty.',
    });
    expect(validateNote('Tee fitted.', 'lots')).toHaveProperty('cost');
    expect(validateNote('', 'lots')).toHaveProperty('text');
  });

  it('sends a typed cost as a number and an empty one as none', () => {
    expect(noteCostFrom(' $450.25 ')).toBe(450.25);
    expect(noteCostFrom('')).toBeNull();
    expect(noteCostFrom('0')).toBe(0);
    expect(noteCostText(null)).toBe('');
    expect(noteCostText(120.5)).toBe('120.5');
  });

  it('shows the stored spent-on day, else the recorded day, else today', () => {
    expect(
      noteSpentOnText('2026-03-10T16:00:00Z', '2026-12-07T15:00:00Z', TZ),
    ).toBe('2026-03-10');
    expect(noteSpentOnText(null, '2026-12-07T15:00:00Z', TZ)).toBe(
      '2026-12-07',
    );
    expect(noteSpentOnText(undefined, '2026-12-07T15:00:00Z', TZ)).toBe(
      '2026-12-07',
    );
    expect(noteSpentOnText(null, null, TZ, '2026-12-08')).toBe('2026-12-08');
    // 03:00 UTC on 1 January is still 31 December aboard.
    expect(noteSpentOnText(null, '2026-01-01T03:00:00Z', TZ)).toBe(
      '2025-12-31',
    );
  });

  it('sends a spent-on day only with a cost, keeping an unchanged stored day', () => {
    expect(noteSpentOnFrom('2026-03-10', '300', null, TZ)).toBe(
      '2026-03-10T16:00:00.000Z',
    );
    expect(noteSpentOnFrom('2026-03-10', '', null, TZ)).toBeNull();
    expect(noteSpentOnFrom('', '300', null, TZ)).toBeNull();
    const stored = {
      spentOn: '2026-03-10T09:30:00Z',
      recordedAt: '2026-12-07T15:00:00Z',
    };
    expect(noteSpentOnFrom('2026-03-10', '300', stored, TZ)).toBe(
      '2026-03-10T09:30:00Z',
    );
    expect(noteSpentOnFrom('2026-03-11', '300', stored, TZ)).toBe(
      '2026-03-11T16:00:00.000Z',
    );
    expect(noteSpentOnFrom('2026-03-10', '', stored, TZ)).toBeNull();
  });

  it('leaves a day that only shows the recorded day as none', () => {
    const plain = { spentOn: null, recordedAt: '2026-12-07T15:00:00Z' };
    expect(noteSpentOnFrom('2026-12-07', '50', plain, TZ)).toBeNull();
    expect(noteSpentOnFrom('2026-12-06', '50', plain, TZ)).toBe(
      '2026-12-06T17:00:00.000Z',
    );
  });

  it('marks a note edited only when it changed after it was written', () => {
    const notes = sampleDetails('owner')[0]?.latestNotes ?? [];
    expect(notes.map(wasEdited)).toEqual([false, false, true, false, false]);
  });
});
