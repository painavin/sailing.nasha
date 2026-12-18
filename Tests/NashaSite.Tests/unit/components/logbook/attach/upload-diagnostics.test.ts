/*
 * Module Name
 *
 *      upload-diagnostics.test.ts
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      What an upload failure tells the person (a reference) and the server (a
 *      client-log event), and that the event holds nothing private.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import createClient from 'openapi-fetch';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { paths } from '@site/api/schema';
import type { ClientEvent } from '@site/lib/client-log';
import { describeFailure } from '@site/components/logbook/data/forms';
import {
  PhotoError,
  preparePhoto,
  type PhotoCodec,
} from '@site/components/logbook/attach/photo';
import {
  createLogbookApi,
  type ApiFailure,
  type ApiResult,
  type Attachment,
  type Note,
} from '@site/components/logbook/data/logbook-api';
import {
  TransferError,
  failureText,
  newResume,
  uploadFile,
  type BlockTarget,
  type Transfer,
  type UploadApi,
  type UploadRequest,
  type UploadSlot,
} from '@site/components/logbook/attach/media-upload';

const reported = vi.hoisted(() => [] as ClientEvent[]);

vi.mock('@site/lib/client-log', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@site/lib/client-log')>()),
  reportClientEvent: (event: ClientEvent) => {
    reported.push(event);
  },
}));

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const MIB = 1024 * 1024;
const NOW = Date.parse('2026-12-09T12:00:00Z');

const slot = (): UploadSlot => ({
  attachment: { id: 'att-1' } as Attachment,
  upload: {
    url: 'https://storage.example/media/v/n/a?sig=SECRET',
    method: 'PUT',
    headers: {},
    expiresAt: new Date(NOW + 30 * 60_000).toISOString(),
    blockUpload: true,
    blockSizeBytes: 4 * MIB,
  },
  noteEtag: '"e"',
});

const refusal = (
  kind: ApiFailure['kind'],
  status: number,
  reference?: string,
): ApiFailure => ({
  ok: false,
  kind,
  status,
  problem: null,
  ...(reference === undefined ? {} : { reference }),
});

const request = (
  kind: 'Photo' | 'Document',
  sizeBytes: number,
): UploadRequest => ({
  kind,
  fileName: 'passport-scan.pdf',
  contentType: kind === 'Photo' ? 'image/jpeg' : 'application/pdf',
  sizeBytes,
  isMoney: false,
  caption: 'private caption',
  capture: { capturedAt: null, latitude: 26.1, longitude: -80.5 },
});

function rig(overrides: {
  api?: Partial<UploadApi>;
  put?: () => Promise<void>;
  stage?: () => Promise<void>;
  commit?: () => Promise<void>;
}) {
  const api: UploadApi = {
    requestUpload: () => Promise.resolve({ ok: true, data: slot() }),
    renewUpload: () => Promise.resolve({ ok: true, data: slot() }),
    completeUpload: () =>
      Promise.resolve({ ok: true, data: { id: 'n' } as Note }),
    discardUpload: () => Promise.resolve(),
    ...overrides.api,
  };
  const target: BlockTarget = {
    stage: overrides.stage ?? (() => Promise.resolve()),
    commit: overrides.commit ?? (() => Promise.resolve()),
  };
  const transfer: Transfer = {
    put: overrides.put ?? (() => Promise.resolve()),
    blocks: () => Promise.resolve(target),
    sleep: () => Promise.resolve(),
    now: () => NOW,
  };
  return { api, transfer };
}

const send = (
  kind: 'Photo' | 'Document',
  size: number,
  parts: ReturnType<typeof rig>,
) =>
  uploadFile(
    {
      data: new Blob([new Uint8Array(size)]),
      request: request(kind, size),
      resume: newResume(),
    },
    parts.api,
    parts.transfer,
    () => undefined,
  );

beforeEach(() => {
  reported.length = 0;
});

describe('the reference in messages', () => {
  it('is added to an upload failure message and to a form failure message', () => {
    const failure = refusal('failed', 500, 'abc123def456');

    expect(failureText(failure)).toBe(
      'The logbook answered with an error (HTTP 500). Press Try again in a moment. Reference: abc123def456.',
    );
    expect(describeFailure(failure, { operation: 'write' }).message).toContain(
      'Reference: abc123def456.',
    );
  });

  it('is left off when the server gave none, and off a sign-in that has ended', () => {
    expect(failureText(refusal('failed', 500))).not.toContain('Reference');
    expect(
      failureText(refusal('unauthorized', 401, 'abc123def456')),
    ).not.toContain('Reference');
    expect(
      describeFailure(refusal('unauthorized', 401, 'abc123def456'), {
        operation: 'read',
      }).message,
    ).not.toContain('Reference');
  });

  it('comes from the X-Trace-Id header of a failed API call', async () => {
    const client = createClient<paths>({
      baseUrl: 'http://localhost',
      fetch: () =>
        Promise.resolve(
          new Response(JSON.stringify({ title: 'Internal Server Error' }), {
            status: 500,
            headers: {
              'Content-Type': 'application/problem+json',
              'X-Trace-Id': TRACE,
            },
          }),
        ),
    });

    const result = await createLogbookApi(client, 'nasha').settings();

    expect(result).toMatchObject({
      ok: false,
      status: 500,
      reference: TRACE.slice(0, 12),
    });
  });

  it('falls back to the traceId in the 500 body', async () => {
    const client = createClient<paths>({
      baseUrl: 'http://localhost',
      fetch: () =>
        Promise.resolve(
          new Response(JSON.stringify({ traceId: TRACE }), {
            status: 500,
            headers: { 'Content-Type': 'application/problem+json' },
          }),
        ),
    });

    const result = await createLogbookApi(client, 'nasha').settings();

    expect(result).toMatchObject({ ok: false, reference: TRACE.slice(0, 12) });
  });
});

describe('upload failures are reported', () => {
  it('reports a refused slot request with status and reference but not the file name', async () => {
    const parts = rig({
      api: {
        requestUpload: () =>
          Promise.resolve(
            refusal('failed', 500, 'abc123def456') as ApiResult<UploadSlot>,
          ),
      },
    });

    await send('Document', 2 * MIB, parts);

    expect(reported).toEqual([
      {
        event: 'upload.failed',
        step: 'request',
        status: 500,
        reference: 'abc123def456',
        bytes: 2 * MIB,
        contentType: 'application/pdf',
      },
    ]);
  });

  it('reports a refused single write with the storage error code and status', async () => {
    const parts = rig({
      put: () =>
        Promise.reject(
          new TransferError('refused', 403, {
            errorCode: 'AuthorizationPermissionMismatch',
            errorName: 'HttpError',
          }),
        ),
    });

    await send('Photo', 800_000, parts);

    expect(reported[0]).toEqual({
      event: 'upload.failed',
      step: 'put',
      status: 403,
      errorCode: 'AuthorizationPermissionMismatch',
      errorName: 'HttpError',
      bytes: 800_000,
      contentType: 'image/jpeg',
    });
  });

  it('reports a write blocked or lost in the browser with no status', async () => {
    const parts = rig({
      put: () =>
        Promise.reject(
          new TransferError('lost', null, { errorName: 'NetworkError' }),
        ),
    });

    await send('Photo', 800_000, parts);

    expect(reported[0]).toMatchObject({
      step: 'put',
      errorName: 'NetworkError',
    });
    expect(reported[0]?.status).toBeUndefined();
  });

  it('reports each failed block attempt with its index, attempt and block count', async () => {
    const parts = rig({
      stage: () =>
        Promise.reject(
          new TransferError('busy', 503, {
            errorCode: 'ServerBusy',
            errorName: 'RestError',
          }),
        ),
    });

    const outcome = await send('Document', 9 * MIB, parts);

    expect(outcome.ok).toBe(false);
    const attempts = reported.filter((event) => event.step === 'block');
    expect(attempts.map((event) => event.attempt)).toEqual([1, 2, 3, 4]);
    expect(attempts[0]).toMatchObject({
      blockIndex: 0,
      blockCount: 3,
      bytes: 4 * MIB,
      errorCode: 'ServerBusy',
      status: 503,
    });
  });

  it('reports a failed commit', async () => {
    const parts = rig({
      commit: () =>
        Promise.reject(
          new TransferError('bad list', 400, {
            errorCode: 'InvalidBlockList',
            errorName: 'RestError',
          }),
        ),
    });

    await send('Document', 5 * MIB, parts);

    expect(reported).toContainEqual(
      expect.objectContaining({
        step: 'commit',
        status: 400,
        errorCode: 'InvalidBlockList',
        blockCount: 2,
      }),
    );
  });

  it('reports a failed renew as its own event and a refused complete', async () => {
    const expired = rig({
      put: () => Promise.reject(new TransferError('expired', 403)),
      api: {
        renewUpload: () =>
          Promise.resolve(
            refusal('failed', 503, 'abc123def456') as ApiResult<UploadSlot>,
          ),
      },
    });
    await send('Photo', 800_000, expired);
    expect(reported.map((event) => event.event)).toContain(
      'upload.link-renew-failed',
    );

    reported.length = 0;
    const refused = rig({
      api: {
        completeUpload: () =>
          Promise.resolve(refusal('validation', 400) as ApiResult<Note>),
      },
    });
    await send('Photo', 800_000, refused);
    expect(reported[0]).toMatchObject({
      event: 'upload.failed',
      step: 'complete',
      status: 400,
    });
  });

  it('puts no name, caption, location, address or token in anything it reports', async () => {
    const parts = rig({
      put: () =>
        Promise.reject(
          new TransferError(
            'refused https://storage.example/x?sig=SECRET',
            403,
            {
              errorCode: 'AuthorizationFailure',
            },
          ),
        ),
      stage: () =>
        Promise.reject(
          new TransferError(
            'refused https://storage.example/x?sig=SECRET',
            403,
          ),
        ),
    });

    await send('Photo', 800_000, parts);
    await send('Document', 9 * MIB, parts);

    expect(reported.length).toBeGreaterThan(0);
    expect(JSON.stringify(reported)).not.toMatch(
      /passport|private caption|SECRET|sig=|storage\.example|26\.1|-80\.5/,
    );
  });

  it('a success reports nothing', async () => {
    await send('Photo', 800_000, rig({}));

    expect(reported).toEqual([]);
  });
});

describe('photo failures are reported', () => {
  const file = new File([new Uint8Array(3000)], 'holiday-gps.jpg', {
    type: 'image/jpeg',
  });

  it('reports an undecodable photo by step, error class and size only', async () => {
    const codec: PhotoCodec = {
      decode: () =>
        Promise.reject(
          new DOMException('cannot decode holiday-gps.jpg', 'EncodingError'),
        ),
      encode: () => Promise.reject(new Error('unused')),
    };

    await expect(preparePhoto(file, codec)).rejects.toBeInstanceOf(PhotoError);

    // A file exifr can't read (these test bytes are zeros) is itself reported,
    // as the exif step.
    expect(reported).toContainEqual({
      event: 'photo.failed',
      step: 'exif',
      errorName: 'Error',
      bytes: 3000,
    });
    expect(reported).toContainEqual({
      event: 'photo.failed',
      step: 'decode',
      errorName: 'EncodingError',
      bytes: 3000,
    });
  });

  it('reports a failed encode and a photo that will not get small enough', async () => {
    const failing: PhotoCodec = {
      decode: () => Promise.resolve({ width: 100, height: 100 }),
      encode: () => Promise.reject(new TypeError('canvas toBlob failed')),
    };
    await expect(preparePhoto(file, failing)).rejects.toBeInstanceOf(
      PhotoError,
    );
    expect(reported).toContainEqual({
      event: 'photo.failed',
      step: 'encode',
      errorName: 'TypeError',
    });

    reported.length = 0;
    const huge: PhotoCodec = {
      decode: () => Promise.resolve({ width: 100, height: 100 }),
      encode: () => Promise.resolve(new Blob([new Uint8Array(2_000_000)])),
    };
    await expect(preparePhoto(file, huge)).rejects.toBeInstanceOf(PhotoError);
    expect(reported).toContainEqual({
      event: 'photo.failed',
      step: 'too-large',
      errorName: 'PhotoError',
      bytes: 3000,
    });
    expect(JSON.stringify(reported)).not.toContain('holiday');
  });
});
