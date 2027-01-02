/*
 * Module Name
 *
 *      NoteAttachments.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *
 * Abstract
 *
 *      A note's photos, PDFs and links as shown in the notes log: photos in a
 *      grid below the text, then PDFs, then links; the first dozen, the rest
 *      behind "Show all".
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Files are private: each thumbnail and PDF row asks the API for a short-lived
// read link when it comes into view. Capture data arrives only for Owner and
// Editors, so it is shown whenever it is there and never hinted at when it
// isn't.
import { useState } from 'react';
import { Modal } from '../project/Dialogs';
import { Icon } from '../project/Icons';
import { NoteLink } from './NoteLinks';
import {
  AttachmentTextDialog,
  EditButton,
  type SaveText,
} from './AttachmentTextDialog';
import { formatSize } from '../project/Parts';
import { isLinkAttachment } from './links';
import type { Attachment, LogbookApi, Note } from '../data/logbook-api';
import { toNumber } from '../data/logbook-api';
import { plural } from '../data/model';
import {
  loadLink,
  useReadLink,
  useSeen,
  type ReadTarget,
} from '../attach/read-link';
import { formatStamp } from '../data/time';

// How many attachments a note shows before "Show all"; the photos come first,
// so a long haul-out is mostly photos.
export const SHOWN_FIRST = 12;

interface Ordered {
  photos: Attachment[];
  processingPhotos: Attachment[];
  documents: Attachment[];
  links: Attachment[];
}

// Photos first, then PDFs, then links; the fold cuts this order.
export function orderAttachments(attachments: readonly Attachment[]): Ordered {
  const photos = attachments.filter((item) => item.kind === 'Photo');
  return {
    photos: photos.filter((item) => item.status === 'Ready'),
    processingPhotos: photos.filter((item) => item.status !== 'Ready'),
    documents: attachments.filter((item) => item.kind === 'Document'),
    links: attachments.filter(isLinkAttachment),
  };
}

// All a file needs from the API, so an inventory item can show its files too.
export type ReadApi = Pick<LogbookApi, 'readLink'>;

interface Props {
  api: ReadApi;
  projectId: string;
  projectTitle: string;
  note: Pick<Note, 'id' | 'attachments' | 'authorName'>;
  timeZone: string;
  // Given to Editor and Owner: each attachment then has an Edit control for
  // its caption or title.
  onSaveText?: SaveText | undefined;
}

export function NoteAttachments({
  api,
  projectId,
  projectTitle,
  note,
  timeZone,
  onSaveText,
}: Props) {
  const [expanded, setExpanded] = useState(false);
  const [viewing, setViewing] = useState<number | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const ordered = orderAttachments(note.attachments);
  const total = note.attachments.length;
  if (total === 0) {
    return null;
  }
  const flat = [
    ...ordered.photos,
    ...ordered.processingPhotos,
    ...ordered.documents,
    ...ordered.links,
  ];
  const shown = new Set(
    (expanded ? flat : flat.slice(0, SHOWN_FIRST)).map((item) => item.id),
  );
  const pick = (items: Attachment[]) =>
    items.filter((item) => shown.has(item.id));
  const targetOf = (item: Attachment): ReadTarget => ({
    projectId,
    noteId: note.id,
    attachmentId: item.id,
  });
  const photos = pick(ordered.photos);
  const documents = pick(ordered.documents);
  const links = pick(ordered.links);
  const processing = pick(ordered.processingPhotos);
  const listId = `lb-att-${note.id}`;
  const edit = (item: Attachment) =>
    onSaveText === undefined
      ? undefined
      : () => {
          setEditing(item.id);
        };
  const editingItem = note.attachments.find((item) => item.id === editing);

  return (
    <div className="lb-atts" id={listId}>
      {photos.length > 0 && (
        <ul
          className="lb-grid"
          aria-label={`Photos, ${plural(ordered.photos.length, 'photo')}`}
        >
          {photos.map((photo) => (
            <li key={photo.id}>
              <PhotoTile
                api={api}
                target={targetOf(photo)}
                photo={photo}
                position={ordered.photos.indexOf(photo)}
                count={ordered.photos.length}
                onOpen={() => {
                  setViewing(ordered.photos.indexOf(photo));
                }}
              />
            </li>
          ))}
        </ul>
      )}
      {(processing.length > 0 || documents.length > 0) && (
        <ul className="lb-docs" aria-label="Documents">
          {processing.map((item) => (
            <li key={item.id} className="lb-doc-row">
              <span className="lb-att-ico" aria-hidden="true">
                <Icon name="camera" />
              </span>
              <span className="lb-doc-t">
                <span className="lb-doc-n">{item.fileName}</span>
                <span className="lb-doc-m">
                  Photo <span className="lb-chip-soft">Still processing</span>
                </span>
              </span>
            </li>
          ))}
          {documents.map((item) => (
            <PdfRow
              key={item.id}
              api={api}
              target={targetOf(item)}
              item={item}
              onEdit={edit(item)}
            />
          ))}
        </ul>
      )}
      {links.length > 0 && (
        <ul className="lb-links" aria-label="Links">
          {links.map((item) => (
            <NoteLink key={item.id} item={item} onEdit={edit(item)} />
          ))}
        </ul>
      )}
      {total > SHOWN_FIRST && (
        <button
          type="button"
          className="lb-btn lb-small lb-fold"
          aria-expanded={expanded}
          aria-controls={listId}
          onClick={() => {
            setExpanded(!expanded);
          }}
        >
          {expanded ? 'Show fewer' : `Show all ${String(total)} attachments`}
        </button>
      )}
      {viewing !== null && (
        <PhotoViewer
          api={api}
          projectId={projectId}
          noteId={note.id}
          photos={ordered.photos}
          startIndex={viewing}
          projectTitle={projectTitle}
          author={note.authorName}
          timeZone={timeZone}
          onEdit={edit}
          onClose={() => {
            setViewing(null);
          }}
        />
      )}
      {editingItem !== undefined && onSaveText !== undefined && (
        <AttachmentTextDialog
          item={editingItem}
          onSave={onSaveText}
          onClose={() => {
            setEditing(null);
          }}
        />
      )}
    </div>
  );
}

const photoName = (photo: Attachment) => {
  const caption = photo.caption?.trim();
  return caption !== undefined && caption !== '' ? caption : photo.fileName;
};

function MoneyBadge({ onPhoto = false }: { onPhoto?: boolean }) {
  return (
    <span className={`lb-moneytag${onPhoto ? 'lb-badge' : ''}`}>
      <Icon name="lock" />
      Money
      <span className="sr-only"> (Editor and Owner only)</span>
    </span>
  );
}

interface TileProps {
  api: ReadApi;
  target: ReadTarget;
  photo: Attachment;
  position: number;
  count: number;
  onOpen: () => void;
}

function PhotoTile({ api, target, photo, position, count, onOpen }: TileProps) {
  const { seen, ref } = useSeen();
  const { url } = useReadLink(api, target, seen);
  const [broken, setBroken] = useState(false);
  const name = photoName(photo);
  return (
    <button
      ref={ref}
      type="button"
      className="lb-thumb"
      aria-haspopup="dialog"
      onClick={onOpen}
    >
      <span className="lb-frame">
        {url !== null && !broken ? (
          <img
            src={url}
            alt=""
            loading="lazy"
            decoding="async"
            onError={() => {
              setBroken(true);
            }}
          />
        ) : (
          <span className="lb-ph" aria-hidden="true">
            <Icon name="camera" className="lb-ph-ic" />
          </span>
        )}
        {photo.isMoney && <MoneyBadge onPhoto />}
      </span>
      <span className="sr-only">
        Open photo {position + 1} of {count}: {name}
      </span>
    </button>
  );
}

function PdfRow({
  api,
  target,
  item,
  onEdit,
}: {
  api: ReadApi;
  target: ReadTarget;
  item: Attachment;
  onEdit: (() => void) | undefined;
}) {
  const processing = item.status !== 'Ready';
  const { seen, ref } = useSeen();
  const { url } = useReadLink(api, target, seen && !processing);
  return (
    <li className="lb-doc-row" ref={ref}>
      <span className="lb-doc-ic" aria-hidden="true">
        <Icon name="doc" />
        <span>PDF</span>
      </span>
      <span className="lb-doc-t">
        <span className="lb-doc-n">{item.fileName}</span>
        {item.caption !== undefined &&
          item.caption !== null &&
          item.caption !== '' && (
            <span className="lb-doc-m">{item.caption}</span>
          )}
        <span className="lb-doc-m">
          PDF · {formatSize(toNumber(item.sizeBytes))}
          {processing && <span className="lb-chip-soft">Still processing</span>}
        </span>
        {item.isMoney && <MoneyBadge />}
      </span>
      <span className="lb-doc-acts">
        {processing ? (
          <button
            type="button"
            className="lb-btn lb-small"
            aria-disabled="true"
          >
            Open PDF
            <span className="sr-only"> {item.fileName}, still processing</span>
          </button>
        ) : url !== null ? (
          <a
            className="lb-btn lb-small"
            href={url}
            target="_blank"
            rel="noopener"
          >
            Open PDF
            <Icon name="external" className="lb-ext" />
            <span className="sr-only">
              {' '}
              {item.fileName} (opens in a new tab)
            </span>
          </a>
        ) : (
          <button
            type="button"
            className="lb-btn lb-small"
            onClick={() => {
              // Not asked for yet (or it ran out): ask now, then open it.
              const opened = window.open('about:blank', '_blank');
              void loadLink(api, target).then((fresh) => {
                if (opened === null) {
                  return;
                }
                if (fresh === null) {
                  opened.close();
                } else {
                  opened.opener = null;
                  opened.location.href = fresh;
                }
              });
            }}
          >
            Open PDF<span className="sr-only"> {item.fileName}</span>
          </button>
        )}
        {onEdit !== undefined && <EditButton item={item} onClick={onEdit} />}
      </span>
    </li>
  );
}

interface ViewerProps {
  api: ReadApi;
  projectId: string;
  noteId: string;
  photos: readonly Attachment[];
  startIndex: number;
  projectTitle: string;
  author: string;
  timeZone: string;
  onEdit: (item: Attachment) => (() => void) | undefined;
  onClose: () => void;
}

// The larger view: always dark, arrow keys move between photos and wrap round,
// Esc closes (Modal returns the focus).
function PhotoViewer(props: ViewerProps) {
  const {
    api,
    projectId,
    noteId,
    photos,
    startIndex,
    projectTitle,
    author,
    timeZone,
    onEdit,
    onClose,
  } = props;
  const [index, setIndex] = useState(startIndex);
  const photo = photos[index];
  const many = photos.length > 1;
  const step = (delta: number) => {
    setIndex((current) => (current + delta + photos.length) % photos.length);
  };
  if (photo === undefined) {
    return null;
  }
  const editPhoto = onEdit(photo);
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
            <ViewerImage
              key={photo.id}
              api={api}
              target={{ projectId, noteId, attachmentId: photo.id }}
              alt={photoName(photo)}
            />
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
            <span className="lb-lb-cap">{photoName(photo)}</span>
            <br />
            <span className="lb-lb-meta">{author}</span>
            {editPhoto !== undefined && (
              <>
                {' '}
                <EditButton item={photo} onClick={editPhoto} />
              </>
            )}
            {photo.isMoney && (
              <>
                {' '}
                <MoneyBadge />
              </>
            )}
            {photo.capture !== undefined && photo.capture !== null && (
              <span className="lb-lb-capture">
                <Icon name="pin" />
                {photo.capture.capturedAt !== null && (
                  <span>
                    Taken {formatStamp(photo.capture.capturedAt, timeZone)}
                    .{' '}
                  </span>
                )}
                <span>
                  {photo.capture.latitude === null ||
                  photo.capture.longitude === null
                    ? 'No location in this photo.'
                    : 'Photo location is saved.'}
                </span>
              </span>
            )}
          </figcaption>
        </figure>
        {many && (
          <p className="lb-lb-hint">
            Left and right arrow keys move between photos. Esc closes.
          </p>
        )}
      </div>
    </Modal>
  );
}

function ViewerImage({
  api,
  target,
  alt,
}: {
  api: ReadApi;
  target: ReadTarget;
  alt: string;
}) {
  const { url, failed } = useReadLink(api, target, true);
  if (failed) {
    return (
      <p className="lb-lb-meta">
        This photo can’t be loaded right now. Close and open it again.
      </p>
    );
  }
  return url === null ? (
    <span
      className="lb-ph lb-ph-large"
      role="img"
      aria-label={`${alt} (loading)`}
    >
      <Icon name="camera" className="lb-ph-ic" />
    </span>
  ) : (
    <img className="lb-photo" src={url} alt={alt} />
  );
}
