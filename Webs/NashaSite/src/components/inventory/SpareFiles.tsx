/*
 * Module Name
 *
 *      SpareFiles.tsx
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 7
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *
 * Abstract
 *
 *      An item's files and links. The read-only view draws them as a note's
 *      are drawn; the Files area of the dialog is the note's Attach control
 *      and list, with an item as the owner.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useMemo, type Dispatch, type RefObject } from 'react';
import {
  NoteAttachments,
  type ReadApi,
} from '../logbook/notes/NoteAttachments';
import { isLinkAttachment } from '../logbook/notes/links';
import { writeFailure } from '../logbook/data/session';
import { AttachList, AttachMenu } from '../logbook/attach/AttachPanel';
import {
  countOf,
  type AttachAction,
  type AttachItem,
  type LinkErrors,
} from '../logbook/attach/attach';
import type { AttachTarget } from '../logbook/attach/attach-run';
import type { MediaLimits } from '../logbook/attach/limits';
import type { InventoryApi } from './inventory-api';
import type { Spare } from './inventory-types';

// The file list asks for a note's read address; an item's is the same call.
export function readApiOf(api: InventoryApi): ReadApi {
  return {
    readLink: (_projectId, itemId, attachmentId) =>
      api.readLink(itemId, attachmentId),
  };
}

export function targetOf(api: InventoryApi, itemId: string): AttachTarget {
  return {
    requestUpload: (body) => api.requestUpload(itemId, body),
    addLink: (body) => api.requestUpload(itemId, body),
    renewUpload: (attachmentId) => api.renewUpload(itemId, attachmentId),
    completeUpload: (attachmentId) => api.completeUpload(itemId, attachmentId),
    discardUpload: (attachmentId) => api.deleteAttachment(itemId, attachmentId),
    removeFile: (attachmentId) => api.deleteAttachment(itemId, attachmentId),
  };
}

// The read-only view: photos in the grid, then PDFs and links as cards.
export function SpareFilesView(props: {
  api: InventoryApi;
  spare: Spare;
  timeZone: string;
  // Given to Editor and Owner: the item with its changed caption or title.
  onChanged?: ((spare: Spare) => void) | undefined;
}) {
  const { api, spare, timeZone, onChanged } = props;
  const readApi = useMemo(() => readApiOf(api), [api]);
  const attachments = spare.attachments ?? [];
  if (attachments.length === 0) {
    return null;
  }
  return (
    <section
      aria-labelledby="sp-files-h"
      className="lb-panel inv-card inv-files"
    >
      <div className="lb-panel-head">
        <h3 id="sp-files-h" className="lb-panel-h">
          Files
        </h3>
        <span className="lb-count">{attachments.length}</span>
      </div>
      <div className="inv-card-body">
        <NoteAttachments
          api={readApi}
          projectId=""
          projectTitle={spare.name}
          note={{ id: spare.id, attachments, authorName: '' }}
          timeZone={timeZone}
          onSaveText={
            onChanged === undefined
              ? undefined
              : async (item, text) => {
                  const saved = await api.updateAttachment(
                    spare.id,
                    item.id,
                    isLinkAttachment(item)
                      ? { title: text }
                      : { caption: text },
                  );
                  if (!saved.ok) {
                    return writeFailure(saved).message;
                  }
                  onChanged(saved.data);
                  return null;
                }
          }
        />
      </div>
    </section>
  );
}

interface AreaProps {
  items: readonly AttachItem[];
  dispatch: Dispatch<AttachAction>;
  canSeeMoney: boolean;
  limits: MediaLimits;
  linkErrors: LinkErrors;
  // The item is saved: only the files still to go can change.
  locked: boolean;
  busy: boolean;
  onRetry: () => void;
  attachRef: RefObject<HTMLButtonElement | null>;
}

const PREFIX = 'sp-attach';

// The Files area of the Add and Edit dialog.
export function SpareFilesArea(props: AreaProps) {
  const { items, dispatch, limits, linkErrors, locked, busy } = props;
  return (
    <section aria-labelledby="sp-files-area-h" className="inv-files">
      <div className="lb-attach-row">
        <h3 id="sp-files-area-h" className="inv-history-h">
          Files
        </h3>
        <AttachMenu
          idPrefix={PREFIX}
          dispatch={dispatch}
          count={countOf(items)}
          limits={limits}
          disabled={locked || busy}
          buttonRef={props.attachRef}
        />
      </div>
      <AttachList
        idPrefix={PREFIX}
        items={items}
        dispatch={dispatch}
        canSeeMoney={props.canSeeMoney}
        linkErrors={linkErrors}
        locked={locked || busy}
        onRetry={props.onRetry}
        attachRef={props.attachRef}
      />
      {linkErrors.total !== undefined && (
        <p className="lb-field-err" role="alert">
          {linkErrors.total}
        </p>
      )}
    </section>
  );
}

export const FILES_PREFIX = PREFIX;
