/*
 * Module Name
 *
 *      TaskForm.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      Add or edit a task (Editor and Owner); assignees come from the logbook
 *      settings.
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
  TASK_FIELDS,
  emptyTaskForm,
  taskFormFrom,
  taskRequestFrom,
  validateTask,
  type FailureView,
  type FieldErrors,
  type TaskForm,
} from '../data/forms';
import type { LogbookApi, Settings, Task } from '../data/logbook-api';
import { TASK_STATUS_LABELS, assigneesOf } from '../data/model';
import { clearDraft, loadDraft, writeFailure } from '../data/session';

interface Props {
  api: LogbookApi;
  settings: Settings;
  timeZone: string;
  projectId: string;
  task: Task | null;
  onSaved: (task: Task) => void;
  onClose: () => void;
  onReload: () => void;
}

export function TaskFormDialog(props: Props) {
  const {
    api,
    settings,
    timeZone,
    projectId,
    task,
    onSaved,
    onClose,
    onReload,
  } = props;
  const draftKey = `task:${projectId}:${task?.id ?? 'new'}`;
  const [form, setForm] = useState<TaskForm>(() => {
    const blank =
      task === null ? emptyTaskForm(settings) : taskFormFrom(task, timeZone);
    const draft = loadDraft(draftKey);
    return typeof draft === 'object' && draft !== null
      ? { ...blank, ...(draft as Partial<TaskForm>) }
      : blank;
  });
  const [errors, setErrors] = useState<FieldErrors<keyof TaskForm>>({});
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  const formRef = useRef<HTMLFormElement>(null);

  // A stored assignee who has left stays choosable, so saving other changes
  // keeps them.
  const keptKey = task?.assignedTo ?? null;
  const kept =
    keptKey !== null &&
    !assigneesOf(settings).some((person) => person.key === keptKey)
      ? {
          key: keptKey,
          name: `${task?.assignedToName ?? 'Former member'}${task?.assignedToFormer === true ? ' (former)' : ''}`,
        }
      : null;

  const set = <K extends keyof TaskForm>(key: K, value: TaskForm[K]) => {
    setForm((current) => ({ ...current, [key]: value }));
  };

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    const found = validateTask(form, settings);
    setErrors(found);
    setFailure(null);
    if (Object.keys(found).length > 0) {
      requestAnimationFrame(() => {
        focusFirstError(formRef.current);
      });
      return;
    }
    setBusy(true);
    const body = taskRequestFrom(form, timeZone, task);
    const result =
      task === null
        ? await api.createTask(projectId, body)
        : await api.updateTask(projectId, task.id, task.etag, body);
    setBusy(false);
    if (result.ok) {
      clearDraft(draftKey);
      onSaved(result.data);
      return;
    }
    const view = writeFailure(result, TASK_FIELDS, {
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
    key: keyof TaskForm,
    describedBy: string | undefined,
    invalid: boolean,
  ) => ({
    id: `tf-${key}`,
    name: key,
    value: form[key],
    'aria-invalid': invalid,
    ...(describedBy === undefined ? {} : { 'aria-describedby': describedBy }),
  });

  return (
    <Modal
      title={task === null ? 'Add task' : 'Edit task'}
      onClose={onClose}
      className="lb-form-dialog"
    >
      <form
        ref={formRef}
        noValidate
        onSubmit={(event) => void submit(event)}
        className="lb-form"
      >
        <Field id="tf-name" label="Task" error={errors.name}>
          {(describedBy, invalid) => (
            <input
              type="text"
              required
              autoComplete="off"
              {...input('name', describedBy, invalid)}
              onChange={(event) => {
                set('name', event.target.value);
              }}
            />
          )}
        </Field>
        <div className="lb-form-row">
          <Field id="tf-status" label="Status" error={errors.status}>
            {(describedBy, invalid) => (
              <select
                {...input('status', describedBy, invalid)}
                onChange={(event) => {
                  set('status', event.target.value as TaskForm['status']);
                }}
              >
                {settings.taskStatuses.map((status) => (
                  <option key={status} value={status}>
                    {TASK_STATUS_LABELS[status]}
                  </option>
                ))}
              </select>
            )}
          </Field>
          <Field
            id="tf-assignedTo"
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
          <Field id="tf-dueDate" label="Due (optional)" error={errors.dueDate}>
            {(describedBy, invalid) => (
              <input
                type="date"
                {...input('dueDate', describedBy, invalid)}
                onChange={(event) => {
                  set('dueDate', event.target.value);
                }}
              />
            )}
          </Field>
        </div>
        <Field
          id="tf-notes"
          label="Note (optional)"
          help="One short note. The project’s history goes in its notes log."
          error={errors.notes}
        >
          {(describedBy, invalid) => (
            <textarea
              rows={2}
              {...input('notes', describedBy, invalid)}
              onChange={(event) => {
                set('notes', event.target.value);
              }}
            />
          )}
        </Field>
        <FailureNote failure={failure} onReload={onReload} />
        <div className="lb-actions">
          <button type="submit" className="lb-btn lb-primary" disabled={busy}>
            {busy ? 'Saving…' : task === null ? 'Add task' : 'Save task'}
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
  projectId: string;
  task: Task;
  onDeleted: () => void;
  onClose: () => void;
  onReload: () => void;
}

export function DeleteTaskDialog({
  api,
  projectId,
  task,
  onDeleted,
  onClose,
  onReload,
}: DeleteProps) {
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<FailureView | null>(null);
  const confirm = async () => {
    setBusy(true);
    const result = await api.deleteTask(projectId, task.id, task.etag);
    setBusy(false);
    if (result.ok) {
      onDeleted();
      return;
    }
    setFailure(writeFailure(result));
  };
  return (
    <ConfirmDialog
      title="Delete task"
      body={`Delete the task “${task.name}”? This can’t be undone.`}
      confirmLabel="Delete task"
      busy={busy}
      failure={failure}
      onConfirm={() => void confirm()}
      onCancel={onClose}
      onReload={onReload}
    />
  );
}
