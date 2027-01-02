/*
 * Module Name
 *
 *      attach-run.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *      docs/architecture/logbook/logbook.md section 4
 *
 * Abstract
 *
 *      What happens to the Attach list once the note itself is saved: files
 *      taken off the note go, then new files and links are added one at a time. Failures
 *      stay on their rows so the person can try again or remove them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Dispatch } from 'react';
import {
  attachmentsToRemove,
  linkRequestOf,
  runUploads,
  uploadRequestOf,
  type AttachAction,
  type AttachItem,
} from './attach';
import type { ApiResult, LogbookApi } from '../data/logbook-api';
import { browserTransfer } from './media-transfer';
import {
  failureText,
  uploadFile,
  type LinkRequest,
  type Transfer,
  type UploadApi,
  type UploadOutcome,
} from './media-upload';

// The attachment routes of whatever owns them: a note, or an inventory item.
export interface AttachTarget extends UploadApi {
  addLink: (body: LinkRequest) => Promise<ApiResult<unknown>>;
  removeFile: (attachmentId: string) => Promise<ApiResult<unknown>>;
}

interface RunOptions {
  target: AttachTarget;
  items: readonly AttachItem[];
  dispatch: Dispatch<AttachAction>;
  transfer?: Transfer;
  // A text-less note must never be down to no attachments mid-way, so new files
  // go up before old ones come off.
  removeLast?: boolean;
}

interface FinishOptions extends Omit<RunOptions, 'target'> {
  api: LogbookApi;
  projectId: string;
  noteId: string;
}

// How many attachments could not be removed or added, for a note.
export function finishAttachments(options: FinishOptions): Promise<number> {
  const { api, projectId, noteId, ...rest } = options;
  return runAttachments({
    ...rest,
    target: {
      requestUpload: (body) => api.requestUpload(projectId, noteId, body),
      addLink: (body) => api.requestUpload(projectId, noteId, body),
      renewUpload: (attachmentId) =>
        api.renewUpload(projectId, noteId, attachmentId),
      completeUpload: (attachmentId) =>
        api.completeUpload(projectId, noteId, attachmentId),
      discardUpload: (attachmentId) =>
        api.deleteAttachment(projectId, noteId, attachmentId),
      removeFile: (attachmentId) =>
        api.deleteAttachment(projectId, noteId, attachmentId),
    },
  });
}

export async function runAttachments(options: RunOptions): Promise<number> {
  const { target, items, dispatch } = options;
  const transfer = options.transfer ?? browserTransfer;

  const removeFiles = async (): Promise<number> => {
    let failed = 0;
    for (const item of attachmentsToRemove(items)) {
      const removed = await target.removeFile(item.existing?.id ?? '');
      if (removed.ok || removed.kind === 'notFound') {
        dispatch({ type: 'drop', key: item.key });
      } else {
        failed += 1;
        dispatch({
          type: 'patch',
          key: item.key,
          patch: { removed: false, message: failureText(removed) },
        });
      }
    }
    return failed;
  };

  const uploadApi: UploadApi = target;
  const sendLink = async (item: AttachItem): Promise<UploadOutcome> => {
    const added = await target.addLink(linkRequestOf(item));
    return added.ok
      ? { ok: true, note: added.data }
      : { ok: false, message: failureText(added) };
  };
  const sendFiles = () =>
    runUploads(
      items,
      (item, onProgress) =>
        item.kind === 'link'
          ? sendLink(item)
          : item.data === null
            ? Promise.resolve({
                ok: false,
                message:
                  'The file is no longer there. Remove it and add it again.',
              })
            : uploadFile(
                {
                  data: item.data,
                  request: uploadRequestOf(item),
                  resume: item.resume,
                },
                uploadApi,
                transfer,
                onProgress,
              ),
      (key, patch) => {
        dispatch({ type: 'patch', key, patch });
      },
    );

  if (options.removeLast === true) {
    const sent = await sendFiles();
    return sent + (await removeFiles());
  }
  const removed = await removeFiles();
  return removed + (await sendFiles());
}
