/*
 * Module Name
 *
 *      media-transfer.ts
 *
 * Abstract
 *
 *      The browser's half of an upload (media-upload.ts): an XMLHttpRequest
 *      write with progress, and Azure's own SDK for block upload.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  TransferError,
  type BlockTarget,
  type Transfer,
  type UploadGrant,
} from './media-upload';

function put(
  grant: UploadGrant,
  data: Blob,
  onProgress: (sentBytes: number) => void,
  signal?: AbortSignal,
): Promise<void> {
  return new Promise<void>((resolve, reject) => {
    const request = new XMLHttpRequest();
    request.open(grant.method, grant.url);
    for (const [name, value] of Object.entries(grant.headers)) {
      request.setRequestHeader(name, value);
    }
    request.upload.onprogress = (event) => {
      onProgress(event.loaded);
    };
    request.onload = () => {
      if (request.status >= 200 && request.status < 300) {
        resolve();
      } else {
        // Readable only if the container's CORS rule exposes it; otherwise null
        // and the status alone is reported.
        reject(
          new TransferError(
            `The storage service refused the file (${String(request.status)}).`,
            request.status,
            {
              errorCode:
                request.getResponseHeader('x-ms-error-code') ?? undefined,
              errorName: 'HttpError',
            },
          ),
        );
      }
    };
    request.onerror = () => {
      // A fetch blocked by CORS or the page's CSP, a dropped connection and an
      // offline browser all end here.
      reject(
        new TransferError('The connection was lost.', null, {
          errorName: 'NetworkError',
        }),
      );
    };
    request.onabort = () => {
      reject(
        new TransferError('The upload was cancelled.', null, {
          errorName: 'AbortError',
        }),
      );
    };
    signal?.addEventListener('abort', () => {
      request.abort();
    });
    request.send(data);
  });
}

// The SDK is large and only a PDF over one block needs it, so it loads on
// demand.
async function blocks(grant: UploadGrant): Promise<BlockTarget> {
  const { AnonymousCredential, BlockBlobClient, RestError, newPipeline } =
    await import('@azure/storage-blob');
  // The block loop in media-upload.ts is the one that retries; the SDK's own
  // retries would stack on top of it.
  const client = new BlockBlobClient(
    grant.url,
    newPipeline(new AnonymousCredential(), { retryOptions: { maxTries: 1 } }),
  );
  const wrap = (error: unknown): never => {
    throw new TransferError(
      error instanceof Error ? error.message : 'The upload failed.',
      error instanceof RestError && error.statusCode !== undefined
        ? error.statusCode
        : null,
      {
        errorName: error instanceof Error ? error.name : 'Error',
        ...(error instanceof RestError && error.code !== undefined
          ? { errorCode: error.code }
          : {}),
      },
    );
  };
  return {
    stage: async (blockId, data) => {
      try {
        await client.stageBlock(blockId, data, data.size);
      } catch (error) {
        wrap(error);
      }
    },
    commit: async (blockIds, contentType) => {
      try {
        await client.commitBlockList(blockIds, {
          blobHTTPHeaders: { blobContentType: contentType },
        });
      } catch (error) {
        wrap(error);
      }
    },
  };
}

export const browserTransfer: Transfer = {
  put,
  blocks,
  sleep: (milliseconds) =>
    new Promise<void>((resolve) => {
      setTimeout(resolve, milliseconds);
    }),
  now: () => Date.now(),
};
