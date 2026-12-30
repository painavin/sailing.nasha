/*
 * Module Name
 *
 *      ProjectForm.tsx
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      Create or edit a project (Editor and Owner). Sends If-Match on edits;
 *      money only for those who see it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useRef, useState, type ReactNode, type SubmitEvent } from 'react';
import { ConfirmDialog, FailureNote, Modal } from './Dialogs';
import { Field, focusFirstError } from './Field';
import { meterLine, useMeters, type MeterState } from './use-meters';
import {
  PROJECT_FIELDS,
  completingRenewal,
  emptyProjectForm,
  renewalDateFor,
  projectFormFrom,
  projectRequestFrom,
  validateProject,
  type FailureView,
  type FieldErrors,
  type ProjectForm,
  type TextField,
} from '../data/forms';
import {
  toNumber,
  type LogbookApi,
  type Project,
  type ProjectKind,
  type Settings,
} from '../data/logbook-api';
import { kindOf, statusLabel, wordsFor } from '../data/kind';
import { todayOnBoat } from '../data/time';
import {
  PRIORITY_LABELS,
  assigneesOf,
  formatMoney,
  projectAssigneeName,
} from '../data/model';
import { clearDraft, loadDraft, writeFailure } from '../data/session';

const MORE_KEYS: (keyof ProjectForm)[] = [
  'description',
  'startDate',
  'completedDate',
  'blockedReason',
];
const METER_KEYS: (keyof ProjectForm)[] = [
  'meterId',
  'dueReading',
  'repeatUsage',
  'remindUsage',
  'doneReading',
];

interface Props {
  api: LogbookApi;
  settings: Settings;
  timeZone: string;
  project: Project | null;
  // What a new one is; an existing one keeps the kind it has.
  kind?: ProjectKind;
  onSaved: (project: Project) => void;
  onClose: () => void;
  onReload: () => void;
  // The meters to choose from; asked from Readings when not given.
  meters?: MeterState;
}

export function ProjectFormDialog({
  api,
  settings,
  timeZone,
  project,
  kind: newKind = 'Project',
  onSaved,
  onClose,
  onReload,
  meters,
}: Props) {
  const kind = project === null ? newKind : kindOf(project);
  const job = kind === 'Maintenance';
  const words = wordsFor(kind);
  const draftKey = `${job ? 'job' : 'project'}:${project?.id ?? 'new'}`;
  // A save refused by an ended sign-in kept the form; it comes back here after
  // signing in.
  const [form, setForm] = useState<ProjectForm>(() => {
    const base =
      project === null
        ? emptyProjectForm(settings)
        : projectFormFrom(project, timeZone);
    // A job's reminder starts at the default; clearing it uses the default.
    const blank =
      job &&
      base.remindDays === '' &&
      settings.maintenanceRemindDays !== undefined
        ? {
            ...base,
            remindDays: String(toNumber(settings.maintenanceRemindDays)),
          }
        : base;
    const draft = loadDraft(draftKey);
    return typeof draft === 'object' && draft !== null
      ? { ...blank, ...(draft as Partial<ProjectForm>) }
      : blank;
  });
  const [errors, setErrors] = useState<FieldErrors<keyof ProjectForm>>({});
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  // Groups open when they hold a value (or, after a save, an error).
  const [moreOpen, setMoreOpen] = useState(
    () =>
      form.description !== '' ||
      form.startDate !== '' ||
      form.completedDate !== '' ||
      form.blockedReason !== '' ||
      (job && form.status !== 'Planned' && project !== null),
  );
  const [meterOpen, setMeterOpen] = useState(
    () =>
      form.meterId !== '' ||
      form.dueReading !== '' ||
      form.repeatUsage !== '' ||
      form.remindUsage !== '',
  );
  const formRef = useRef<HTMLFormElement>(null);
  const money = settings.canSeeMoney;
  // A stored assignee who has left the list stays choosable, so saving other
  // changes keeps them.
  const storedKey = project?.assignedTo ?? null;
  const kept =
    project !== null &&
    storedKey !== null &&
    !assigneesOf(settings).some((person) => person.key === storedKey)
      ? {
          key: storedKey,
          name: `${projectAssigneeName(settings, project) ?? 'Former member'}${project.assignedToFormer === true ? ' (former)' : ''}`,
        }
      : null;

  const set = <K extends keyof ProjectForm>(key: K, value: ProjectForm[K]) => {
    setForm((current) => ({ ...current, [key]: value }));
  };

  // A field with an error inside a closed group opens it, so it can be seen.
  const revealErrors = (found: FieldErrors<keyof ProjectForm>) => {
    const has = (keys: (keyof ProjectForm)[]) =>
      keys.some((key) => found[key] !== undefined);
    if (has(job ? [...MORE_KEYS, 'status'] : MORE_KEYS)) {
      setMoreOpen(true);
    }
    if (has(METER_KEYS)) {
      setMeterOpen(true);
    }
  };

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    const found = validateProject(
      form,
      money,
      { settings, unchanged: project?.assignedTo ?? null },
      kind,
    );
    setErrors(found);
    revealErrors(found);
    setFailure(null);
    if (Object.keys(found).length > 0) {
      requestAnimationFrame(() => {
        focusFirstError(formRef.current);
      });
      return;
    }
    setBusy(true);
    const body = projectRequestFrom(form, {
      timeZone,
      canSeeMoney: money,
      original: project,
      kind,
    });
    const result =
      project === null
        ? await api.createProject(body)
        : await api.updateProject(project.id, project.etag, body);
    setBusy(false);
    if (result.ok) {
      clearDraft(draftKey);
      onSaved(result.data);
      return;
    }
    const view = writeFailure(result, PROJECT_FIELDS, {
      key: draftKey,
      value: form,
    });
    setErrors(view.fieldErrors);
    revealErrors(view.fieldErrors);
    setFailure(view);
    requestAnimationFrame(() => {
      focusFirstError(formRef.current);
    });
  };

  const input = (
    key: TextField,
    describedBy: string | undefined,
    invalid: boolean,
  ) => ({
    id: `pf-${key}`,
    name: key,
    value: form[key],
    'aria-invalid': invalid,
    ...(describedBy === undefined ? {} : { 'aria-describedby': describedBy }),
  });

  const statusField = (
    <Field id="pf-status" label="Status" error={errors.status}>
      {(describedBy, invalid) => (
        <select
          {...input('status', describedBy, invalid)}
          onChange={(event) => {
            const status = event.target.value as ProjectForm['status'];
            setForm((current) => ({
              ...current,
              status,
              // Completing a job is dated today unless a date is set.
              completedDate:
                job && status === 'Complete' && current.completedDate === ''
                  ? todayOnBoat(new Date(), timeZone)
                  : current.completedDate,
              // A renewal's new date starts as the old due date plus its
              // repeat days.
              renewedTo:
                job &&
                status === 'Complete' &&
                current.renewal &&
                current.renewedTo === ''
                  ? renewalDateFor(current)
                  : current.renewedTo,
            }));
          }}
        >
          {settings.projectStatuses.map((status) => (
            <option key={status} value={status}>
              {statusLabel(status, kind)}
            </option>
          ))}
        </select>
      )}
    </Field>
  );
  const blockedField = form.status === 'Blocked' && (
    <Field
      id="pf-blockedReason"
      label="Blocked because"
      help={`Required while the ${words.one} is Blocked: waiting for parts, a rigger, the weather…`}
      error={errors.blockedReason}
    >
      {(describedBy, invalid) => (
        <input
          type="text"
          required
          {...input('blockedReason', describedBy, invalid)}
          onChange={(event) => {
            set('blockedReason', event.target.value);
          }}
        />
      )}
    </Field>
  );
  const dateField = (key: DateKey, label: string, help?: string) => (
    <Field
      key={key}
      id={`pf-${key}`}
      label={label}
      error={errors[key]}
      {...(help === undefined ? {} : { help })}
    >
      {(describedBy, invalid) => (
        <input
          type="date"
          {...input(key, describedBy, invalid)}
          onChange={(event) => {
            set(key, event.target.value);
          }}
        />
      )}
    </Field>
  );
  const dueField = dateField(
    'dueDate',
    job ? 'Due' : 'Due (optional)',
    job && form.repeatDays !== ''
      ? 'Leave empty to use the repeat rule.'
      : undefined,
  );
  const descriptionField = (
    <Field id="pf-description" label="Description" error={errors.description}>
      {(describedBy, invalid) => (
        <textarea
          rows={3}
          {...input('description', describedBy, invalid)}
          onChange={(event) => {
            set('description', event.target.value);
          }}
        />
      )}
    </Field>
  );

  return (
    <Modal
      title={
        project === null
          ? job
            ? 'New job'
            : 'New project'
          : `Edit ${words.one}`
      }
      onClose={onClose}
      className="lb-form-dialog"
    >
      <form
        ref={formRef}
        noValidate
        onSubmit={(event) => void submit(event)}
        className="lb-form"
      >
        <Field id="pf-title" label="Title" error={errors.title}>
          {(describedBy, invalid) => (
            <input
              type="text"
              required
              autoComplete="off"
              {...input('title', describedBy, invalid)}
              onChange={(event) => {
                set('title', event.target.value);
              }}
            />
          )}
        </Field>
        <div className="lb-form-row">
          <Field id="pf-category" label="Category" error={errors.category}>
            {(describedBy, invalid) => (
              <select
                {...input('category', describedBy, invalid)}
                onChange={(event) => {
                  set('category', event.target.value);
                }}
              >
                {settings.categories.map((category) => (
                  <option key={category} value={category}>
                    {category}
                  </option>
                ))}
              </select>
            )}
          </Field>
          <Field id="pf-priority" label="Priority" error={errors.priority}>
            {(describedBy, invalid) => (
              <select
                {...input('priority', describedBy, invalid)}
                onChange={(event) => {
                  set(
                    'priority',
                    event.target.value as ProjectForm['priority'],
                  );
                }}
              >
                {settings.priorities.map((priority) => (
                  <option key={priority} value={priority}>
                    {PRIORITY_LABELS[priority]}
                  </option>
                ))}
              </select>
            )}
          </Field>
          {!job && statusField}
        </div>
        <div className="lb-form-row">
          <Field
            id="pf-assignedTo"
            label="Assigned to"
            error={errors.assignedTo}
          >
            {(describedBy, invalid) => (
              <select
                {...input('assignedTo', describedBy, invalid)}
                onChange={(event) => {
                  set('assignedTo', event.target.value);
                }}
              >
                <option value="">Nobody yet</option>
                {kept !== null && <option value={kept.key}>{kept.name}</option>}
                {assigneesOf(settings).map((person) => (
                  <option key={person.key} value={person.key}>
                    {person.name}
                  </option>
                ))}
              </select>
            )}
          </Field>
          {job ? (
            dueField
          ) : money ? (
            <Field id="pf-budget" label="Budget (USD)" error={errors.budget}>
              {(describedBy, invalid) => (
                <input
                  type="text"
                  inputMode="decimal"
                  autoComplete="off"
                  {...input('budget', describedBy, invalid)}
                  onChange={(event) => {
                    set('budget', event.target.value);
                  }}
                />
              )}
            </Field>
          ) : null}
        </div>
        {money && !job && project !== null && (
          <p className="lb-help" id="pf-spent">
            Spent so far:{' '}
            {formatMoney(
              toNumber(project.money?.spent),
              project.money?.currency ?? 'USD',
            )}
            . This is the total of the notes’ costs; add a cost to a note to
            change it.
          </p>
        )}
        {job ? (
          <JobFields
            form={form}
            errors={errors}
            input={input}
            set={set}
            completingRenewal={completingRenewal(form, project)}
            meterOpen={meterOpen}
            onMeterOpen={setMeterOpen}
            {...(meters === undefined ? {} : { meters })}
          />
        ) : (
          <>
            {dueField}
            {blockedField}
          </>
        )}
        <Disclosure
          id="pf-more"
          label="More details"
          open={moreOpen}
          onToggle={setMoreOpen}
        >
          {descriptionField}
          {job && statusField}
          <div className="lb-form-row">
            {dateField('startDate', 'Started')}
            {dateField('completedDate', job ? 'Date done' : 'Finished')}
          </div>
          {job && blockedField}
          <p className="lb-help">
            Dates are the boat’s local dates. The created date is set
            automatically.
          </p>
        </Disclosure>
        <FailureNote failure={failure} onReload={onReload} />
        <div className="lb-actions">
          <button type="submit" className="lb-btn lb-primary" disabled={busy}>
            {busy
              ? 'Saving…'
              : project === null
                ? `Create ${words.one}`
                : 'Save changes'}
          </button>
          <button
            type="button"
            className="lb-btn"
            onClick={() => {
              clearDraft(draftKey);
              onClose();
            }}
          >
            Cancel
          </button>
        </div>
      </form>
    </Modal>
  );
}

type DateKey = 'startDate' | 'dueDate' | 'completedDate';

interface DisclosureProps {
  id: string;
  label: string;
  open: boolean;
  onToggle: (open: boolean) => void;
  children: ReactNode;
}

// A text button that shows or hides a group; a closed group stays in the
// page (hidden) so its fields keep their ids.
function Disclosure({ id, label, open, onToggle, children }: DisclosureProps) {
  return (
    <div className="lb-disclosure">
      <button
        type="button"
        className="lb-linkbtn"
        aria-expanded={open}
        aria-controls={id}
        onClick={() => {
          onToggle(!open);
        }}
      >
        {label}
      </button>
      <div id={id} className="lb-form" hidden={!open}>
        {children}
      </div>
    </div>
  );
}

interface JobFieldsProps {
  form: ProjectForm;
  errors: FieldErrors<keyof ProjectForm>;
  input: (
    key: TextField,
    describedBy: string | undefined,
    invalid: boolean,
  ) => Record<string, unknown>;
  set: <K extends keyof ProjectForm>(key: K, value: ProjectForm[K]) => void;
  meterOpen: boolean;
  onMeterOpen: (open: boolean) => void;
  meters?: MeterState;
  completingRenewal: boolean;
}

// The repeat rule by days, and by a meter when the boat has one.
function JobFields({
  form,
  errors,
  input,
  set,
  meterOpen,
  onMeterOpen,
  meters: given,
  completingRenewal: asksNewDate,
}: JobFieldsProps) {
  const fetched = useMeters(given === undefined);
  const state = given ?? fetched;
  const [loadedAt] = useState(() => Date.now());
  const meters = state.phase === 'ready' ? state.series : [];
  const chosen = meters.find((row) => row.id === form.meterId);
  const showMeter = meters.length > 0 || form.meterId !== '';
  const numeric = (
    key: 'repeatDays' | 'remindDays' | 'repeatUsage' | 'remindUsage',
    label: string,
    help?: string,
  ) => (
    <Field
      id={`pf-${key}`}
      label={label}
      error={errors[key]}
      {...(help === undefined ? {} : { help })}
    >
      {(describedBy, invalid) => (
        <input
          type="text"
          inputMode="decimal"
          autoComplete="off"
          {...input(key, describedBy, invalid)}
          onChange={(event) => {
            set(key, event.target.value);
          }}
        />
      )}
    </Field>
  );
  return (
    <>
      <div role="group" aria-label="Repeat" className="lb-form">
        <div className="lb-form-row">
          {numeric('repeatDays', 'Repeat every (days)')}
          {numeric('remindDays', 'Remind me before (days)')}
        </div>
        <label className="lb-checkline">
          <input
            type="checkbox"
            name="renewal"
            checked={form.renewal}
            onChange={(event) => {
              set('renewal', event.target.checked);
            }}
          />
          This is a renewal (the next one counts from the due date)
        </label>
        {asksNewDate && (
          <div className="lb-form-row">
            {!form.notRenewing && (
              <Field
                id="pf-renewedTo"
                label="New date"
                error={errors.renewedTo}
              >
                {(describedBy, invalid) => (
                  <input
                    type="date"
                    {...input('renewedTo', describedBy, invalid)}
                    onChange={(event) => {
                      set('renewedTo', event.target.value);
                    }}
                  />
                )}
              </Field>
            )}
            <label className="lb-checkline">
              <input
                type="checkbox"
                name="notRenewing"
                checked={form.notRenewing}
                onChange={(event) => {
                  set('notRenewing', event.target.checked);
                }}
              />
              Not renewing
            </label>
          </div>
        )}
        <p className="lb-help">
          Leave the repeat empty and the job does not repeat. Completing or
          skipping a job adds the next one.
        </p>
      </div>
      {showMeter && (
        <Disclosure
          id="pf-meter-group"
          label="Repeat by a meter"
          open={meterOpen}
          onToggle={onMeterOpen}
        >
          <div className="lb-form-row">
            <Field
              id="pf-meterId"
              label="Meter"
              error={errors.meterId}
              {...(chosen === undefined
                ? {}
                : { help: meterLine(chosen, loadedAt) })}
            >
              {(describedBy, invalid) => (
                <select
                  {...input('meterId', describedBy, invalid)}
                  onChange={(event) => {
                    set('meterId', event.target.value);
                  }}
                >
                  <option value="">No meter</option>
                  {meters.map((meter) => (
                    <option key={meter.id} value={meter.id}>
                      {meter.name} ({meter.unit})
                    </option>
                  ))}
                </select>
              )}
            </Field>
            <Field
              id="pf-dueReading"
              label="Due at reading"
              error={errors.dueReading}
            >
              {(describedBy, invalid) => (
                <input
                  type="text"
                  inputMode="decimal"
                  autoComplete="off"
                  {...input('dueReading', describedBy, invalid)}
                  onChange={(event) => {
                    set('dueReading', event.target.value);
                  }}
                />
              )}
            </Field>
          </div>
          <div className="lb-form-row">
            {numeric('repeatUsage', 'Repeat every (units)')}
            {numeric('remindUsage', 'Remind me before (units)')}
          </div>
          {form.status === 'Complete' && form.meterId !== '' && (
            <Field
              id="pf-doneReading"
              label="Meter reading when done"
              error={errors.doneReading}
            >
              {(describedBy, invalid) => (
                <input
                  type="text"
                  inputMode="decimal"
                  autoComplete="off"
                  {...input('doneReading', describedBy, invalid)}
                  onChange={(event) => {
                    set('doneReading', event.target.value);
                  }}
                />
              )}
            </Field>
          )}
        </Disclosure>
      )}
    </>
  );
}

interface DeleteProps {
  api: LogbookApi;
  project: Project;
  onDeleted: () => void;
  onClose: () => void;
  onReload: () => void;
}

export function DeleteProjectDialog({
  api,
  project,
  onDeleted,
  onClose,
  onReload,
}: DeleteProps) {
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<FailureView | null>(null);
  const confirm = async () => {
    setBusy(true);
    const result = await api.deleteProject(project.id, project.etag);
    setBusy(false);
    if (result.ok) {
      onDeleted();
      return;
    }
    setFailure(writeFailure(result));
  };
  return (
    <ConfirmDialog
      title={`Delete ${wordsFor(kindOf(project)).one}`}
      body={`Delete “${project.title}” with all its tasks and notes? This can’t be undone.`}
      confirmLabel={`Delete ${wordsFor(kindOf(project)).one}`}
      busy={busy}
      failure={failure}
      onConfirm={() => void confirm()}
      onCancel={onClose}
      onReload={onReload}
    />
  );
}
