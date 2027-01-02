/*
 * Module Name
 *
 *      forms.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 9
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/logbook/logbook.md section 4
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      The logbook forms: what the person typed, checked before sending, turned
 *      into the API's request, and the API's refusals turned into words next to
 *      the right field.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type {
  ApiFailure,
  Note,
  Project,
  ProjectKind,
  ProjectRequest,
  Settings,
  Task,
  TaskRequest,
} from './logbook-api';
import { toNumber } from './logbook-api';
import { withReference } from '../../../lib/trace-reference';
import { jobOf } from './kind';
import { assigneesOf } from './model';
import { fromDateInput, toDateInput } from './time';

// The values are owned by logbook section 9 (LogbookLimits); the server checks
// them again.
export const LIMITS = {
  title: 200,
  description: 4000,
  blockedReason: 500,
  taskName: 200,
  taskNotes: 4000,
  noteText: 4000,
} as const;

// A job's limits, owned by maintenance section 8; the server checks again.
export const JOB_LIMITS = {
  repeatDays: { min: 1, max: 3650 },
  remindDays: { min: 1, max: 365 },
  repeatUsage: { min: 1, max: 1000000 },
  remindUsage: { min: 1, max: 1000000 },
  reading: { min: 0, max: 10000000 },
} as const;

export type FieldErrors<K extends string = string> = Partial<Record<K, string>>;

// ---- turning a refusal into words ----

export type FailureAction = 'signIn' | 'reload' | 'none';

export interface FailureView {
  message: string;
  action: FailureAction;
  // The button's words when the action is 'reload'; a read that failed says
  // "Try again".
  actionLabel?: string;
  fieldErrors: FieldErrors;
}

export interface FieldSpec {
  // The form's own name for the field, which is also the request property.
  name: string;
  // Words the API's message may use for it, for problem details that carry only
  // a `detail`.
  pattern: RegExp;
}

function normaliseField(raw: string): string {
  const last = raw.split('.').pop() ?? raw;
  return last.replace(/[^a-z0-9]/gi, '').toLowerCase();
}

export function fieldErrorsFrom(
  failure: ApiFailure,
  fields: readonly FieldSpec[],
): FieldErrors {
  const errors: FieldErrors = {};
  const problem = failure.problem;
  if (problem === null) {
    return errors;
  }
  for (const [raw, messages] of Object.entries(problem.errors)) {
    const field = fields.find(
      (spec) => normaliseField(spec.name) === normaliseField(raw),
    );
    if (field !== undefined) {
      errors[field.name] = messages.join(' ');
    }
  }
  // NashaApi's problems carry one `detail`; it goes by the field it names
  // first, its subject.
  const detail = problem.detail;
  if (Object.keys(errors).length === 0 && detail !== null) {
    const subject = fields
      .map((spec) => ({ spec, at: detail.search(spec.pattern) }))
      .filter((found) => found.at >= 0)
      .sort((left, right) => left.at - right.at)[0];
    if (subject !== undefined) {
      errors[subject.spec.name] = detail;
    }
  }
  return errors;
}

// A read is loading a page or list; a write is a save or delete. They fail
// differently for the person.
export type Operation = 'read' | 'write';

export interface DescribeOptions {
  operation: Operation;
  fields?: readonly FieldSpec[];
}

export function describeFailure(
  failure: ApiFailure,
  options: DescribeOptions,
): FailureView {
  const view = describeFailureBase(failure, options);
  return {
    ...view,
    message:
      failure.kind === 'unauthorized'
        ? view.message
        : withReference(view.message, failure.reference),
  };
}

function describeFailureBase(
  failure: ApiFailure,
  options: DescribeOptions,
): FailureView {
  const { operation, fields = [] } = options;
  const detail = failure.problem?.detail ?? null;
  const write = operation === 'write';
  switch (failure.kind) {
    case 'unauthorized':
      return {
        message: write
          ? 'Your sign-in has ended, so this wasn’t saved. What you typed is kept on this device: sign in again, then save it.'
          : 'Your sign-in has ended. Sign in again to see the logbook.',
        action: 'signIn',
        fieldErrors: {},
      };
    case 'forbidden':
      return {
        message: write
          ? 'Your account can’t make changes in the logbook. Editors and the Owner make changes; ask the Owner if you need access.'
          : 'Your account can’t see the logbook. Crew, Editors and the Owner can; ask the Owner if you need access.',
        action: 'none',
        fieldErrors: {},
      };
    case 'conflict':
      return {
        message:
          'Someone else changed this while you were working on it, so your change wasn’t saved. Reload to see their version, then make your change again.',
        action: 'reload',
        fieldErrors: {},
      };
    case 'notFound':
      return {
        message: write
          ? 'This is no longer in the logbook; someone may have deleted it. Reload to see the latest.'
          : 'This isn’t in the logbook; someone may have deleted it.',
        action: write ? 'reload' : 'none',
        fieldErrors: {},
      };
    case 'validation':
      return {
        message:
          detail ?? 'Some of the details need fixing before this can be saved.',
        action: 'none',
        fieldErrors: fieldErrorsFrom(failure, fields),
      };
    case 'failed': {
      const outcome = write ? 'Nothing was saved; try' : 'Try';
      return {
        message:
          failure.timedOut === true
            ? 'The server didn’t answer in time. Try again in a moment.'
            : failure.status === 0
              ? `The logbook couldn’t be reached${detail === null ? '' : ` (${detail})`}. ${outcome} again when you’re back online.`
              : `The logbook answered with an error (HTTP ${String(failure.status)}). ${outcome} again in a moment.`,
        action: write ? 'none' : 'reload',
        ...(write ? {} : { actionLabel: 'Try again' }),
        fieldErrors: {},
      };
    }
  }
}

// ---- project form ----

export interface ProjectForm {
  title: string;
  description: string;
  category: string;
  priority: Project['priority'];
  status: Project['status'];
  blockedReason: string;
  startDate: string;
  completedDate: string;
  dueDate: string;
  assignedTo: string;
  budget: string;
  // A job's repeat rule and readings, as typed; empty for a project.
  repeatDays: string;
  remindDays: string;
  meterId: string;
  repeatUsage: string;
  remindUsage: string;
  dueReading: string;
  doneReading: string;
  // A renewal, and (when it is being completed) its new date or that it is
  // not renewing.
  renewal: boolean;
  renewedTo: string;
  notRenewing: boolean;
}

// The form's fields that hold text (an input's value).
export type TextField = {
  [K in keyof ProjectForm]: ProjectForm[K] extends string ? K : never;
}[keyof ProjectForm];

export const PROJECT_FIELDS: readonly FieldSpec[] = [
  { name: 'title', pattern: /\btitle\b/i },
  { name: 'description', pattern: /\bdescription\b/i },
  { name: 'category', pattern: /\bcategor(y|ies)\b/i },
  { name: 'priority', pattern: /\bpriority\b/i },
  { name: 'status', pattern: /\bstatus\b/i },
  { name: 'blockedReason', pattern: /blocked\s*reason|\breason\b/i },
  { name: 'startDate', pattern: /start(ed)?\s*date|\bstart\b/i },
  { name: 'completedDate', pattern: /complet(ed|ion)\s*date|\bfinish/i },
  { name: 'dueDate', pattern: /\bdue\s*date\b|\bdue\b/i },
  { name: 'assignedTo', pattern: /assign/i },
  { name: 'budget', pattern: /\bbudget\b/i },
  { name: 'repeatDays', pattern: /repeat\s*days/i },
  { name: 'remindDays', pattern: /remind\s*days/i },
  { name: 'meterId', pattern: /\bmeter\b/i },
  { name: 'repeatUsage', pattern: /repeat\s*usage/i },
  { name: 'remindUsage', pattern: /remind\s*usage/i },
  { name: 'dueReading', pattern: /due\s*reading/i },
  { name: 'doneReading', pattern: /done\s*reading|\breading\b/i },
  { name: 'renewedTo', pattern: /renewed\s*to|\bnew\s*date\b/i },
  { name: 'notRenewing', pattern: /not\s*renewing/i },
];

const NO_JOB = {
  repeatDays: '',
  remindDays: '',
  meterId: '',
  repeatUsage: '',
  remindUsage: '',
  dueReading: '',
  doneReading: '',
  renewal: false,
  renewedTo: '',
  notRenewing: false,
};

// The new date a completed renewal is pre-filled with: the old due date plus
// its repeat days (as the server works it out), or '' when it can't be.
export function renewalDateFor(form: ProjectForm): string {
  const days = Number(form.repeatDays);
  const base = form.dueDate !== '' ? form.dueDate : form.completedDate;
  const start = Date.parse(`${base}T00:00:00Z`);
  if (!Number.isInteger(days) || days < 1 || Number.isNaN(start)) {
    return '';
  }
  return new Date(start + days * 86_400_000).toISOString().slice(0, 10);
}

function numberText(value: number | null): string {
  return value === null ? '' : String(value);
}

export function emptyProjectForm(settings: Settings): ProjectForm {
  return {
    title: '',
    description: '',
    category: settings.categories[0] ?? '',
    priority: 'Normal',
    status: 'Planned',
    blockedReason: '',
    startDate: '',
    completedDate: '',
    dueDate: '',
    // A new project starts on the signed-in person, or nobody when they can't
    // be assigned.
    assignedTo: settings.currentAssignee?.key ?? '',
    budget: '',
    ...NO_JOB,
  };
}

function moneyText(value: number | string | null | undefined): string {
  return value === null || value === undefined ? '' : String(toNumber(value));
}

export function projectFormFrom(
  project: Project,
  timeZone: string,
): ProjectForm {
  return {
    title: project.title,
    description: project.description ?? '',
    category: project.category,
    priority: project.priority,
    status: project.status,
    blockedReason: project.blockedReason ?? '',
    startDate: toDateInput(project.startDate, timeZone),
    completedDate: toDateInput(project.completedDate, timeZone),
    dueDate: toDateInput(project.dueDate, timeZone),
    // The stored value, never the signed-in person: editing doesn't assign.
    assignedTo: project.assignedTo ?? '',
    budget: moneyText(project.money?.budget),
    ...jobFieldsOf(project),
  };
}

function jobFieldsOf(project: Project): typeof NO_JOB {
  const job = jobOf(project);
  return job === null
    ? NO_JOB
    : {
        repeatDays: numberText(job.repeatDays),
        remindDays: numberText(job.remindDays),
        meterId: job.meterId ?? '',
        repeatUsage: numberText(job.repeatUsage),
        remindUsage: numberText(job.remindUsage),
        dueReading: numberText(job.dueReading),
        doneReading: numberText(job.doneReading),
        renewal: job.renewal,
        renewedTo: '',
        notRenewing: false,
      };
}

function tooLong(value: string, limit: number): boolean {
  return value.trim().length > limit;
}

function parseAmount(text: string): number | null | 'invalid' {
  const trimmed = text.trim().replace(/[$,\s]/g, '');
  if (trimmed === '') {
    return null;
  }
  const value = Number(trimmed);
  return Number.isFinite(value) && value >= 0 ? value : 'invalid';
}

// The same rules the server applies, so most mistakes are caught before
// sending. `settings` lists who can be chosen; `unchanged` is the project's
// stored assignee, allowed even if they've left the list.
export interface AssigneeCheck {
  settings: Settings;
  unchanged: string | null;
}

// Empty is fine; otherwise a number within the limits (whole when asked, with
// at most `decimals` places when given).
function badNumber(
  text: string,
  limits: { min: number; max: number },
  whole: boolean,
  decimals?: number,
): boolean {
  const trimmed = text.trim();
  if (trimmed === '') {
    return false;
  }
  const value = Number(trimmed);
  return (
    !Number.isFinite(value) ||
    value < limits.min ||
    value > limits.max ||
    (whole && !Number.isInteger(value)) ||
    (decimals !== undefined &&
      (/e/i.test(trimmed) || (trimmed.split('.')[1] ?? '').length > decimals))
  );
}

const JOB_NUMBER_CHECKS: readonly {
  key: 'repeatDays' | 'remindDays' | 'repeatUsage' | 'remindUsage';
  limits: { min: number; max: number };
  whole: boolean;
  text: string;
}[] = [
  {
    key: 'repeatDays',
    limits: JOB_LIMITS.repeatDays,
    whole: true,
    text: 'a whole number of days, 1 to 3650',
  },
  {
    key: 'remindDays',
    limits: JOB_LIMITS.remindDays,
    whole: true,
    text: 'a whole number of days, 1 to 365',
  },
  {
    key: 'repeatUsage',
    limits: JOB_LIMITS.repeatUsage,
    whole: true,
    text: 'a whole number, 1 to 1000000',
  },
  {
    key: 'remindUsage',
    limits: JOB_LIMITS.remindUsage,
    whole: true,
    text: 'a whole number, 1 to 1000000',
  },
];

function validateJob(
  form: ProjectForm,
  errors: FieldErrors<keyof ProjectForm>,
): void {
  for (const check of JOB_NUMBER_CHECKS) {
    if (badNumber(form[check.key], check.limits, check.whole)) {
      errors[check.key] = `Enter ${check.text}, or leave it empty.`;
    }
  }
  for (const key of ['dueReading', 'doneReading'] as const) {
    if (badNumber(form[key], JOB_LIMITS.reading, false, 2)) {
      errors[key] =
        'Enter a reading from 0 to 10000000 with at most 2 decimals, or leave it empty.';
    }
  }
  const usageFields = [
    form.repeatUsage,
    form.remindUsage,
    form.dueReading,
    form.doneReading,
  ];
  if (form.meterId === '' && usageFields.some((text) => text.trim() !== '')) {
    errors.meterId = 'Choose the meter these readings and rules are of.';
  }
  if (
    form.status === 'Complete' &&
    form.repeatUsage.trim() !== '' &&
    form.doneReading.trim() === ''
  ) {
    errors.doneReading = 'Enter the meter reading when the job was done.';
  }
}

export function validateProject(
  form: ProjectForm,
  canSeeMoney: boolean,
  assignees: AssigneeCheck | null = null,
  kind: ProjectKind = 'Project',
): FieldErrors<keyof ProjectForm> {
  const errors: FieldErrors<keyof ProjectForm> = {};
  if (kind === 'Maintenance') {
    validateJob(form, errors);
  }
  if (form.title.trim() === '') {
    errors.title = 'Give the project a title.';
  } else if (tooLong(form.title, LIMITS.title)) {
    errors.title = `Keep the title to ${String(LIMITS.title)} characters.`;
  }
  if (tooLong(form.description, LIMITS.description)) {
    errors.description = `Keep the description to ${String(LIMITS.description)} characters.`;
  }
  if (form.category.trim() === '') {
    errors.category = 'Choose a category.';
  }
  if (form.status === 'Blocked' && form.blockedReason.trim() === '') {
    errors.blockedReason =
      'Say what it’s blocked by: parts, a rigger, the weather…';
  } else if (
    form.status === 'Blocked' &&
    tooLong(form.blockedReason, LIMITS.blockedReason)
  ) {
    errors.blockedReason = `Keep the reason to ${String(LIMITS.blockedReason)} characters.`;
  }
  if (
    form.startDate !== '' &&
    form.completedDate !== '' &&
    form.completedDate < form.startDate
  ) {
    errors.completedDate = 'The finish date can’t be before the start date.';
  }
  if (
    form.startDate !== '' &&
    form.dueDate !== '' &&
    form.dueDate < form.startDate
  ) {
    errors.dueDate = 'The due date can’t be before the start date.';
  }
  if (
    assignees !== null &&
    form.assignedTo !== '' &&
    form.assignedTo !== assignees.unchanged &&
    !assigneesOf(assignees.settings).some(
      (person) => person.key === form.assignedTo,
    )
  ) {
    errors.assignedTo = 'Choose someone from the list, or nobody.';
  }
  if (canSeeMoney) {
    if (parseAmount(form.budget) === 'invalid') {
      errors.budget = 'Enter an amount, such as 1200, or leave it empty.';
    }
  }
  return errors;
}

function textOrNull(value: string): string | null {
  const trimmed = value.trim();
  return trimmed === '' ? null : trimmed;
}

function amountOrNull(text: string): number | null {
  const value = parseAmount(text);
  return value === 'invalid' ? null : value;
}

// A date the person didn't touch goes back exactly as the API sent it, not
// moved to noon boat time.
function dateFrom(
  value: string,
  original: string | null,
  timeZone: string,
): string | null {
  if (original !== null && value === toDateInput(original, timeZone)) {
    return original;
  }
  return fromDateInput(value, timeZone);
}

// A renewal moving from open to Complete: the only time its new date or "not
// renewing" is asked for and sent.
export function completingRenewal(
  form: ProjectForm,
  original: Project | null,
): boolean {
  return (
    form.renewal &&
    form.status === 'Complete' &&
    original !== null &&
    original.status !== 'Complete' &&
    original.status !== 'Cancelled'
  );
}

export interface ProjectRequestOptions {
  timeZone: string;
  canSeeMoney: boolean;
  // The project as loaded, when editing; null when creating.
  original: Project | null;
  // Maintenance sends the repeat rule, and `kind` on create.
  kind?: ProjectKind;
}

function numberOrNull(text: string): number | null {
  const trimmed = text.trim();
  return trimmed === '' ? null : Number(trimmed);
}

// Money is sent only by those who may edit it: the API refuses it from anyone
// else.
export function projectRequestFrom(
  form: ProjectForm,
  options: ProjectRequestOptions,
): ProjectRequest {
  const { timeZone, canSeeMoney, original, kind = 'Project' } = options;
  const budget = amountOrNull(form.budget);
  return {
    title: form.title.trim(),
    description: textOrNull(form.description),
    category: form.category,
    priority: form.priority,
    status: form.status,
    blockedReason:
      form.status === 'Blocked' ? textOrNull(form.blockedReason) : null,
    startDate: dateFrom(form.startDate, original?.startDate ?? null, timeZone),
    completedDate: dateFrom(
      form.completedDate,
      original?.completedDate ?? null,
      timeZone,
    ),
    dueDate: dateFrom(form.dueDate, original?.dueDate ?? null, timeZone),
    money: canSeeMoney ? { budget } : null,
    assignedTo: form.assignedTo === '' ? null : form.assignedTo,
    ...(kind === 'Maintenance'
      ? {
          ...(original === null ? { kind } : {}),
          maintenance: {
            repeatDays: numberOrNull(form.repeatDays),
            remindDays: numberOrNull(form.remindDays),
            meterId: textOrNull(form.meterId),
            repeatUsage: numberOrNull(form.repeatUsage),
            remindUsage: numberOrNull(form.remindUsage),
            dueReading: numberOrNull(form.dueReading),
            doneReading:
              form.status === 'Complete'
                ? numberOrNull(form.doneReading)
                : null,
            renewal: form.renewal,
            ...(completingRenewal(form, original)
              ? form.notRenewing
                ? { notRenewing: true }
                : form.renewedTo !== ''
                  ? { renewedTo: dateFrom(form.renewedTo, null, timeZone) }
                  : {}
              : {}),
          },
        }
      : {}),
  };
}

// ---- task form ----

export interface TaskForm {
  name: string;
  status: Task['status'];
  dueDate: string;
  assignedTo: string;
  notes: string;
}

export const TASK_FIELDS: readonly FieldSpec[] = [
  { name: 'name', pattern: /\bname\b/i },
  { name: 'status', pattern: /\bstatus\b/i },
  { name: 'dueDate', pattern: /\bdue\b/i },
  { name: 'assignedTo', pattern: /assign/i },
  { name: 'notes', pattern: /\bnotes?\b/i },
];

// A new task starts on the signed-in person too; editing shows the stored
// value.
export function emptyTaskForm(settings: Settings): TaskForm {
  return {
    name: '',
    status: 'ToDo',
    dueDate: '',
    assignedTo: settings.currentAssignee?.key ?? '',
    notes: '',
  };
}

export function taskFormFrom(task: Task, timeZone: string): TaskForm {
  return {
    name: task.name,
    status: task.status,
    dueDate: toDateInput(task.dueDate, timeZone),
    assignedTo: task.assignedTo ?? '',
    notes: task.notes ?? '',
  };
}

export function validateTask(
  form: TaskForm,
  settings: Settings,
): FieldErrors<keyof TaskForm> {
  const errors: FieldErrors<keyof TaskForm> = {};
  if (form.name.trim() === '') {
    errors.name = 'Say what the task is.';
  } else if (tooLong(form.name, LIMITS.taskName)) {
    errors.name = `Keep the task to ${String(LIMITS.taskName)} characters.`;
  }
  if (
    form.assignedTo !== '' &&
    !assigneesOf(settings).some((person) => person.key === form.assignedTo)
  ) {
    errors.assignedTo = 'Choose someone from the list, or nobody.';
  }
  if (tooLong(form.notes, LIMITS.taskNotes)) {
    errors.notes = `Keep the note to ${String(LIMITS.taskNotes)} characters.`;
  }
  return errors;
}

export function taskRequestFrom(
  form: TaskForm,
  timeZone: string,
  original: Task | null,
): TaskRequest {
  return {
    name: form.name.trim(),
    status: form.status,
    dueDate: dateFrom(form.dueDate, original?.dueDate ?? null, timeZone),
    assignedTo: form.assignedTo === '' ? null : form.assignedTo,
    notes: textOrNull(form.notes),
  };
}

// ---- notes ----

export const NOTE_FIELDS: readonly FieldSpec[] = [
  { name: 'spentOn', pattern: /\bspent\b/i },
  { name: 'cost', pattern: /\bcost\b/i },
  { name: 'text', pattern: /\btext\b|\bnote\b/i },
];

export type NoteField = 'text' | 'cost' | 'spentOn';

// `cost` is the Cost field's text, checked only for those who can see money,
// like the budget. The text may be empty when the note has an attachment
// (`attachments` counts photos, PDFs and links).
export function validateNote(
  text: string,
  cost = '',
  attachments = 0,
): FieldErrors<NoteField> {
  const errors: FieldErrors<NoteField> = {};
  if (text.trim() === '' && attachments === 0) {
    errors.text = 'Write the note or add a photo, PDF or link before saving.';
  } else if (tooLong(text, LIMITS.noteText)) {
    errors.text = `Keep the note to ${String(LIMITS.noteText)} characters.`;
  }
  if (parseAmount(cost) === 'invalid') {
    errors.cost = 'Enter an amount, such as 450, or leave it empty.';
  }
  return errors;
}

// The note's cost as sent: empty means none, which clears it on an edit.
export function noteCostFrom(text: string): number | null {
  return amountOrNull(text);
}

export function noteCostText(
  value: number | string | null | undefined,
): string {
  return moneyText(value);
}

// The spent-on date input's value: the stored day, else the recorded day, and
// today for a new note (`stored` null and `recordedAt` null).
export function noteSpentOnText(
  stored: string | null | undefined,
  recordedAt: string | null,
  timeZone: string,
  today = '',
): string {
  const day = stored ?? recordedAt;
  return day === null ? today : toDateInput(day, timeZone);
}

// The spent-on date as sent: none without a cost or a date; a day left as it
// was keeps the stored instant (or none, when it only showed the recorded day).
export function noteSpentOnFrom(
  value: string,
  cost: string,
  original: { spentOn?: string | null; recordedAt: string } | null,
  timeZone: string,
): string | null {
  if (noteCostFrom(cost) === null || value.trim() === '') {
    return null;
  }
  if (original !== null) {
    const shown = noteSpentOnText(
      original.spentOn,
      original.recordedAt,
      timeZone,
    );
    if (value === shown) {
      return original.spentOn ?? null;
    }
  }
  return fromDateInput(value, timeZone);
}

// Notes edited after they were written say so; a second's grace covers the
// create stamp itself.
export function wasEdited(note: Note): boolean {
  return Date.parse(note.updatedAt) - Date.parse(note.recordedAt) > 1000;
}
