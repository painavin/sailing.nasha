/*
 * Module Name
 *
 *      post-media.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 5
 *      docs/architecture/content/posts.md section 5.6
 *
 * Abstract
 *
 *      Uploads one photo to a post over the logbook's browser pipeline: shrink
 *      and re-encode with the default strip mode (location and metadata
 *      dropped), ask route 4, write to the grant's link, tell route 5. Photos
 *      go one at a time. The API is passed in; the types below are the
 *      generated ones (routes 4 and 5).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type {
  ApiFailure,
  ApiResult,
} from '../components/logbook/data/logbook-api';
import { DEFAULT_MEDIA_LIMITS } from '../components/logbook/attach/limits';
import type { MediaLimits } from '../components/logbook/attach/limits';
import { browserCodec } from '../components/logbook/attach/photo-codec';
import {
  PhotoError,
  preparePhoto,
  type PhotoCodec,
} from '../components/logbook/attach/photo';
import { browserTransfer } from '../components/logbook/attach/media-transfer';
import {
  TransferError,
  type Transfer,
} from '../components/logbook/attach/media-upload';
import type { Schemas } from '../api/client';
import { reportClientEvent } from './client-log';
import { withReference } from './trace-reference';

export type PostMediaUploadRequest = Schemas['PostMediaUploadRequest'];

export type PostMediaUploadAnswer = Schemas['PostMediaUploadResponse'];

export type PostMediaCompleteAnswer = Schemas['PostMediaCompleteResponse'];

export interface PostMediaApi {
  requestUpload: (
    postId: string,
    body: PostMediaUploadRequest,
  ) => Promise<ApiResult<PostMediaUploadAnswer>>;
  completeUpload: (
    postId: string,
    mediaId: string,
  ) => Promise<ApiResult<PostMediaCompleteAnswer>>;
}

export interface PostPhotoDeps {
  api: PostMediaApi;
  codec?: PhotoCodec | undefined;
  transfer?: Transfer | undefined;
  limits?: Pick<MediaLimits, 'maxPhotoBytes' | 'photoLongEdgePx'> | undefined;
  // The share of the file sent so far (0 to 1), and a way to cancel the
  // transfer.
  onProgress?: ((fraction: number) => void) | undefined;
  signal?: AbortSignal | undefined;
}

export type PostPhotoOutcome =
  | {
      ok: true;
      mediaId: string;
      url: string | null;
      fileName: string;
      sizeBytes: number;
    }
  | { ok: false; message: string };

const BUSY =
  'The post is being saved at the moment. Press Try again in a moment.';
const REJECTED = 'The server didn’t accept the photo. Choose it again.';

// Why a call to the posts API failed, in words; 409 is the store being busy.
export function postFailureText(failure: ApiFailure): string {
  switch (failure.kind) {
    case 'unauthorized':
      return 'Your sign-in has ended. Sign in again, then press Try again.';
    case 'forbidden':
      return 'Your account can’t add photos. Editors and the Owner can.';
    case 'notFound':
      return 'The post is no longer there, so the photo couldn’t be added.';
    case 'validation':
      return withReference(
        failure.problem?.detail ?? REJECTED,
        failure.reference,
      );
    case 'conflict':
    case 'failed':
      if (failure.status === 409) {
        return BUSY;
      }
      return failure.status === 0
        ? 'The server couldn’t be reached. Check the connection, then press Try again.'
        : withReference(
            `The server answered with an error (HTTP ${String(failure.status)}). Press Try again in a moment.`,
            failure.reference,
          );
  }
}

function transferText(error: unknown): string {
  if (error instanceof TransferError) {
    return error.status === 403
      ? 'The upload link was refused. Press Try again.'
      : error.status === null
        ? 'The upload was interrupted. Check the connection, then press Try again.'
        : `The storage service answered with an error (HTTP ${String(error.status)}). Press Try again in a moment.`;
  }
  return error instanceof Error
    ? error.message
    : 'The upload failed. Press Try again.';
}

// One photo, start to finish. Never throws for a refusal or a lost connection:
// the outcome says what to show.
export async function uploadPostPhoto(
  file: File,
  postId: string,
  deps: PostPhotoDeps,
): Promise<PostPhotoOutcome> {
  let prepared;
  try {
    // The default mode strips location and metadata: a post photo may become
    // public later.
    prepared = await preparePhoto(file, deps.codec ?? browserCodec, {
      limits: deps.limits ?? DEFAULT_MEDIA_LIMITS,
    });
  } catch (error) {
    return {
      ok: false,
      message:
        error instanceof PhotoError ? error.message : transferText(error),
    };
  }

  return sendBlob(
    prepared.blob,
    {
      fileName: prepared.fileName,
      contentType: 'image/jpeg',
      sizeBytes: prepared.blob.size,
    },
    postId,
    deps,
  );
}

// The default largest PDF; the server holds the real limit and answers 400
// above it.
export const PDF_MAX_BYTES = 50 * 1024 * 1024;

const PDF_MAGIC = '%PDF-';

// A PDF goes up as it is (never rewritten, so never cleaned): its first bytes
// and size are checked here for a quick answer, and again by the server.
export async function uploadPostPdf(
  file: File,
  postId: string,
  deps: PostPhotoDeps,
): Promise<PostPhotoOutcome> {
  if (file.size < 1 || file.size > PDF_MAX_BYTES) {
    return {
      ok: false,
      message: `A PDF can be up to ${String(PDF_MAX_BYTES / (1024 * 1024))} MiB.`,
    };
  }
  const head: string = await file.slice(0, PDF_MAGIC.length).text();
  if (head !== PDF_MAGIC) {
    return { ok: false, message: 'That file is not a PDF.' };
  }
  return sendBlob(
    file,
    {
      fileName: file.name,
      contentType: 'application/pdf',
      sizeBytes: file.size,
    },
    postId,
    deps,
  );
}

async function sendBlob(
  blob: Blob,
  request: PostMediaUploadRequest,
  postId: string,
  deps: PostPhotoDeps,
): Promise<PostPhotoOutcome> {
  const transfer = deps.transfer ?? browserTransfer;
  // An expired link is not renewed: the same call asks again once, for a new
  // photo id and a new link.
  for (let attempt = 1; ; attempt += 1) {
    const requested = await deps.api.requestUpload(postId, request);
    if (!requested.ok) {
      reportClientEvent({
        event: 'upload.failed',
        step: 'request',
        status: requested.status,
      });
      return { ok: false, message: postFailureText(requested) };
    }
    const { media, upload } = requested.data;
    try {
      await transfer.put(
        upload,
        blob,
        (sentBytes) => {
          deps.onProgress?.(Math.min(1, sentBytes / Math.max(1, blob.size)));
        },
        deps.signal,
      );
    } catch (error) {
      reportClientEvent({
        event: 'upload.failed',
        step: 'put',
        ...(error instanceof TransferError && error.status !== null
          ? { status: error.status }
          : {}),
      });
      if (
        error instanceof TransferError &&
        error.status === 403 &&
        attempt < 2
      ) {
        continue;
      }
      return { ok: false, message: transferText(error) };
    }

    const done = await deps.api.completeUpload(postId, media.mediaId);
    if (!done.ok) {
      reportClientEvent({
        event: 'upload.failed',
        step: 'complete',
        status: done.status,
      });
      return { ok: false, message: postFailureText(done) };
    }
    return {
      ok: true,
      mediaId: done.data.media.mediaId,
      url: done.data.media.url,
      fileName: done.data.media.fileName,
      sizeBytes: blob.size,
    };
  }
}

// Several photos chosen at once go ONE AT A TIME, each finished before the next
// starts; a failure stops the rest.
export async function uploadPostPhotos(
  files: readonly File[],
  postId: string,
  deps: PostPhotoDeps,
  onEach: (file: File, outcome: PostPhotoOutcome) => void = () => undefined,
): Promise<PostPhotoOutcome[]> {
  const outcomes: PostPhotoOutcome[] = [];
  for (const file of files) {
    const outcome = await uploadPostPhoto(file, postId, deps);
    outcomes.push(outcome);
    onEach(file, outcome);
    if (!outcome.ok) {
      break;
    }
  }
  return outcomes;
}
