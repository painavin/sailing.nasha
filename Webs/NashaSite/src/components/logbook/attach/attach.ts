/*
 * Module Name
 *
 *      attach.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *      docs/architecture/logbook/photos-and-attachments.md section 5
 *
 * Abstract
 *
 *      What a note's Attach list holds while the form is open: photos, PDFs and
 *      links as one list, the rules for saving it, and the one-at-a-time upload
 *      run. Plain functions, so the form's behaviour is tested without a
 *      browser.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  checkLinkUrl,
  isLinkAttachment,
  LINK_LIMITS,
  type LinkRowErrors,
} from '../notes/links';
import type { Attachment, NoteLinkBody } from '../data/logbook-api';
import { toNumber } from '../data/logbook-api';
import {
  newResume,
  type UploadOutcome,
  type UploadRequest,
  type UploadResume,
} from './media-upload';
import { DEFAULT_MEDIA_LIMITS } from './limits';
import type { PhotoCapture } from './photo';

export const ATTACHMENTS_PER_NOTE = LINK_LIMITS.perNote;

export type AttachKind = 'photo' | 'pdf' | 'link';
export type ItemPhase =
  'preparing' | 'ready' | 'unreadable' | 'uploading' | 'uploaded' | 'failed';

export interface AttachItem {
  key: string;
  kind: AttachKind;
  phase: ItemPhase;
  fileName: string;
  sizeBytes: number;
  // The prepared photo or the PDF; null for a link and for a file already on
  // the note.
  data: Blob | null;
  previewUrl: string | null;
  caption: string;
  isMoney: boolean;
  capture: PhotoCapture | null;
  // The prepared photo still carries its EXIF, GPS included.
  metadataKept: boolean;
  url: string;
  title: string;
  // The title field stays behind "Add a title" until it is wanted or filled.
  titleShown: boolean;
  sentBytes: number;
  message: string | null;
  resume: UploadResume;
  // A link added from the menu takes the focus when it is drawn.
  autoFocus: boolean;
  // A file or link the note already has (editing); a file marked removed goes
  // when the note is saved.
  existing: Attachment | null;
  removed: boolean;
}

let nextKey = 0;
const makeKey = () => `att-${String((nextKey += 1))}`;

const blank = (kind: AttachKind): AttachItem => ({
  key: makeKey(),
  kind,
  phase: 'ready',
  fileName: '',
  sizeBytes: 0,
  data: null,
  previewUrl: null,
  caption: '',
  isMoney: false,
  capture: null,
  metadataKept: false,
  url: '',
  title: '',
  titleShown: false,
  sentBytes: 0,
  message: null,
  resume: newResume(),
  existing: null,
  removed: false,
  autoFocus: false,
});

export const linkItem = (
  url = '',
  title = '',
  autoFocus = false,
): AttachItem => ({
  ...blank('link'),
  url,
  title,
  titleShown: title !== '',
  autoFocus,
});

export const pdfItem = (
  file: File,
  maxPdfBytes: number = DEFAULT_MEDIA_LIMITS.maxPdfBytes,
): AttachItem => {
  const item = {
    ...blank('pdf'),
    fileName: file.name,
    sizeBytes: file.size,
    data: file,
  };
  if (!/\.pdf$/i.test(file.name) && file.type !== 'application/pdf') {
    return {
      ...item,
      phase: 'unreadable',
      data: null,
      message: 'Only PDF documents can be attached here.',
    };
  }
  if (file.size > maxPdfBytes) {
    return {
      ...item,
      phase: 'unreadable',
      data: null,
      message: `This PDF is over ${String(Math.round((maxPdfBytes / 1024 / 1024) * 10) / 10)} MB.`,
    };
  }
  return file.size === 0
    ? {
        ...item,
        phase: 'unreadable',
        data: null,
        message: 'This PDF is empty.',
      }
    : item;
};

// A photo starts "preparing": the pipeline shrinks it, then it becomes ready
// (or unreadable).
export const photoItem = (file: File): AttachItem => ({
  ...blank('photo'),
  phase: 'preparing',
  fileName: file.name,
  sizeBytes: file.size,
});

export function existingItems(
  attachments: readonly Attachment[],
): AttachItem[] {
  return attachments.map((attachment) => {
    const link = isLinkAttachment(attachment);
    return {
      ...blank(link ? 'link' : attachment.kind === 'Photo' ? 'photo' : 'pdf'),
      phase: 'uploaded' as const,
      fileName: attachment.fileName,
      sizeBytes: toNumber(attachment.sizeBytes),
      caption: attachment.caption ?? '',
      isMoney: attachment.isMoney,
      url: attachment.url ?? '',
      title: attachment.title ?? '',
      titleShown: (attachment.title ?? '') !== '',
      existing: attachment,
    };
  });
}

export type AttachAction =
  | { type: 'add'; items: AttachItem[] }
  | { type: 'patch'; key: string; patch: Partial<AttachItem> }
  // A new item goes; a file already on the note is only marked, and `restore`
  // brings it back.
  | { type: 'remove'; key: string }
  | { type: 'restore'; key: string }
  // Gone for good: a file that was removed from the note on the server.
  | { type: 'drop'; key: string };

export function attachReducer(
  items: AttachItem[],
  action: AttachAction,
): AttachItem[] {
  switch (action.type) {
    case 'add':
      return [...items, ...action.items];
    case 'patch':
      return items.map((item) =>
        item.key === action.key ? { ...item, ...action.patch } : item,
      );
    case 'remove':
      return items.flatMap((item) => {
        if (item.key !== action.key) {
          return [item];
        }
        return item.existing !== null && item.kind !== 'link'
          ? [{ ...item, removed: true }]
          : [];
      });
    case 'restore':
      return items.map((item) =>
        item.key === action.key ? { ...item, removed: false } : item,
      );
    case 'drop':
      return items.filter((item) => item.key !== action.key);
  }
}

const kept = (items: readonly AttachItem[]) =>
  items.filter((item) => !item.removed);

export const countOf = (items: readonly AttachItem[]) => kept(items).length;

export const isPreparing = (items: readonly AttachItem[]) =>
  items.some(
    (item) => item.phase === 'preparing' || item.phase === 'uploading',
  );

export interface LinkErrors {
  rows: Record<string, LinkRowErrors>;
  total?: string;
}

export function validateLinkItems(items: readonly AttachItem[]): LinkErrors {
  const rows: Record<string, LinkRowErrors> = {};
  for (const item of kept(items).filter(
    (candidate) => candidate.kind === 'link',
  )) {
    const errors: LinkRowErrors = {};
    const urlProblem = checkLinkUrl(item.url);
    if (urlProblem !== null) {
      errors.url = urlProblem;
    }
    if (item.title.trim().length > LINK_LIMITS.title) {
      errors.title = `Keep the title to ${String(LINK_LIMITS.title)} characters.`;
    }
    if (errors.url !== undefined || errors.title !== undefined) {
      rows[item.key] = errors;
    }
  }
  return countOf(items) > ATTACHMENTS_PER_NOTE
    ? {
        rows,
        total: `A note can have at most ${String(ATTACHMENTS_PER_NOTE)} attachments.`,
      }
    : { rows };
}

// What stops Save, in words, and which item to put the focus on; null when the
// list can be saved.
export function saveProblem(
  items: readonly AttachItem[],
): { message: string; key: string } | null {
  const busy = kept(items).find(
    (item) => item.phase === 'preparing' || item.phase === 'uploading',
  );
  if (busy !== undefined) {
    return {
      message: 'Wait for the files to finish getting ready, then save.',
      key: busy.key,
    };
  }
  const unreadable = kept(items).find((item) => item.phase === 'unreadable');
  return unreadable === undefined
    ? null
    : {
        message: 'Remove the files that can’t be used, then save.',
        key: unreadable.key,
      };
}

// The note's links as the API takes them: the whole list, so a link taken off
// the list is removed.
export function linksBody(items: readonly AttachItem[]): NoteLinkBody[] {
  return kept(items)
    .filter((item) => item.kind === 'link')
    .map((item) => ({
      url: item.url.trim(),
      title: item.title.trim() === '' ? null : item.title.trim(),
    }));
}

// Files to send, in the order they were added; a file that failed is sent
// again.
export const filesToUpload = (items: readonly AttachItem[]) =>
  items.filter(
    (item) =>
      item.kind !== 'link' &&
      item.existing === null &&
      !item.removed &&
      (item.phase === 'ready' || item.phase === 'failed'),
  );

export const filesToRemove = (items: readonly AttachItem[]) =>
  items.filter((item) => item.removed && item.existing !== null);

export function uploadRequestOf(item: AttachItem): UploadRequest {
  const caption = item.caption.trim();
  return {
    kind: item.kind === 'photo' ? 'Photo' : 'Document',
    fileName: item.fileName,
    contentType: item.kind === 'photo' ? 'image/jpeg' : 'application/pdf',
    sizeBytes: item.data?.size ?? item.sizeBytes,
    isMoney: item.isMoney,
    caption: item.kind === 'photo' && caption !== '' ? caption : null,
    capture: item.kind === 'photo' ? item.capture : null,
  };
}

export const photoSizeText = (sizeBytes: number) =>
  `${String(Math.max(1, Math.round(sizeBytes / 1000)))} KB`;

// Sends the files one after another: each request rewrites the note's document,
// so they never run side by side. Returns how many failed; each item says why
// in its message.
export async function runUploads(
  items: readonly AttachItem[],
  send: (
    item: AttachItem,
    onProgress: (sentBytes: number) => void,
  ) => Promise<UploadOutcome>,
  patch: (key: string, change: Partial<AttachItem>) => void,
): Promise<number> {
  let failed = 0;
  for (const item of filesToUpload(items)) {
    patch(item.key, { phase: 'uploading', message: null, sentBytes: 0 });
    let outcome: UploadOutcome;
    try {
      outcome = await send(item, (sentBytes) => {
        patch(item.key, { sentBytes });
      });
    } catch (error) {
      outcome = {
        ok: false,
        message: error instanceof Error ? error.message : 'The upload failed.',
      };
    }
    if (outcome.ok) {
      patch(item.key, {
        phase: 'uploaded',
        message: null,
        sentBytes: item.data?.size ?? item.sizeBytes,
      });
    } else {
      failed += 1;
      patch(item.key, { phase: 'failed', message: outcome.message });
    }
  }
  return failed;
}
