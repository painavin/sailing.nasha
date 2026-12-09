// The project's notes log (decision #40): newest first, the latest few with the rest one click away,
// Add, Edit and Delete for Editor and Owner (decision #41), and any attachments the API returns.
import { useEffect, useRef, useState, type RefObject, type SubmitEvent } from 'react';
import { ConfirmDialog, FailureNote, Modal } from './Dialogs';
import {
  DEFAULT_CURRENCY,
  NOTE_FIELDS,
  noteCostFrom,
  noteCostText,
  validateNote,
  wasEdited,
  type FailureView,
  type FieldErrors,
} from './forms';
import { Icon } from './Icons';
import { LinksEditor, NoteLinkList } from './NoteLinks';
import {
  isLinkAttachment,
  linksFrom,
  rowsOf,
  validateLinks,
  type LinkRow,
  type LinkRowErrors,
} from './links';
import type { Attachment, LogbookApi, Note, Settings } from './logbook-api';
import { toNumber } from './logbook-api';
import { assigneeTone, assigneesOf, formatMoney, plural, visibleNote } from './model';
import { Who, formatSize } from './Parts';
import { clearDraft, loadDraft, writeFailure } from './session';
import { agoText, formatStamp } from './time';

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
  onReload: () => void;
}

export function noteDomId(noteId: string): string {
  return `note-${noteId}`;
}

export const NOTES_HEADING_ID = 'lb-notes-h';

function editButtonId(noteId: string): string {
  return `lb-note-edit-${noteId}`;
}

// After a form closes, focus goes back to the button that opened it (once it's drawn again).
function focusSoon(id: string): void {
  requestAnimationFrame(() => {
    document.getElementById(id)?.focus();
  });
}

interface LinkErrors {
  rows: Record<string, LinkRowErrors>;
  total?: string | undefined;
}

const hasLinkErrors = (found: LinkErrors) =>
  found.total !== undefined || Object.keys(found.rows).length > 0;

// The form hasn't redrawn yet, so find the field by its id: the first bad row's address (or title), else the Add link button.
function focusLinkError(idPrefix: string, found: LinkErrors) {
  const [key, rowErrors] = Object.entries(found.rows)[0] ?? [];
  const target =
    key === undefined
      ? `${idPrefix}-add`
      : `${idPrefix}-${rowErrors?.url === undefined ? 'title' : 'url'}-${key}`;
  document.getElementById(target)?.focus();
}

const composeDraftKey = (projectId: string) => `note:new:${projectId}`;
const editDraftKey = (noteId: string) => `note:${noteId}`;

interface NoteDraft {
  text: string;
  cost: string;
  restored: boolean;
}

// A draft is the text and the cost's text; older drafts were the text alone.
function draftOf(key: string, text: string, cost: string): NoteDraft {
  const draft = loadDraft(key);
  if (typeof draft === 'string') {
    return { text: draft, cost, restored: true };
  }
  if (typeof draft === 'object' && draft !== null) {
    const saved = draft as { text?: unknown; cost?: unknown };
    return {
      text: typeof saved.text === 'string' ? saved.text : text,
      cost: typeof saved.cost === 'string' ? saved.cost : cost,
      restored: true,
    };
  }
  return { text, cost, restored: false };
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
  const [viewer, setViewer] = useState<{ note: Note; attachment: Attachment } | null>(null);
  const [lightbox, setLightbox] = useState<{ note: Note; index: number } | null>(null);

  const expanded = allNotes !== null;
  // Decision #36: receipts and invoices are dropped here too, whatever the API sent.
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
          {notesTotal === 1 ? '1 entry' : `${String(notesTotal)} entries`}, newest first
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
        {shown.length === 0 && <li className="lb-entry lb-muted">No notes yet.</li>}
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
                onEdit={() => {
                  setEditingId(note.id);
                }}
                onDelete={() => {
                  setDeleting(note);
                }}
                onOpenPhoto={(index) => {
                  setLightbox({ note, index });
                }}
                onOpenDocument={(attachment) => {
                  setViewer({ note, attachment });
                }}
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
      {lightbox !== null && (
        <Lightbox
          note={lightbox.note}
          startIndex={lightbox.index}
          projectTitle={props.projectTitle}
          timeZone={props.timeZone}
          onClose={() => {
            setLightbox(null);
          }}
        />
      )}
      {viewer !== null && (
        <DocumentViewer
          note={viewer.note}
          attachment={viewer.attachment}
          projectTitle={props.projectTitle}
          timeZone={props.timeZone}
          onClose={() => {
            setViewer(null);
          }}
        />
      )}
    </section>
  );
}

const photosOf = (note: Note) => note.attachments.filter((item) => item.kind === 'Photo');
const documentsOf = (note: Note) => note.attachments.filter((item) => item.kind === 'Document');

interface EntryProps {
  note: Note;
  settings: Settings;
  timeZone: string;
  now: Date;
  busy?: boolean;
  onEdit: () => void;
  onDelete: () => void;
  onOpenPhoto: (index: number) => void;
  onOpenDocument: (attachment: Attachment) => void;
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
  const photos = photosOf(note);
  const documents = documentsOf(note);
  return (
    <article
      className="lb-entry"
      id={noteDomId(note.id)}
      tabIndex={-1}
      aria-label={`Note by ${note.authorName}, ${stamp}`}
    >
      <div className="lb-entry-meta">
        <Who name={note.authorName} tone={authorTone(settings, note.authorName)} />
        <time dateTime={note.recordedAt}>{stamp}</time>
        <span>{agoText(note.recordedAt, timeZone, now)}</span>
        {wasEdited(note) && (
          <span className="lb-edited">Edited {formatStamp(note.updatedAt, timeZone)}</span>
        )}
      </div>
      {note.text !== '' && <p className="lb-entry-text">{note.text}</p>}
      {settings.canSeeMoney && note.cost !== undefined && note.cost !== null && (
        <p className="lb-entry-cost">
          <CostTag amount={toNumber(note.cost)} />
        </p>
      )}
      <NoteLinkList attachments={note.attachments} />
      {photos.length > 0 && (
        <div className="lb-thumbs">
          {photos.map((photo, photoIdx) => (
            <button
              key={photo.id}
              type="button"
              className="lb-thumb"
              aria-haspopup="dialog"
              onClick={() => {
                handlers.onOpenPhoto(photoIdx);
              }}
            >
              <span className="lb-frame">
                <PhotoArt />
              </span>
              <span className="lb-tcap">
                <span className="sr-only">
                  Open photo {photoIdx + 1} of {photos.length}:{' '}
                </span>
                {photo.fileName}
                {photo.status === 'Pending' && ' (processing)'}
              </span>
            </button>
          ))}
        </div>
      )}
      {documents.length > 0 && (
        <ul className="lb-docs" aria-label="Documents">
          {documents.map((doc) => (
            <li key={doc.id}>
              <button
                type="button"
                className="lb-doc"
                aria-haspopup="dialog"
                onClick={() => {
                  handlers.onOpenDocument(doc);
                }}
              >
                <DocChipBody attachment={doc} />
              </button>
            </li>
          ))}
        </ul>
      )}
      {settings.canEdit && (
        <div className="lb-entry-actions">
          <button
            type="button"
            id={editButtonId(note.id)}
            className="lb-btn lb-small"
            disabled={busy}
            onClick={handlers.onEdit}
          >
            <Icon name="pencil" /> Edit<span className="sr-only"> note from {stamp}</span>
          </button>
          <button
            type="button"
            className="lb-btn lb-small"
            disabled={busy}
            onClick={handlers.onDelete}
          >
            <Icon name="trash" /> Delete<span className="sr-only"> note from {stamp}</span>
          </button>
        </div>
      )}
    </article>
  );
}

// Files can't be fetched until slice 2 adds their routes, so photos show a placeholder tile.
function PhotoArt() {
  return (
    <span className="lb-ph" aria-hidden="true">
      <Icon name="camera" className="lb-ph-ic" />
    </span>
  );
}

interface CostFieldProps {
  id: string;
  value: string;
  error: string | undefined;
  inputRef: RefObject<HTMLInputElement | null>;
  onChange: (value: string) => void;
}

// The note's optional cost, for Editor and Owner only (decision #52); the budget field's rules and wording.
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

function CostTag({ amount }: { amount: number }) {
  return (
    <span className="lb-moneytag" data-money="true">
      <Icon name="lock" />
      Cost: {formatMoney(amount, DEFAULT_CURRENCY, 2)}
      <span className="sr-only"> (Editor and Owner only)</span>
    </span>
  );
}

function MoneyTag() {
  return (
    <span className="lb-moneytag">
      <Icon name="lock" />
      Receipt or invoice: Editor and Owner only
    </span>
  );
}

function DocChipBody({ attachment }: { attachment: Attachment }) {
  return (
    <>
      <span className="lb-doc-ic" aria-hidden="true">
        <Icon name="doc" />
        <span>PDF</span>
      </span>
      <span className="lb-doc-t">
        <span className="lb-doc-n">
          <span className="sr-only">Open </span>
          {attachment.fileName}
        </span>
        <span className="lb-doc-m">
          PDF · {formatSize(toNumber(attachment.sizeBytes))}
          {attachment.status === 'Pending' && ' · processing'}
        </span>
        {attachment.isMoney && <MoneyTag />}
      </span>
    </>
  );
}

type NoteActionProps = NotesProps & { note: Note };

function Compose(props: NotesProps & { onDone: (noteId: string | null) => void }) {
  const draftKey = composeDraftKey(props.projectId);
  const money = props.settings.canSeeMoney;
  const [draft] = useState(() => draftOf(draftKey, '', ''));
  const [text, setText] = useState(draft.text);
  const [cost, setCost] = useState(money ? draft.cost : '');
  const [errors, setErrors] = useState<FieldErrors<'text' | 'cost'>>({});
  const [links, setLinks] = useState<LinkRow[]>([]);
  const [linkErrors, setLinkErrors] = useState<LinkErrors>({ rows: {} });
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  const textRef = useRef<HTMLTextAreaElement>(null);
  const costRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    textRef.current?.focus();
  }, []);

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    const found = validateNote(text, money ? cost : '');
    const foundLinks = validateLinks(links);
    setErrors(found);
    setLinkErrors(foundLinks);
    setFailure(null);
    if (Object.keys(found).length > 0) {
      (found.text === undefined ? costRef : textRef).current?.focus();
      return;
    }
    if (hasLinkErrors(foundLinks)) {
      focusLinkError('lb-note-links', foundLinks);
      return;
    }
    setBusy(true);
    const result = await props.api.createNote(
      props.projectId,
      text.trim(),
      money ? noteCostFrom(cost) : null,
      linksFrom(links),
    );
    setBusy(false);
    if (result.ok) {
      clearDraft(draftKey);
      props.onDone(result.data.id);
      return;
    }
    const view = writeFailure(result, NOTE_FIELDS, { key: draftKey, value: { text, cost } });
    setErrors(view.fieldErrors);
    setFailure(view);
  };

  const error = errors.text;
  return (
    <div className="lb-compose" id="lb-compose">
      <form noValidate onSubmit={(event) => void submit(event)} className="lb-form">
        <label className="lb-f" htmlFor="lb-note-text">
          New note
        </label>
        <textarea
          ref={textRef}
          id="lb-note-text"
          value={text}
          aria-invalid={error !== undefined}
          aria-describedby={`lb-note-help${error === undefined ? '' : ' lb-note-err'}`}
          onChange={(event) => {
            setText(event.target.value);
          }}
        />
        <p className="lb-help" id="lb-note-help">
          The date, time and your name are added when you save.
          {draft.restored && ' Restored the note you were writing before signing in.'}
        </p>
        {error !== undefined && (
          <p className="lb-field-err" id="lb-note-err">
            {error}
          </p>
        )}
        <div className="lb-attach-row">
          {money && (
            <CostField
              id="lb-note-cost"
              value={cost}
              error={errors.cost}
              inputRef={costRef}
              onChange={setCost}
            />
          )}
          <button
            type="button"
            className="lb-btn lb-small lb-attach-btn"
            aria-disabled="true"
            title="Attachments aren't available yet"
          >
            <Icon name="clip" /> Attach
          </button>
        </div>
        <LinksEditor
          idPrefix="lb-note-links"
          rows={links}
          errors={linkErrors.rows}
          totalError={linkErrors.total}
          onChange={setLinks}
        />
        <FailureNote failure={failure} onReload={props.onReload} />
        <div className="lb-actions">
          <button type="submit" className="lb-btn lb-primary" disabled={busy}>
            {busy ? 'Saving…' : 'Save note'}
          </button>
          <button
            type="button"
            className="lb-btn"
            onClick={() => {
              clearDraft(draftKey);
              props.onDone(null);
            }}
          >
            Cancel
          </button>
        </div>
      </form>
    </div>
  );
}

function EditNote(props: NoteActionProps & { onDone: (saved: boolean) => void }) {
  const { note } = props;
  const draftKey = editDraftKey(note.id);
  const money = props.settings.canSeeMoney;
  const [draft] = useState(() => draftOf(draftKey, note.text, noteCostText(note.cost)));
  const [text, setText] = useState(draft.text);
  const [cost, setCost] = useState(money ? draft.cost : '');
  const [errors, setErrors] = useState<FieldErrors<'text' | 'cost'>>({});
  const [links, setLinks] = useState<LinkRow[]>(() => rowsOf(note.attachments));
  const [linkErrors, setLinkErrors] = useState<LinkErrors>({ rows: {} });
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  const textRef = useRef<HTMLTextAreaElement>(null);
  const costRef = useRef<HTMLInputElement>(null);
  const id = `lb-edit-${note.id}`;

  useEffect(() => {
    textRef.current?.focus();
  }, []);

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    const found = validateNote(text, money ? cost : '');
    const otherFiles = note.attachments.filter((item) => !isLinkAttachment(item)).length;
    const foundLinks = validateLinks(links, otherFiles);
    setErrors(found);
    setLinkErrors(foundLinks);
    setFailure(null);
    if (Object.keys(found).length > 0) {
      (found.text === undefined ? costRef : textRef).current?.focus();
      return;
    }
    if (hasLinkErrors(foundLinks)) {
      focusLinkError(`${id}-links`, foundLinks);
      return;
    }
    setBusy(true);
    // Only a person who sees money sends a cost; for anyone else the note's cost stays as it was.
    const result = await props.api.updateNote(
      props.projectId,
      note.id,
      note.etag,
      text.trim(),
      money ? noteCostFrom(cost) : undefined,
      linksFrom(links),
    );
    setBusy(false);
    if (result.ok) {
      clearDraft(draftKey);
      props.onDone(true);
      return;
    }
    const view = writeFailure(result, NOTE_FIELDS, { key: draftKey, value: { text, cost } });
    setErrors(view.fieldErrors);
    setFailure(view);
  };

  const error = errors.text;
  return (
    <form noValidate onSubmit={(event) => void submit(event)} className="lb-entry lb-form">
      <label className="lb-f" htmlFor={id}>
        Edit the note from {formatStamp(note.recordedAt, props.timeZone)}
      </label>
      <textarea
        ref={textRef}
        id={id}
        value={text}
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
      {money && (
        <CostField
          id={`${id}-cost`}
          value={cost}
          error={errors.cost}
          inputRef={costRef}
          onChange={setCost}
        />
      )}
      <LinksEditor
        idPrefix={`${id}-links`}
        rows={links}
        errors={linkErrors.rows}
        totalError={linkErrors.total}
        onChange={setLinks}
      />
      <p className="lb-help">
        {money
          ? 'The text, the cost and the links can change'
          : 'The text and the links can change'}
        ; the date, time and author stay as recorded.
        {draft.restored && ' Restored the text you were editing before signing in.'}
      </p>
      <FailureNote failure={failure} onReload={props.onReload} />
      <div className="lb-actions">
        <button type="submit" className="lb-btn lb-primary" disabled={busy}>
          {busy ? 'Saving…' : 'Save note'}
        </button>
        <button
          type="button"
          className="lb-btn"
          onClick={() => {
            clearDraft(draftKey);
            props.onDone(false);
          }}
        >
          Cancel
        </button>
      </div>
    </form>
  );
}

function DeleteNote(props: NoteActionProps & { onDone: (deleted: boolean) => void }) {
  const { note } = props;
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<FailureView | null>(null);
  const confirm = async () => {
    setBusy(true);
    const result = await props.api.deleteNote(props.projectId, note.id, note.etag);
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

interface LightboxProps {
  note: Note;
  startIndex: number;
  projectTitle: string;
  timeZone: string;
  onClose: () => void;
}

// Prototype D's photo viewer: always dark, arrow keys move between photos and wrap round.
function Lightbox({ note, startIndex, projectTitle, timeZone, onClose }: LightboxProps) {
  const photos = photosOf(note);
  const [index, setIndex] = useState(startIndex);
  const photo = photos[index];
  const many = photos.length > 1;
  const step = (delta: number) => {
    setIndex((current) => (current + delta + photos.length) % photos.length);
  };
  if (photo === undefined) {
    return null;
  }
  return (
    <Modal
      title={`Photos: ${projectTitle}`}
      onClose={onClose}
      className="lb-lightbox"
      onKeyDown={(event) => {
        if (many && (event.key === 'ArrowRight' || event.key === 'ArrowLeft')) {
          event.preventDefault();
          step(event.key === 'ArrowRight' ? 1 : -1);
        }
      }}
    >
      <div className="lb-lb-body">
        <p className="lb-lb-count" aria-live="polite">
          Photo {index + 1} of {photos.length}
        </p>
        <figure className="lb-lb-figure">
          {many && (
            <button
              type="button"
              className="lb-nav"
              aria-label="Previous photo"
              onClick={() => {
                step(-1);
              }}
            >
              <Icon name="back" />
            </button>
          )}
          <div className="lb-stage">
            <span className="lb-ph lb-ph-large" role="img" aria-label={`Photo: ${photo.fileName}`}>
              <Icon name="camera" className="lb-ph-ic" />
              <span className="lb-ph-tag" aria-hidden="true">
                Preview arrives in the next update
              </span>
            </span>
          </div>
          {many && (
            <button
              type="button"
              className="lb-nav"
              aria-label="Next photo"
              onClick={() => {
                step(1);
              }}
            >
              <Icon name="chevron" />
            </button>
          )}
          <figcaption>
            <span className="lb-lb-cap">{photo.fileName}</span>
            <br />
            <span className="lb-lb-meta">
              {note.authorName}, {formatStamp(note.recordedAt, timeZone)}
            </span>
          </figcaption>
        </figure>
        {many && (
          <p className="lb-lb-hint">Left and right arrow keys move between photos. Esc closes.</p>
        )}
      </div>
    </Modal>
  );
}

interface ViewerProps {
  note: Note;
  attachment: Attachment;
  projectTitle: string;
  timeZone: string;
  onClose: () => void;
}

function DocumentViewer({ note, attachment, projectTitle, timeZone, onClose }: ViewerProps) {
  return (
    <Modal title={attachment.fileName} onClose={onClose} describedBy="lb-dv-meta">
      <p id="lb-dv-meta" className="lb-help">
        PDF · {formatSize(toNumber(attachment.sizeBytes))} · attached by {note.authorName},{' '}
        {formatStamp(note.recordedAt, timeZone)}
      </p>
      {attachment.isMoney && <MoneyTag />}
      <div className="lb-sheet" aria-hidden="true">
        <i />
        <i />
        <i className="lb-s" />
        <i />
        <i />
        <i className="lb-s" />
      </div>
      <p className="lb-help">Filed with the notes of {projectTitle}.</p>
      <div className="lb-actions">
        <button
          type="button"
          className="lb-btn lb-primary"
          aria-disabled="true"
          aria-describedby="lb-dv-later"
        >
          <Icon name="down" /> Download
        </button>
        <p className="lb-help" id="lb-dv-later">
          Opening and downloading files arrive in the next update.
        </p>
      </div>
    </Modal>
  );
}
