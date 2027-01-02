/*
 * Module Name
 *
 *      AttachPanel.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      A note's photos, PDFs and links share one list and one Attach button.
 *      Photos are shrunk here, in the browser, before anything is sent; nothing
 *      leaves the page until the note is saved (attach-run.ts sends the files).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  useEffect,
  useReducer,
  useRef,
  type Dispatch,
  type RefObject,
} from 'react';
import { PopupMenu } from '../../ui/PopupMenu';
import {
  attachReducer,
  linkItem,
  pdfItem,
  photoItem,
  photoSizeText,
  type AttachAction,
  type AttachItem,
  type LinkErrors,
} from './attach';
import { Icon, type IconName } from '../project/Icons';
import { formatSize } from '../project/Parts';
import { megabytesText, type MediaLimits } from './limits';
import { useTouchDevice } from './use-touch';
import {
  PHOTO_LOCATION_KEPT,
  PHOTO_LOCATION_REMOVED,
  UNREADABLE_PHOTO,
} from './photo-messages';

export function useAttachItems(initial: () => AttachItem[]) {
  const [items, dispatch] = useReducer(attachReducer, undefined, initial);
  const latest = useRef(items);
  useEffect(() => {
    latest.current = items;
  });
  // Previews are object URLs; give them back when the form goes away.
  useEffect(
    () => () => {
      for (const item of latest.current) {
        if (item.previewUrl !== null) {
          URL.revokeObjectURL(item.previewUrl);
        }
      }
    },
    [],
  );
  return [items, dispatch] as const;
}

// Shrinks one photo and puts the result on its row; one at a time, so a dozen
// photos don't hold a dozen bitmaps.
let preparing: Promise<void> = Promise.resolve();

function preparePhotoItem(
  item: AttachItem,
  file: File,
  limits: MediaLimits,
  dispatch: Dispatch<AttachAction>,
) {
  const work = async () => {
    try {
      const [{ preparePhoto, NOTE_PHOTO_METADATA }, { browserCodec }] =
        await Promise.all([import('./photo'), import('./photo-codec')]);
      const prepared = await preparePhoto(file, browserCodec, {
        metadata: NOTE_PHOTO_METADATA,
        limits,
      });
      dispatch({
        type: 'patch',
        key: item.key,
        patch: {
          phase: 'ready',
          message: prepared.note,
          fileName: prepared.fileName,
          data: prepared.blob,
          sizeBytes: prepared.blob.size,
          previewUrl: URL.createObjectURL(prepared.blob),
          capture: prepared.capture,
          metadataKept: prepared.metadataKept,
        },
      });
    } catch (error) {
      const known = error instanceof Error && error.name === 'PhotoError';
      dispatch({
        type: 'patch',
        key: item.key,
        patch: {
          phase: 'unreadable',
          message: known ? error.message : UNREADABLE_PHOTO,
        },
      });
    }
  };
  preparing = preparing.then(work, work);
}

interface PanelProps {
  idPrefix: string;
  items: readonly AttachItem[];
  dispatch: Dispatch<AttachAction>;
  // Only a person who sees money can tick a receipt.
  canSeeMoney: boolean;
  linkErrors: LinkErrors;
  // The note is saved: the fields are fixed, only the files still to go can be
  // removed or tried again.
  locked: boolean;
  onRetry: () => void;
  attachRef: RefObject<HTMLButtonElement | null>;
}

type MenuKind = 'photo' | 'camera' | 'pdf' | 'link';

function menuOf(
  limits: MediaLimits,
  touch: boolean,
): {
  kind: MenuKind;
  label: string;
  hint: string;
  icon: IconName;
}[] {
  const shrunk = `Shrunk to under ${megabytesText(limits.maxPhotoBytes, 1_000_000)} first`;
  return [
    ...(touch
      ? [
          {
            kind: 'camera' as const,
            label: 'Take photo',
            hint: shrunk,
            icon: 'camera' as const,
          },
        ]
      : []),
    { kind: 'photo', label: 'Choose photos', hint: shrunk, icon: 'photo' },
    {
      kind: 'pdf',
      label: 'PDF or document',
      hint: `PDF, up to ${megabytesText(limits.maxPdfBytes, 1024 * 1024)}`,
      icon: 'doc',
    },
    {
      kind: 'link',
      label: 'Link',
      hint: 'A https address; YouTube too',
      icon: 'link',
    },
  ];
}

export function AttachMenu({
  idPrefix,
  dispatch,
  count,
  limits,
  disabled,
  buttonRef,
}: {
  idPrefix: string;
  dispatch: Dispatch<AttachAction>;
  limits: MediaLimits;
  count: number;
  disabled: boolean;
  buttonRef: RefObject<HTMLButtonElement | null>;
}) {
  const photoInput = useRef<HTMLInputElement>(null);
  const cameraInput = useRef<HTMLInputElement>(null);
  const pdfInput = useRef<HTMLInputElement>(null);
  const touch = useTouchDevice();

  const choose = (kind: MenuKind) => {
    if (kind === 'link') {
      dispatch({ type: 'add', items: [linkItem('', '', true)] });
      return;
    }
    ({ photo: photoInput, camera: cameraInput, pdf: pdfInput })[
      kind
    ].current?.click();
  };

  const picked = (kind: 'photo' | 'pdf', files: FileList | null) => {
    const chosen = [...(files ?? [])];
    if (chosen.length === 0) {
      return;
    }
    const items = chosen.map((file) =>
      kind === 'photo' ? photoItem(file) : pdfItem(file, limits.maxPdfBytes),
    );
    dispatch({ type: 'add', items });
    if (kind === 'photo') {
      items.forEach((item, itemIdx) => {
        const file = chosen[itemIdx];
        if (file !== undefined) {
          preparePhotoItem(item, file, limits, dispatch);
        }
      });
    }
    buttonRef.current?.focus();
  };

  return (
    <PopupMenu
      idPrefix={idPrefix}
      menuLabel="Attach"
      wrapClassName="lb-attach-wrap"
      buttonRef={buttonRef}
      buttonClassName="lb-btn lb-small lb-attach-btn"
      menuClassName="lb-menu"
      itemClassName="lb-menu-item"
      disabled={disabled}
      items={menuOf(limits, touch).map((entry) => ({
        key: entry.kind,
        content: (
          <>
            <Icon name={entry.icon} />
            <span>
              {entry.label}
              <span className="lb-menu-hint">{entry.hint}</span>
            </span>
          </>
        ),
      }))}
      onPick={(key) => {
        choose(key as MenuKind);
      }}
      buttonChildren={
        <>
          <Icon name="clip" /> Attach
          {count > 0 && (
            <span className="lb-attach-count">
              {count}
              <span className="sr-only"> attached</span>
            </span>
          )}
        </>
      }
    >
      {/* `multiple` makes Android use the system photo picker, which has no
          camera; Take photo is its own input. */}
      <input
        ref={photoInput}
        type="file"
        accept="image/*"
        multiple
        hidden
        tabIndex={-1}
        aria-label="Choose photos"
        onChange={(event) => {
          picked('photo', event.target.files);
          event.target.value = '';
        }}
      />
      <input
        ref={cameraInput}
        type="file"
        accept="image/*"
        capture="environment"
        hidden
        tabIndex={-1}
        aria-label="Take photo"
        onChange={(event) => {
          picked('photo', event.target.files);
          event.target.value = '';
        }}
      />
      <input
        ref={pdfInput}
        type="file"
        accept=".pdf,application/pdf"
        multiple
        hidden
        tabIndex={-1}
        aria-label="Choose PDFs"
        onChange={(event) => {
          picked('pdf', event.target.files);
          event.target.value = '';
        }}
      />
    </PopupMenu>
  );
}

export function AttachList(props: PanelProps) {
  const { items, idPrefix } = props;
  if (items.length === 0) {
    return null;
  }
  return (
    <ul
      className="lb-att-list"
      aria-label="Attachments"
      id={`${idPrefix}-list`}
    >
      {items.map((item) => (
        <AttachRow key={item.key} item={item} {...props} />
      ))}
    </ul>
  );
}

function AttachRow({ item, ...panel }: PanelProps & { item: AttachItem }) {
  const { idPrefix, dispatch, locked, linkErrors } = panel;
  const uploading = item.phase === 'uploading';
  const sent =
    item.data === null
      ? 0
      : Math.min(
          100,
          Math.round((item.sentBytes / Math.max(1, item.data.size)) * 100),
        );
  const label = item.kind === 'link' ? item.url || 'new link' : item.fileName;
  // Once a file is on the note, taking it off is done by editing the note.
  const canRemove = !uploading && !(locked && item.phase === 'uploaded');
  const fixed = locked || uploading || item.phase === 'uploaded';
  const errors = linkErrors.rows[item.key];
  const urlId = `${idPrefix}-url-${item.key}`;
  const titleId = `${idPrefix}-title-${item.key}`;
  const titleRef = useRef<HTMLInputElement>(null);
  const wantTitle = useRef(false);
  useEffect(() => {
    if (wantTitle.current && item.titleShown) {
      wantTitle.current = false;
      titleRef.current?.focus();
    }
  }, [item.titleShown]);

  const set = (patch: Partial<AttachItem>) => {
    dispatch({ type: 'patch', key: item.key, patch });
  };
  const name = item.kind === 'link' ? 'link' : item.fileName;

  return (
    <li
      className={`lb-att${item.phase === 'unreadable' ? 'lb-att-bad' : ''}`}
      data-kind={item.kind}
    >
      <span className="lb-att-thumb" aria-hidden="true">
        {item.kind === 'photo' && item.previewUrl !== null ? (
          <img src={item.previewUrl} alt="" />
        ) : (
          <Icon
            name={
              item.kind === 'photo'
                ? 'camera'
                : item.kind === 'pdf'
                  ? 'doc'
                  : 'link'
            }
          />
        )}
      </span>
      <div className="lb-att-body">
        {item.kind === 'link' ? (
          <div className="lb-field">
            <label htmlFor={urlId}>Link address (https only)</label>
            <input
              id={urlId}
              type="text"
              inputMode="url"
              autoComplete="off"
              spellCheck={false}
              value={item.url}
              disabled={fixed}
              autoFocus={item.autoFocus}
              aria-invalid={errors?.url !== undefined}
              aria-describedby={
                errors?.url === undefined ? undefined : `${urlId}-err`
              }
              onChange={(event) => {
                set({ url: event.target.value });
              }}
            />
            {errors?.url !== undefined && (
              <p className="lb-field-err" id={`${urlId}-err`}>
                {errors.url}
              </p>
            )}
            {item.removed && (
              <span className="lb-att-meta">
                Will be removed when you save the note.
              </span>
            )}
            {item.titleShown ? (
              <div className="lb-field">
                <label htmlFor={titleId}>Title, optional</label>
                <input
                  ref={titleRef}
                  id={titleId}
                  type="text"
                  autoComplete="off"
                  value={item.title}
                  disabled={fixed}
                  aria-invalid={errors?.title !== undefined}
                  aria-describedby={
                    errors?.title === undefined ? undefined : `${titleId}-err`
                  }
                  onChange={(event) => {
                    set({ title: event.target.value });
                  }}
                />
                {errors?.title !== undefined && (
                  <p className="lb-field-err" id={`${titleId}-err`}>
                    {errors.title}
                  </p>
                )}
              </div>
            ) : (
              !fixed && (
                <button
                  type="button"
                  className="lb-linkbtn lb-att-addtitle"
                  onClick={() => {
                    wantTitle.current = true;
                    set({ titleShown: true });
                  }}
                >
                  Add a title<span className="sr-only"> to this link</span>
                </button>
              )
            )}
          </div>
        ) : (
          <>
            <span className="lb-att-name">{item.fileName}</span>
            <FileStatus item={item} sent={sent} />
            {item.kind === 'photo' &&
              item.phase !== 'unreadable' &&
              item.existing === null && (
                <div className="lb-field">
                  <label htmlFor={`${idPrefix}-cap-${item.key}`}>
                    Caption, optional (also the description for screen readers)
                  </label>
                  <input
                    id={`${idPrefix}-cap-${item.key}`}
                    type="text"
                    autoComplete="off"
                    maxLength={300}
                    placeholder="What does this show?"
                    value={item.caption}
                    disabled={fixed}
                    onChange={(event) => {
                      set({ caption: event.target.value });
                    }}
                  />
                </div>
              )}
            {panel.canSeeMoney &&
              item.phase !== 'unreadable' &&
              item.existing === null && (
                <label className="lb-att-money">
                  <input
                    type="checkbox"
                    checked={item.isMoney}
                    disabled={fixed}
                    onChange={(event) => {
                      set({ isMoney: event.target.checked });
                    }}
                  />
                  Receipt or invoice
                </label>
              )}
          </>
        )}
        {item.message !== null && item.phase !== 'unreadable' && (
          <p className="lb-att-msg" role="alert">
            <Icon name="alert" /> {item.message}
          </p>
        )}
      </div>
      <div className="lb-att-actions">
        {item.phase === 'failed' && locked && (
          <button
            type="button"
            className="lb-btn lb-small"
            onClick={panel.onRetry}
          >
            Try again<span className="sr-only">: {name}</span>
          </button>
        )}
        {item.removed ? (
          <button
            type="button"
            className="lb-btn lb-small"
            onClick={() => {
              dispatch({ type: 'restore', key: item.key });
            }}
          >
            Undo<span className="sr-only"> removing {name}</span>
          </button>
        ) : (
          canRemove && (
            <button
              type="button"
              className="lb-btn lb-small"
              onClick={() => {
                if (item.previewUrl !== null) {
                  URL.revokeObjectURL(item.previewUrl);
                }
                dispatch({ type: 'remove', key: item.key });
                panel.attachRef.current?.focus();
              }}
            >
              <Icon name="trash" /> Remove
              <span className="sr-only"> {label}</span>
            </button>
          )
        )}
      </div>
    </li>
  );
}

function FileStatus({ item, sent }: { item: AttachItem; sent: number }) {
  if (item.removed) {
    return (
      <span className="lb-att-meta">
        Will be removed when you save the note.
      </span>
    );
  }
  if (item.existing !== null) {
    return (
      <span className="lb-att-meta">
        {item.kind === 'photo' ? 'Photo' : 'PDF'}, {formatSize(item.sizeBytes)}
        {item.isMoney && ' · Receipt or invoice'}
        {item.existing.status === 'Pending' && ' · still processing'}
      </span>
    );
  }
  switch (item.phase) {
    case 'preparing':
      return <span className="lb-att-meta">Getting the photo ready…</span>;
    case 'unreadable':
      return (
        <p className="lb-att-msg" role="alert">
          <Icon name="alert" /> {item.message ?? UNREADABLE_PHOTO}
        </p>
      );
    case 'uploading':
      return (
        <>
          <progress
            max={100}
            value={sent}
            aria-label={`Uploading ${item.fileName}`}
          />
          <span className="lb-att-meta">Uploading {sent}%</span>
        </>
      );
    case 'uploaded':
      return <span className="lb-att-meta">Uploaded.</span>;
    default:
      return (
        <span className="lb-att-meta">
          {item.kind === 'photo'
            ? `Resized to ${photoSizeText(item.sizeBytes)}. ${item.metadataKept ? PHOTO_LOCATION_KEPT : PHOTO_LOCATION_REMOVED}`
            : `PDF, ${formatSize(item.sizeBytes)}`}
        </span>
      );
  }
}
