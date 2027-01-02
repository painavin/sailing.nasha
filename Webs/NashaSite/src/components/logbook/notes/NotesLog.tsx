/*
 * Module Name
 *
 *      NotesLog.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/logbook/logbook.md section 4
 *
 * Abstract
 *
 *      The project's notes log: newest first, the latest few with the rest one
 *      click away, Add, Edit and Delete for Editor and Owner, and the note's
 *      photos, PDFs and links.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  useEffect,
  useRef,
  useState,
  type RefObject,
  type SubmitEvent,
} from 'react';
import { ConfirmDialog, FailureNote } from '../project/Dialogs';
import {
  NOTE_FIELDS,
  noteCostFrom,
  noteCostText,
  noteSpentOnFrom,
  noteSpentOnText,
  validateNote,
  wasEdited,
  type FailureView,
  type FieldErrors,
  type NoteField,
} from '../data/forms';
import { Icon } from '../project/Icons';
import { LinkedText } from './LinkedText';
import { NoteAttachments } from './NoteAttachments';
import { isLinkAttachment } from './links';
import { editButtonIdOf } from './AttachmentTextDialog';
import { AttachList, AttachMenu, useAttachItems } from '../attach/AttachPanel';
import { mediaLimitsOf } from '../attach/limits';
import {
  existingItems,
  attachmentsToRemove,
  attachmentsToSend,
  saveProblem,
  validateLinkItems,
  countOf,
  type AttachItem,
  type LinkErrors,
} from '../attach/attach';
import { finishAttachments } from '../attach/attach-run';
import type { LogbookApi, Note, Settings } from '../data/logbook-api';
import { toNumber } from '../data/logbook-api';
import {
  assigneeTone,
  assigneesOf,
  formatMoney,
  plural,
  visibleNote,
} from '../data/model';
import { Who } from '../project/Parts';
import { clearDraft, loadDraft, writeFailure } from '../data/session';
import {
  agoText,
  boatDay,
  formatFullDay,
  formatStamp,
  todayOnBoat,
} from '../data/time';

interface NotesProps {
  api: LogbookApi;
  settings: Settings;
  timeZone: string;
  now: Date;
  // A reload is on its way: edits wait for it.
  busy?: boolean;
  projectId: string;
  projectTitle: string;
  latestNotes: readonly Note[];
  notesTotal: number;
  allNotes: readonly Note[] | null;
  loadingOlder: boolean;
  onShowOlder: () => void;
  onHideOlder: () => void;
  onChanged: (focusNoteId: string | null) => void;
  // A caption or title was saved: reload, then focus the element with this id.
  onAttachmentChanged: (focusId: string) => void;
  onReload: () => void;
}

export function noteDomId(noteId: string): string {
  return `note-${noteId}`;
}

export const NOTES_HEADING_ID = 'lb-notes-h';

function editButtonId(noteId: string): string {
  return `lb-note-edit-${noteId}`;
}

// After a form closes, focus goes back to the button that opened it (once it's
// drawn again).
function focusSoon(id: string): void {
  requestAnimationFrame(() => {
    document.getElementById(id)?.focus();
  });
}

const hasLinkErrors = (found: LinkErrors) =>
  found.total !== undefined || Object.keys(found.rows).length > 0;

// The form hasn't redrawn yet, so find the field by its id: the first bad row's
// address (or title), else the Attach button.
function focusLinkError(idPrefix: string, found: LinkErrors) {
  const [key, rowErrors] = Object.entries(found.rows)[0] ?? [];
  const target =
    key === undefined
      ? `${idPrefix}-button`
      : `${idPrefix}-${rowErrors?.url === undefined ? 'title' : 'url'}-${key}`;
  document.getElementById(target)?.focus();
}

const composeDraftKey = (projectId: string) => `note:new:${projectId}`;
const editDraftKey = (noteId: string) => `note:${noteId}`;

interface NoteDraft {
  text: string;
  cost: string;
  spentOn: string;
  restored: boolean;
}

// A draft is the text, the cost's text and the spent-on day; older drafts were
// the text alone.
function draftOf(
  key: string,
  text: string,
  cost: string,
  spentOn: string,
): NoteDraft {
  const draft = loadDraft(key);
  if (typeof draft === 'string') {
    return { text: draft, cost, spentOn, restored: true };
  }
  if (typeof draft === 'object' && draft !== null) {
    const saved = draft as {
      text?: unknown;
      cost?: unknown;
      spentOn?: unknown;
    };
    return {
      text: typeof saved.text === 'string' ? saved.text : text,
      cost: typeof saved.cost === 'string' ? saved.cost : cost,
      spentOn: typeof saved.spentOn === 'string' ? saved.spentOn : spentOn,
      restored: true,
    };
  }
  return { text, cost, spentOn, restored: false };
}

// The assignee whose name the API gave as the author, for the avatar colour.
function authorTone(settings: Settings, name: string): number {
  const person = assigneesOf(settings).find((item) => item.name === name);
  return assigneeTone(settings, person?.key ?? null);
}

export function NotesLog(props: NotesProps) {
  const { settings, notesTotal, latestNotes, allNotes, busy = false } = props;
  const canEdit = settings.canEdit;
  const [composing, setComposing] = useState(false);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [deleting, setDeleting] = useState<Note | null>(null);

  const expanded = allNotes !== null;
  // Receipts and invoices are dropped here too, whatever the API sent.
  const shown = (expanded ? allNotes : latestNotes).map((note) =>
    visibleNote(note, settings.canSeeMoney),
  );
  const olderCount = Math.max(0, notesTotal - latestNotes.length);

  return (
    <section className="lb-panel" aria-labelledby={NOTES_HEADING_ID}>
      <div className="lb-panel-head">
        <h2 id={NOTES_HEADING_ID} tabIndex={-1}>
          Notes
        </h2>
        <span className="lb-count">
          {notesTotal === 1 ? '1 entry' : `${String(notesTotal)} entries`},
          newest first
        </span>
        {canEdit && (
          <button
            type="button"
            id="lb-add-note"
            className="lb-btn lb-small"
            aria-expanded={composing}
            aria-controls="lb-compose"
            disabled={busy}
            onClick={() => {
              setComposing((open) => !open);
            }}
          >
            <Icon name="plus" /> Add note
          </button>
        )}
      </div>
      {canEdit && composing && (
        <Compose
          {...props}
          onDone={(noteId) => {
            setComposing(false);
            if (noteId === null) {
              focusSoon('lb-add-note');
            } else {
              props.onChanged(noteId);
            }
          }}
        />
      )}
      <ol className="lb-log" id="lb-log">
        {shown.length === 0 && (
          <li className="lb-entry lb-muted">No notes yet.</li>
        )}
        {shown.map((note) => (
          <li key={note.id}>
            {editingId === note.id ? (
              <EditNote
                {...props}
                note={note}
                onDone={(saved) => {
                  setEditingId(null);
                  if (saved) {
                    props.onChanged(note.id);
                  } else {
                    focusSoon(editButtonId(note.id));
                  }
                }}
              />
            ) : (
              <NoteEntry
                note={note}
                settings={settings}
                timeZone={props.timeZone}
                now={props.now}
                busy={busy}
                api={props.api}
                projectId={props.projectId}
                projectTitle={props.projectTitle}
                onEdit={() => {
                  setEditingId(note.id);
                }}
                onDelete={() => {
                  setDeleting(note);
                }}
                onAttachmentChanged={props.onAttachmentChanged}
              />
            )}
          </li>
        ))}
      </ol>
      {(olderCount > 0 || expanded) && (
        <div className="lb-older">
          <button
            type="button"
            className="lb-linkbtn"
            aria-expanded={expanded}
            aria-controls="lb-log"
            disabled={props.loadingOlder}
            onClick={expanded ? props.onHideOlder : props.onShowOlder}
          >
            {props.loadingOlder
              ? 'Loading older notes…'
              : expanded
                ? 'Show only the latest notes'
                : `Show ${plural(olderCount, 'older note')}`}
          </button>
        </div>
      )}
      {deleting !== null && (
        <DeleteNote
          {...props}
          note={deleting}
          onDone={(deleted) => {
            setDeleting(null);
            if (deleted) {
              props.onChanged(null);
            }
          }}
        />
      )}
    </section>
  );
}

interface EntryProps {
  note: Note;
  settings: Settings;
  timeZone: string;
  now: Date;
  busy?: boolean;
  api: LogbookApi;
  projectId: string;
  projectTitle: string;
  onEdit: () => void;
  onDelete: () => void;
  onAttachmentChanged: (focusId: string) => void;
}

export function NoteEntry({
  note,
  settings,
  timeZone,
  now,
  busy = false,
  ...handlers
}: EntryProps) {
  const stamp = formatStamp(note.recordedAt, timeZone);
  return (
    <article
      className="lb-entry"
      id={noteDomId(note.id)}
      tabIndex={-1}
      aria-label={`Note by ${note.authorName}, ${stamp}`}
    >
      <div className="lb-entry-meta">
        <Who
          name={note.authorName}
          tone={authorTone(settings, note.authorName)}
        />
        <time dateTime={note.recordedAt}>{stamp}</time>
        <span>{agoText(note.recordedAt, timeZone, now)}</span>
        {wasEdited(note) && (
          <span className="lb-edited">
            Edited {formatStamp(note.updatedAt, timeZone)}
          </span>
        )}
      </div>
      {note.text !== '' && (
        <p className="lb-entry-text">
          <LinkedText text={note.text} />
        </p>
      )}
      {settings.canSeeMoney &&
        note.cost !== undefined &&
        note.cost !== null && (
          <p className="lb-entry-cost">
            <CostTag
              amount={toNumber(note.cost)}
              spentOn={spentOnShown(note, timeZone)}
            />
          </p>
        )}
      <NoteAttachments
        api={handlers.api}
        projectId={handlers.projectId}
        projectTitle={handlers.projectTitle}
        note={note}
        timeZone={timeZone}
        onSaveText={
          settings.canEdit
            ? async (item, text) => {
                const saved = await handlers.api.updateAttachment(
                  handlers.projectId,
                  note.id,
                  item.id,
                  isLinkAttachment(item) ? { title: text } : { caption: text },
                );
                if (!saved.ok) {
                  return writeFailure(saved).message;
                }
                handlers.onAttachmentChanged(editButtonIdOf(item));
                return null;
              }
            : undefined
        }
      />
      {settings.canEdit && (
        <div className="lb-entry-actions">
          <button
            type="button"
            id={editButtonId(note.id)}
            className="lb-btn lb-small"
            disabled={busy}
            onClick={handlers.onEdit}
          >
            <Icon name="pencil" /> Edit
            <span className="sr-only"> note from {stamp}</span>
          </button>
          <button
            type="button"
            className="lb-btn lb-small"
            disabled={busy}
            onClick={handlers.onDelete}
          >
            <Icon name="trash" /> Delete
            <span className="sr-only"> note from {stamp}</span>
          </button>
        </div>
      )}
    </article>
  );
}

interface CostFieldProps {
  id: string;
  value: string;
  error: string | undefined;
  inputRef: RefObject<HTMLInputElement | null>;
  onChange: (value: string) => void;
}

// The note's optional cost, for Editor and Owner only; the budget field's rules
// and wording.
function CostField({ id, value, error, inputRef, onChange }: CostFieldProps) {
  return (
    <div className="lb-field lb-costfield">
      <label className="lb-f" htmlFor={id}>
        Cost (USD), optional
      </label>
      <input
        ref={inputRef}
        id={id}
        type="text"
        inputMode="decimal"
        autoComplete="off"
        value={value}
        aria-invalid={error !== undefined}
        {...(error === undefined ? {} : { 'aria-describedby': `${id}-err` })}
        onChange={(event) => {
          onChange(event.target.value);
        }}
      />
      {error !== undefined && (
        <p className="lb-field-err" id={`${id}-err`}>
          {error}
        </p>
      )}
    </div>
  );
}

// The spent-on day when it differs from the recorded day, else null.
function spentOnShown(note: Note, timeZone: string): string | null {
  return note.spentOn !== undefined &&
    note.spentOn !== null &&
    boatDay(note.spentOn, timeZone) !== boatDay(note.recordedAt, timeZone)
    ? formatFullDay(note.spentOn, timeZone)
    : null;
}

function CostTag({
  amount,
  spentOn,
}: {
  amount: number;
  spentOn: string | null;
}) {
  return (
    <span className="lb-moneytag" data-money="true">
      <Icon name="lock" />
      Cost: {formatMoney(amount, 2)}
      {spentOn !== null && (
        <span className="lb-spent-on">, spent {spentOn}</span>
      )}
      <span className="sr-only"> (Editor and Owner only)</span>
    </span>
  );
}

interface SpentOnFieldProps {
  id: string;
  value: string;
  error: string | undefined;
  onChange: (value: string) => void;
}

// The day the cost was spent, beside the cost; the recorded date never changes.
function SpentOnField({ id, value, error, onChange }: SpentOnFieldProps) {
  return (
    <div className="lb-field lb-spentfield">
      <label className="lb-f" htmlFor={id}>
        Spent on
      </label>
      <input
        id={id}
        type="date"
        value={value}
        aria-invalid={error !== undefined}
        {...(error === undefined ? {} : { 'aria-describedby': `${id}-err` })}
        onChange={(event) => {
          onChange(event.target.value);
        }}
      />
      {error !== undefined && (
        <p className="lb-field-err" id={`${id}-err`}>
          {error}
        </p>
      )}
    </div>
  );
}

type NoteActionProps = NotesProps & { note: Note };

// The Attach list and what follows a save: the note is stored first, then its
// files go up one at a time.
function useAttachments(initial: () => AttachItem[]) {
  const [items, dispatch] = useAttachItems(initial);
  const latest = useRef(items);
  useEffect(() => {
    latest.current = items;
  });
  return { items, dispatch, latest };
}

function attachSummary(failed: number): FailureView {
  return {
    message: `The note is saved, but ${plural(failed, 'file')} couldn’t be added. Try again, or remove ${failed === 1 ? 'it' : 'them'} and close.`,
    action: 'none',
    fieldErrors: {},
  };
}

// A note with no text and no stored file is removed by the server, so it may
// not be there to try again.
function textlessSummary(failed: number): FailureView {
  return {
    message: `${plural(failed, 'file')} couldn’t be added, and the note has no text, so it may not have been kept. Close, check the list, and add it again if it is missing.`,
    action: 'none',
    fieldErrors: {},
  };
}

function Compose(
  props: NotesProps & { onDone: (noteId: string | null) => void },
) {
  const draftKey = composeDraftKey(props.projectId);
  const money = props.settings.canSeeMoney;
  const today = todayOnBoat(props.now, props.timeZone);
  const [draft] = useState(() => draftOf(draftKey, '', '', today));
  const [text, setText] = useState(draft.text);
  const [cost, setCost] = useState(money ? draft.cost : '');
  const [spentOn, setSpentOn] = useState(draft.spentOn);
  const [errors, setErrors] = useState<FieldErrors<NoteField>>({});
  const { items, dispatch, latest } = useAttachments(() => []);
  const [linkErrors, setLinkErrors] = useState<LinkErrors>({ rows: {} });
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  // Set once the note is stored: from then on only its files are still to go.
  const [savedId, setSavedId] = useState<string | null>(null);
  const textRef = useRef<HTMLTextAreaElement>(null);
  const costRef = useRef<HTMLInputElement>(null);
  const attachRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    textRef.current?.focus();
  }, []);

  const finish = async (noteId: string) => {
    setBusy(true);
    const failed = await finishAttachments({
      api: props.api,
      projectId: props.projectId,
      noteId,
      items: latest.current,
      dispatch,
    });
    setBusy(false);
    if (failed === 0) {
      props.onDone(noteId);
    } else if (
      text.trim() === '' &&
      !latest.current.some((item) => item.phase === 'uploaded')
    ) {
      setFailure(textlessSummary(failed));
    } else {
      setFailure(attachSummary(failed));
    }
  };

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    setFailure(null);
    if (savedId !== null) {
      await finish(savedId);
      return;
    }
    const found = validateNote(text, money ? cost : '', countOf(items));
    const foundLinks = validateLinkItems(items);
    setErrors(found);
    setLinkErrors(foundLinks);
    if (Object.keys(found).length > 0) {
      (found.text === undefined ? costRef : textRef).current?.focus();
      return;
    }
    if (hasLinkErrors(foundLinks)) {
      focusLinkError('lb-note-attach', foundLinks);
      return;
    }
    const problem = saveProblem(items);
    if (problem !== null) {
      setFailure({ message: problem.message, action: 'none', fieldErrors: {} });
      attachRef.current?.focus();
      return;
    }
    setBusy(true);
    const result = await props.api.createNote(
      props.projectId,
      text.trim(),
      money ? noteCostFrom(cost) : null,
      text.trim() === '' && attachmentsToSend(latest.current).length > 0,
      money ? noteSpentOnFrom(spentOn, cost, null, props.timeZone) : null,
    );
    if (!result.ok) {
      setBusy(false);
      const view = writeFailure(result, NOTE_FIELDS, {
        key: draftKey,
        value: { text, cost, spentOn },
      });
      setErrors(view.fieldErrors);
      setFailure(view);
      return;
    }
    clearDraft(draftKey);
    setSavedId(result.data.id);
    if (attachmentsToSend(latest.current).length === 0) {
      setBusy(false);
      props.onDone(result.data.id);
      return;
    }
    await finish(result.data.id);
  };

  const error = errors.text;
  const locked = savedId !== null;
  return (
    <div className="lb-compose" id="lb-compose">
      <form
        noValidate
        onSubmit={(event) => void submit(event)}
        className="lb-form"
      >
        <label className="lb-f" htmlFor="lb-note-text">
          New note
        </label>
        <textarea
          ref={textRef}
          id="lb-note-text"
          value={text}
          readOnly={locked}
          aria-invalid={error !== undefined}
          aria-describedby={`lb-note-help${error === undefined ? '' : ' lb-note-err'}`}
          onChange={(event) => {
            setText(event.target.value);
          }}
        />
        <p className="lb-help" id="lb-note-help">
          The date, time and your name are added when you save. The text can
          stay empty when you attach a photo, PDF or link.
          {draft.restored &&
            ' Restored the note you were writing before signing in.'}
        </p>
        {error !== undefined && (
          <p className="lb-field-err" id="lb-note-err">
            {error}
          </p>
        )}
        <div className="lb-attach-row">
          {money && (
            <>
              <CostField
                id="lb-note-cost"
                value={cost}
                error={errors.cost}
                inputRef={costRef}
                onChange={setCost}
              />
              <SpentOnField
                id="lb-note-spent-on"
                value={spentOn}
                error={errors.spentOn}
                onChange={setSpentOn}
              />
            </>
          )}
          <AttachMenu
            idPrefix="lb-note-attach"
            dispatch={dispatch}
            count={countOf(items)}
            limits={mediaLimitsOf(props.settings)}
            disabled={locked || busy}
            buttonRef={attachRef}
          />
        </div>
        <AttachList
          idPrefix="lb-note-attach"
          items={items}
          dispatch={dispatch}
          canSeeMoney={money}
          linkErrors={linkErrors}
          locked={locked || busy}
          onRetry={() => {
            if (savedId !== null) {
              void finish(savedId);
            }
          }}
          attachRef={attachRef}
        />
        {linkErrors.total !== undefined && (
          <p className="lb-field-err" role="alert">
            {linkErrors.total}
          </p>
        )}
        <FailureNote failure={failure} onReload={props.onReload} />
        <div className="lb-actions">
          <button type="submit" className="lb-btn lb-primary" disabled={busy}>
            {busy ? 'Saving…' : locked ? 'Try again' : 'Save note'}
          </button>
          <button
            type="button"
            className="lb-btn"
            disabled={busy}
            onClick={() => {
              clearDraft(draftKey);
              props.onDone(savedId);
            }}
          >
            {locked ? 'Close' : 'Cancel'}
          </button>
        </div>
      </form>
    </div>
  );
}

function EditNote(
  props: NoteActionProps & { onDone: (saved: boolean) => void },
) {
  const { note } = props;
  const draftKey = editDraftKey(note.id);
  const money = props.settings.canSeeMoney;
  const [draft] = useState(() =>
    draftOf(
      draftKey,
      note.text,
      noteCostText(note.cost),
      noteSpentOnText(note.spentOn, note.recordedAt, props.timeZone),
    ),
  );
  const [text, setText] = useState(draft.text);
  const [cost, setCost] = useState(money ? draft.cost : '');
  const [spentOn, setSpentOn] = useState(draft.spentOn);
  const [errors, setErrors] = useState<FieldErrors<NoteField>>({});
  const { items, dispatch, latest } = useAttachments(() =>
    existingItems(note.attachments),
  );
  const [linkErrors, setLinkErrors] = useState<LinkErrors>({ rows: {} });
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  // True once the text, cost and links are stored: a second try sends only the
  // files.
  const [saved, setSaved] = useState(false);
  const textRef = useRef<HTMLTextAreaElement>(null);
  const costRef = useRef<HTMLInputElement>(null);
  const attachRef = useRef<HTMLButtonElement>(null);
  const id = `lb-edit-${note.id}`;

  useEffect(() => {
    textRef.current?.focus();
  }, []);

  const finish = async () => {
    setBusy(true);
    const failed = await finishAttachments({
      api: props.api,
      projectId: props.projectId,
      noteId: note.id,
      items: latest.current,
      dispatch,
      removeLast: text.trim() === '',
    });
    setBusy(false);
    if (failed === 0) {
      props.onDone(true);
    } else {
      setFailure(attachSummary(failed));
    }
  };

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    setFailure(null);
    if (saved) {
      await finish();
      return;
    }
    const found = validateNote(text, money ? cost : '', countOf(items));
    const foundLinks = validateLinkItems(items);
    setErrors(found);
    setLinkErrors(foundLinks);
    if (Object.keys(found).length > 0) {
      (found.text === undefined ? costRef : textRef).current?.focus();
      return;
    }
    if (hasLinkErrors(foundLinks)) {
      focusLinkError(`${id}-attach`, foundLinks);
      return;
    }
    const problem = saveProblem(items);
    if (problem !== null) {
      setFailure({ message: problem.message, action: 'none', fieldErrors: {} });
      attachRef.current?.focus();
      return;
    }
    setBusy(true);
    // Only a person who sees money sends a cost; for anyone else the note's
    // cost stays as it was.
    const result = await props.api.updateNote(
      props.projectId,
      note.id,
      note.etag,
      text.trim(),
      money ? noteCostFrom(cost) : undefined,
      money ? noteSpentOnFrom(spentOn, cost, note, props.timeZone) : undefined,
    );
    if (!result.ok) {
      setBusy(false);
      const view = writeFailure(result, NOTE_FIELDS, {
        key: draftKey,
        value: { text, cost, spentOn },
      });
      setErrors(view.fieldErrors);
      setFailure(view);
      return;
    }
    clearDraft(draftKey);
    setSaved(true);
    if (
      attachmentsToSend(latest.current).length === 0 &&
      attachmentsToRemove(latest.current).length === 0
    ) {
      setBusy(false);
      props.onDone(true);
      return;
    }
    await finish();
  };

  const error = errors.text;
  return (
    <form
      noValidate
      onSubmit={(event) => void submit(event)}
      className="lb-entry lb-form"
    >
      <label className="lb-f" htmlFor={id}>
        Edit the note from {formatStamp(note.recordedAt, props.timeZone)}
      </label>
      <textarea
        ref={textRef}
        id={id}
        value={text}
        readOnly={saved}
        aria-invalid={error !== undefined}
        {...(error === undefined ? {} : { 'aria-describedby': `${id}-err` })}
        onChange={(event) => {
          setText(event.target.value);
        }}
      />
      {error !== undefined && (
        <p className="lb-field-err" id={`${id}-err`}>
          {error}
        </p>
      )}
      <div className="lb-attach-row">
        {money && (
          <>
            <CostField
              id={`${id}-cost`}
              value={cost}
              error={errors.cost}
              inputRef={costRef}
              onChange={setCost}
            />
            <SpentOnField
              id={`${id}-spent-on`}
              value={spentOn}
              error={errors.spentOn}
              onChange={setSpentOn}
            />
          </>
        )}
        <AttachMenu
          idPrefix={`${id}-attach`}
          dispatch={dispatch}
          count={countOf(items)}
          limits={mediaLimitsOf(props.settings)}
          disabled={saved || busy}
          buttonRef={attachRef}
        />
      </div>
      <AttachList
        idPrefix={`${id}-attach`}
        items={items}
        dispatch={dispatch}
        canSeeMoney={money}
        linkErrors={linkErrors}
        locked={saved || busy}
        onRetry={() => {
          if (saved) {
            void finish();
          }
        }}
        attachRef={attachRef}
      />
      {linkErrors.total !== undefined && (
        <p className="lb-field-err" role="alert">
          {linkErrors.total}
        </p>
      )}
      <p className="lb-help">
        {money
          ? 'The text, the cost, the links and the files can change'
          : 'The text, the links and the files can change'}
        ; the date, time and author stay as recorded.
        {draft.restored &&
          ' Restored the text you were editing before signing in.'}
      </p>
      <FailureNote failure={failure} onReload={props.onReload} />
      <div className="lb-actions">
        <button type="submit" className="lb-btn lb-primary" disabled={busy}>
          {busy ? 'Saving…' : saved ? 'Try again' : 'Save note'}
        </button>
        <button
          type="button"
          className="lb-btn"
          disabled={busy}
          onClick={() => {
            clearDraft(draftKey);
            props.onDone(saved);
          }}
        >
          {saved ? 'Close' : 'Cancel'}
        </button>
      </div>
    </form>
  );
}

function DeleteNote(
  props: NoteActionProps & { onDone: (deleted: boolean) => void },
) {
  const { note } = props;
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<FailureView | null>(null);
  const confirm = async () => {
    setBusy(true);
    const result = await props.api.deleteNote(
      props.projectId,
      note.id,
      note.etag,
    );
    setBusy(false);
    if (result.ok) {
      props.onDone(true);
      return;
    }
    setFailure(writeFailure(result));
  };
  return (
    <ConfirmDialog
      title="Delete note"
      body={`Delete the note ${note.authorName} wrote on ${formatStamp(note.recordedAt, props.timeZone)}? This can’t be undone.`}
      confirmLabel="Delete note"
      busy={busy}
      failure={failure}
      onConfirm={() => void confirm()}
      onCancel={() => {
        props.onDone(false);
      }}
      onReload={props.onReload}
    />
  );
}
