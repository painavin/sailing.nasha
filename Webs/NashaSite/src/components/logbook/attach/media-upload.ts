/*
 * Module Name
 *
 *      media-upload.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Sending one photo or PDF: ask the API for a slot, write the file
 *      straight to the blob link it hands out, then say it is done. A PDF goes
 *      up in blocks and a failed block is tried again; a link that has run out
 *      is renewed.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The browser pieces (XMLHttpRequest, the Azure SDK) are passed in, so this
// module is plain and tested without a network.
import type { ApiFailure, ApiResult, Attachment } from '../data/logbook-api';
import { toNumber } from '../data/logbook-api';
import {
  errorNameOf,
  reportClientEvent,
  type ClientEvent,
} from '../../../lib/client-log';
import { withReference } from '../../../lib/trace-reference';

export interface UploadGrant {
  url: string;
  method: string;
  headers: Readonly<Record<string, string>>;
  expiresAt: string;
  blockUpload: boolean;
  blockSizeBytes: number | string;
}

export interface UploadSlot {
  attachment: Attachment;
  // Null for a link: it is Ready at once and has nothing to upload.
  upload: UploadGrant | null;
  // Sent for a note only; an inventory item has no etag.
  noteEtag?: string;
}

export interface UploadRequest {
  kind: 'Photo' | 'Document';
  fileName: string;
  contentType: string;
  sizeBytes: number;
  isMoney: boolean;
  caption: string | null;
  capture: {
    capturedAt: string | null;
    latitude: number | null;
    longitude: number | null;
  } | null;
}

// A link is added through the same route as a file, with an address and a
// title and none of the file fields.
export interface LinkRequest {
  kind: 'Link';
  sizeBytes: 0;
  isMoney: false;
  url: string;
  title: string | null;
}

// What the browser must do for a file; nothing here knows about the API.
export interface Transfer {
  // One write of the whole file, with the grant's headers.
  put: (
    grant: UploadGrant,
    data: Blob,
    onProgress: (sentBytes: number) => void,
    signal?: AbortSignal,
  ) => Promise<void>;
  // Block upload against the grant's link.
  blocks: (grant: UploadGrant) => Promise<BlockTarget>;
  sleep: (milliseconds: number) => Promise<void>;
  now: () => number;
}

export interface BlockTarget {
  stage: (blockId: string, data: Blob) => Promise<void>;
  commit: (blockIds: string[], contentType: string) => Promise<void>;
}

export interface UploadApi {
  requestUpload: (body: UploadRequest) => Promise<ApiResult<UploadSlot>>;
  renewUpload: (attachmentId: string) => Promise<ApiResult<UploadSlot>>;
  // The owner's record after the file is ready (a note or an inventory item).
  completeUpload: (attachmentId: string) => Promise<ApiResult<unknown>>;
  // Clears a slot that will not be used; the answer doesn't matter (the server
  // may already have removed it).
  discardUpload: (attachmentId: string) => Promise<unknown>;
}

// A write to blob storage that was refused or lost; 403 means the link has run
// out.
export class TransferError extends Error {
  readonly status: number | null;
  // What the storage service or the browser called the failure; reported, never
  // shown.
  readonly errorCode: string | undefined;
  readonly errorName: string | undefined;
  constructor(
    message: string,
    status: number | null,
    detail: {
      errorCode?: string | undefined;
      errorName?: string | undefined;
    } = {},
  ) {
    super(message);
    this.name = 'TransferError';
    this.status = status;
    this.errorCode = detail.errorCode;
    this.errorName = detail.errorName;
  }
}

const PHOTO_OR_PDF = new Set(['image/jpeg', 'image/webp', 'application/pdf']);

// Tells the server why a step failed: coarse facts only, never the file name,
// link or caption.
function reportUpload(
  step: NonNullable<ClientEvent['step']>,
  error: unknown,
  extra: Partial<ClientEvent>,
): void {
  const transfer = error instanceof TransferError ? error : null;
  reportClientEvent({
    event: 'upload.failed',
    step,
    errorName: transfer?.errorName ?? errorNameOf(error),
    ...(transfer?.status === null || transfer === null
      ? {}
      : { status: transfer.status }),
    ...(transfer?.errorCode === undefined
      ? {}
      : { errorCode: transfer.errorCode }),
    ...extra,
  });
}

function reportApiRefusal(
  event: 'upload.failed' | 'upload.link-renew-failed',
  step: NonNullable<ClientEvent['step']>,
  failure: ApiFailure,
  extra: Partial<ClientEvent> = {},
): void {
  reportClientEvent({
    event,
    step,
    status: failure.status,
    ...(failure.reference === undefined
      ? {}
      : { reference: failure.reference }),
    ...extra,
  });
}

const knownType = (contentType: string): Pick<ClientEvent, 'contentType'> =>
  PHOTO_OR_PDF.has(contentType)
    ? { contentType: contentType as 'image/jpeg' }
    : {};

// Kept on the item across tries, so "Try again" carries on from the blocks
// already there.
export interface UploadResume {
  slot: UploadSlot | null;
  stagedBlocks: Set<number>;
  uploaded: boolean;
}

export const newResume = (): UploadResume => ({
  slot: null,
  stagedBlocks: new Set(),
  uploaded: false,
});

export type UploadOutcome =
  { ok: true; note: unknown } | { ok: false; message: string };

export const BLOCK_TRIES = 4;
// A link with less than this left is renewed before it is used.
export const RENEW_BEFORE_MS = 60_000;
const BLOCK_PAUSE_MS = 500;

export function blockCount(sizeBytes: number, blockSize: number): number {
  return Math.max(1, Math.ceil(sizeBytes / blockSize));
}

// Fixed width, so every id is the same length as Azure requires; the base64 of
// the number.
export function blockId(blockIdx: number): string {
  return btoa(String(blockIdx).padStart(8, '0'));
}

export async function uploadBlocks(
  target: BlockTarget,
  data: Blob,
  blockSize: number,
  resume: UploadResume,
  contentType: string,
  transfer: Pick<Transfer, 'sleep'>,
  onProgress: (sentBytes: number) => void,
): Promise<void> {
  const total = blockCount(data.size, blockSize);
  const ids: string[] = [];
  for (let blockIdx = 0; blockIdx < total; blockIdx += 1) {
    const start = blockIdx * blockSize;
    const end = Math.min(data.size, start + blockSize);
    ids.push(blockId(blockIdx));
    if (!resume.stagedBlocks.has(blockIdx)) {
      await stageWithRetries(
        target,
        ids[blockIdx] ?? '',
        data.slice(start, end),
        transfer,
        {
          blockIdx,
          blockCount: total,
          contentType,
        },
      );
      resume.stagedBlocks.add(blockIdx);
    }
    onProgress(end);
  }
  try {
    await target.commit(ids, contentType);
  } catch (error) {
    reportUpload('commit', error, {
      blockCount: total,
      bytes: data.size,
      ...knownType(contentType),
    });
    throw error;
  }
}

interface StageContext {
  blockIdx: number;
  blockCount: number;
  contentType: string;
}

async function stageWithRetries(
  target: BlockTarget,
  id: string,
  part: Blob,
  transfer: Pick<Transfer, 'sleep'>,
  context: StageContext,
): Promise<void> {
  for (let attempt = 1; ; attempt += 1) {
    try {
      await target.stage(id, part);
      return;
    } catch (error) {
      reportUpload('block', error, {
        blockIndex: context.blockIdx,
        blockCount: context.blockCount,
        bytes: part.size,
        attempt,
        ...knownType(context.contentType),
      });
      // A link that ran out won't work on the next try either: let the caller
      // renew it.
      const expired = error instanceof TransferError && error.status === 403;
      if (expired || attempt >= BLOCK_TRIES) {
        throw error;
      }
      await transfer.sleep(BLOCK_PAUSE_MS * attempt);
    }
  }
}

export function failureText(failure: ApiFailure): string {
  // A sign-in that has ended needs no reference: nothing failed on our side.
  return failure.kind === 'unauthorized'
    ? failureBase(failure)
    : withReference(failureBase(failure), failure.reference);
}

function failureBase(failure: ApiFailure): string {
  switch (failure.kind) {
    case 'validation':
      return failure.problem?.detail ?? 'The file wasn’t accepted.';
    case 'unauthorized':
      return 'Your sign-in has ended. Sign in again, then press Try again.';
    case 'forbidden':
      return 'Your account can’t add files. Editors and the Owner can.';
    case 'notFound':
      return 'This is no longer in the logbook or inventory, so the file couldn’t be added.';
    case 'conflict':
      return 'Someone changed this at the same moment. Press Try again.';
    case 'failed':
      return failure.status === 0
        ? 'The logbook couldn’t be reached. Check the connection, then press Try again.'
        : `The logbook answered with an error (HTTP ${String(failure.status)}). Press Try again in a moment.`;
  }
}

function transferText(error: unknown): string {
  if (error instanceof TransferError) {
    return error.status === 403
      ? 'The upload link was refused. Press Try again.'
      : error.status === null
        ? 'The upload was interrupted. Check the connection, then press Try again; it carries on from where it stopped.'
        : `The storage service answered with an error (HTTP ${String(error.status)}). Press Try again in a moment.`;
  }
  return error instanceof Error
    ? error.message
    : 'The upload failed. Press Try again.';
}

interface FileToUpload {
  data: Blob;
  request: UploadRequest;
  resume: UploadResume;
}

// One file, start to finish. Never throws for a refusal or a lost connection:
// the outcome says what to show.
export async function uploadFile(
  file: FileToUpload,
  api: UploadApi,
  transfer: Transfer,
  onProgress: (sentBytes: number) => void,
): Promise<UploadOutcome> {
  const { resume } = file;
  if (resume.slot === null) {
    const requested = await api.requestUpload(file.request);
    if (!requested.ok) {
      reportApiRefusal('upload.failed', 'request', requested, {
        bytes: file.request.sizeBytes,
        ...knownType(file.request.contentType),
      });
      return { ok: false, message: failureText(requested) };
    }
    resume.slot = requested.data;
  }
  const attachmentId = resume.slot.attachment.id;

  const renew = async (): Promise<string | null> => {
    const renewed = await api.renewUpload(attachmentId);
    if (!renewed.ok) {
      reportApiRefusal('upload.link-renew-failed', 'renew', renewed);
      return failureText(renewed);
    }
    resume.slot = renewed.data;
    return null;
  };

  if (!resume.uploaded) {
    let renewals = 0;
    for (;;) {
      const grant = resume.slot.upload;
      if (grant === null) {
        return {
          ok: false,
          message: 'The logbook gave no address to send the file to.',
        };
      }
      if (
        Date.parse(grant.expiresAt) - transfer.now() < RENEW_BEFORE_MS &&
        renewals === 0
      ) {
        renewals += 1;
        const problem = await renew();
        if (problem !== null) {
          return { ok: false, message: problem };
        }
        continue;
      }
      try {
        await send(file, grant, transfer, onProgress, resume);
        resume.uploaded = true;
        break;
      } catch (error) {
        // The link ran out mid-way: one fresh link, then give up so the person
        // can see why.
        if (
          error instanceof TransferError &&
          error.status === 403 &&
          renewals < 2
        ) {
          renewals += 1;
          const problem = await renew();
          if (problem !== null) {
            return { ok: false, message: problem };
          }
          continue;
        }
        return { ok: false, message: transferText(error) };
      }
    }
  }

  const done = await api.completeUpload(attachmentId);
  if (!done.ok) {
    reportApiRefusal('upload.failed', 'complete', done, {
      bytes: file.request.sizeBytes,
      ...knownType(file.request.contentType),
    });
    // The server refused the file (and removed it, or never had it): a new
    // request starts clean.
    if (done.kind === 'validation' || done.kind === 'notFound') {
      await api.discardUpload(attachmentId);
      resume.slot = null;
      resume.stagedBlocks.clear();
      resume.uploaded = false;
    }
    return { ok: false, message: failureText(done) };
  }
  return { ok: true, note: done.data };
}

async function send(
  file: FileToUpload,
  grant: UploadGrant,
  transfer: Transfer,
  onProgress: (sentBytes: number) => void,
  resume: UploadResume,
): Promise<void> {
  const blockSize = toNumber(grant.blockSizeBytes);
  // Photos are small and one write; so is any file the storage can't take in
  // blocks.
  if (
    !grant.blockUpload ||
    file.data.size <= blockSize ||
    file.request.kind === 'Photo'
  ) {
    try {
      await transfer.put(grant, file.data, onProgress);
    } catch (error) {
      reportUpload('put', error, {
        bytes: file.data.size,
        ...knownType(file.request.contentType),
      });
      throw error;
    }
    return;
  }
  const target = await transfer.blocks(grant);
  await uploadBlocks(
    target,
    file.data,
    blockSize,
    resume,
    file.request.contentType,
    transfer,
    onProgress,
  );
}
