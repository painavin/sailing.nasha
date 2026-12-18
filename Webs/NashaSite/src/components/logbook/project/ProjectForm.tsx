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
import { useRef, useState, type SubmitEvent } from 'react';
import { ConfirmDialog, FailureNote, Modal } from './Dialogs';
import { Field, focusFirstError } from './Field';
import {
  PROJECT_FIELDS,
  emptyProjectForm,
  projectFormFrom,
  projectRequestFrom,
  validateProject,
  type FailureView,
  type FieldErrors,
  type ProjectForm,
} from '../data/forms';
import {
  toNumber,
  type LogbookApi,
  type Project,
  type Settings,
} from '../data/logbook-api';
import {
  PRIORITY_LABELS,
  STATUS_LABELS,
  assigneesOf,
  formatMoney,
  projectAssigneeName,
} from '../data/model';
import { clearDraft, loadDraft, writeFailure } from '../data/session';

interface Props {
  api: LogbookApi;
  settings: Settings;
  timeZone: string;
  project: Project | null;
  onSaved: (project: Project) => void;
  onClose: () => void;
  onReload: () => void;
}

export function ProjectFormDialog({
  api,
  settings,
  timeZone,
  project,
  onSaved,
  onClose,
  onReload,
}: Props) {
  const draftKey = `project:${project?.id ?? 'new'}`;
  // A save refused by an ended sign-in kept the form; it comes back here after
  // signing in.
  const [form, setForm] = useState<ProjectForm>(() => {
    const blank =
      project === null
        ? emptyProjectForm(settings)
        : projectFormFrom(project, timeZone);
    const draft = loadDraft(draftKey);
    return typeof draft === 'object' && draft !== null
      ? { ...blank, ...(draft as Partial<ProjectForm>) }
      : blank;
  });
  const [errors, setErrors] = useState<FieldErrors<keyof ProjectForm>>({});
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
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

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    const found = validateProject(form, money, {
      settings,
      unchanged: project?.assignedTo ?? null,
    });
    setErrors(found);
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
    setFailure(view);
    requestAnimationFrame(() => {
      focusFirstError(formRef.current);
    });
  };

  const input = (
    key: keyof ProjectForm,
    describedBy: string | undefined,
    invalid: boolean,
  ) => ({
    id: `pf-${key}`,
    name: key,
    value: form[key],
    'aria-invalid': invalid,
    ...(describedBy === undefined ? {} : { 'aria-describedby': describedBy }),
  });

  return (
    <Modal
      title={project === null ? 'New project' : 'Edit project'}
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
          <Field id="pf-status" label="Status" error={errors.status}>
            {(describedBy, invalid) => (
              <select
                {...input('status', describedBy, invalid)}
                onChange={(event) => {
                  set('status', event.target.value as ProjectForm['status']);
                }}
              >
                {settings.projectStatuses.map((status) => (
                  <option key={status} value={status}>
                    {STATUS_LABELS[status]}
                  </option>
                ))}
              </select>
            )}
          </Field>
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
          {money && (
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
          )}
        </div>
        {money && project !== null && (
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
        {form.status === 'Blocked' && (
          <Field
            id="pf-blockedReason"
            label="Blocked because"
            help="Required while the project is Blocked: waiting for parts, a rigger, the weather…"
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
        )}
        <Field
          id="pf-description"
          label="Description"
          error={errors.description}
        >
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
        <div className="lb-form-row">
          {(
            [
              ['startDate', 'Started'],
              ['dueDate', 'Due (optional)'],
              ['completedDate', 'Finished'],
            ] as const
          ).map(([key, label]) => (
            <Field key={key} id={`pf-${key}`} label={label} error={errors[key]}>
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
          ))}
        </div>
        <p className="lb-help">
          Dates are the boat’s local dates. The created date is set
          automatically.
        </p>
        <FailureNote failure={failure} onReload={onReload} />
        <div className="lb-actions">
          <button type="submit" className="lb-btn lb-primary" disabled={busy}>
            {busy
              ? 'Saving…'
              : project === null
                ? 'Create project'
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
      title="Delete project"
      body={`Delete “${project.title}” with all its tasks and notes? This can’t be undone.`}
      confirmLabel="Delete project"
      busy={busy}
      failure={failure}
      onConfirm={() => void confirm()}
      onCancel={onClose}
      onReload={onReload}
    />
  );
}
