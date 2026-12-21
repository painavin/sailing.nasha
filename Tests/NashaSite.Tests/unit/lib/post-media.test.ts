/*
 * Module Name
 *
 *      post-media.test.ts
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 5
 *
 * Abstract
 *
 *      Tests: uploadPostPhoto and uploadPostPhotos over fakes of the API, the
 *      storage write and the codec: the order of the calls, one photo at a
 *      time, an expired link asked for again once, a rejected file, a photo
 *      that cannot be decoded, and that the strip mode is never switched off.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import type {
  ApiFailure,
  ApiResult,
} from '@site/components/logbook/data/logbook-api';
import type { PhotoCodec } from '@site/components/logbook/attach/photo';
import type { Schemas } from '@site/api/client';
import {
  TransferError,
  type Transfer,
} from '@site/components/logbook/attach/media-upload';
import {
  postFailureText,
  PDF_MAX_BYTES,
  uploadPostPdf,
  uploadPostPhoto,
  uploadPostPhotos,
  type PostMediaApi,
  type PostPhotoDeps,
} from '@site/lib/post-media';

const codec: PhotoCodec = {
  decode: () => Promise.resolve({ width: 800, height: 600 }),
  encode: () =>
    Promise.resolve(new Blob([new Uint8Array(5000)], { type: 'image/jpeg' })),
};

const unreadable: PhotoCodec = {
  decode: () => Promise.reject(new Error('cannot decode')),
  encode: () => Promise.resolve(new Blob([])),
};

const file = (name: string): File =>
  new File([new Uint8Array([1, 2, 3])], name, { type: 'image/jpeg' });

const failure = (
  kind: ApiFailure['kind'],
  status: number,
  detail: string | null = null,
): ApiFailure => ({
  ok: false,
  kind,
  status,
  problem: detail === null ? null : { title: null, detail, errors: {} },
});

// The wire carries the media status as a number: Pending 0, Ready 1.
const item = (
  mediaId: string,
  status: 'Pending' | 'Ready' = 'Pending',
): Schemas['PostMediaResponse'] => ({
  mediaId,
  status: status === 'Ready' ? 1 : 0,
  fileName: 'a.jpg',
  contentType: 'image/jpeg',
  sizeBytes: 5000,
  url: status === 'Ready' ? `https://read/${mediaId}` : null,
});

const grant = {
  url: 'https://storage.example/media/nasha/posts/p/m?sig=1',
  method: 'PUT',
  headers: {},
  expiresAt: '2026-12-16T12:30:00Z',
  blockUpload: true,
  blockSizeBytes: 4 * 1024 * 1024,
};

interface Fakes {
  calls: string[];
  deps: PostPhotoDeps;
}

function fakes(
  options: {
    request?: (call: number) => ApiResult<{
      media: Schemas['PostMediaResponse'];
      upload: typeof grant;
    }>;
    complete?: (
      mediaId: string,
    ) => ApiResult<{ media: Schemas['PostMediaResponse'] }>;
    put?: (call: number) => Promise<void>;
    codec?: PhotoCodec;
  } = {},
): Fakes {
  const calls: string[] = [];
  let requests = 0;
  let puts = 0;
  const api: PostMediaApi = {
    requestUpload: (postId, body) => {
      requests += 1;
      calls.push(
        `request ${postId} ${body.contentType} ${String(body.sizeBytes)}`,
      );
      return Promise.resolve(
        options.request?.(requests) ?? {
          ok: true,
          data: { media: item(`m${String(requests)}`), upload: grant },
        },
      );
    },
    completeUpload: (postId, mediaId) => {
      calls.push(`complete ${postId} ${mediaId}`);
      return Promise.resolve(
        options.complete?.(mediaId) ?? {
          ok: true,
          data: { media: item(mediaId, 'Ready') },
        },
      );
    },
  };
  const transfer: Transfer = {
    put: async () => {
      puts += 1;
      calls.push(`put ${String(puts)}`);
      await (options.put?.(puts) ?? Promise.resolve());
    },
    blocks: () =>
      Promise.reject(new Error('a photo is never staged in blocks')),
    sleep: () => Promise.resolve(),
    now: () => Date.parse('2026-12-16T12:00:00Z'),
  };
  return { calls, deps: { api, transfer, codec: options.codec ?? codec } };
}

describe('uploadPostPhoto', () => {
  it('prepares, asks, writes and completes, in that order, and returns the id and the read link', async () => {
    const { calls, deps } = fakes();
    const outcome = await uploadPostPhoto(file('a.jpg'), 'post1', deps);
    expect(calls).toEqual([
      'request post1 image/jpeg 5000',
      'put 1',
      'complete post1 m1',
    ]);
    expect(outcome).toEqual({
      ok: true,
      mediaId: 'm1',
      url: 'https://read/m1',
      fileName: 'a.jpg',
      sizeBytes: 5000,
    });
  });

  it('refuses a photo the browser cannot decode and sends nothing', async () => {
    const { calls, deps } = fakes({ codec: unreadable });
    const outcome = await uploadPostPhoto(file('a.heic'), 'post1', deps);
    expect(outcome.ok).toBe(false);
    expect(calls).toEqual([]);
  });

  it('asks again once, for a new photo, when the link is refused as expired', async () => {
    const { calls, deps } = fakes({
      put: (call) =>
        call === 1
          ? Promise.reject(new TransferError('expired', 403))
          : Promise.resolve(),
    });
    const outcome = await uploadPostPhoto(file('a.jpg'), 'post1', deps);
    expect(calls).toEqual([
      'request post1 image/jpeg 5000',
      'put 1',
      'request post1 image/jpeg 5000',
      'put 2',
      'complete post1 m2',
    ]);
    expect(outcome.ok && outcome.mediaId).toBe('m2');
  });

  it('gives up after the second refused link and never completes', async () => {
    const { calls, deps } = fakes({
      put: () => Promise.reject(new TransferError('expired', 403)),
    });
    const outcome = await uploadPostPhoto(file('a.jpg'), 'post1', deps);
    expect(outcome.ok).toBe(false);
    expect(calls.filter((call) => call.startsWith('complete'))).toEqual([]);
    expect(calls.filter((call) => call.startsWith('request'))).toHaveLength(2);
  });

  it('says so in words when the connection drops during the write, and asks no second time', async () => {
    const { calls, deps } = fakes({
      put: () => Promise.reject(new TransferError('lost', null)),
    });
    const outcome = await uploadPostPhoto(file('a.jpg'), 'post1', deps);
    expect(!outcome.ok && outcome.message).toContain('interrupted');
    expect(calls.filter((call) => call.startsWith('request'))).toHaveLength(1);
  });

  it('returns the server’s reason when it rejects the file on complete', async () => {
    const { deps } = fakes({
      complete: () =>
        failure(
          'validation',
          400,
          'The file isn’t a genuine JPEG or WebP photo.',
        ),
    });
    const outcome = await uploadPostPhoto(file('a.jpg'), 'post1', deps);
    expect(!outcome.ok && outcome.message).toContain('genuine JPEG');
  });

  it('answers a refused request with the server’s words and writes nothing', async () => {
    const { calls, deps } = fakes({
      request: () =>
        failure('validation', 400, 'A post can hold at most 100 photos.'),
    });
    const outcome = await uploadPostPhoto(file('a.jpg'), 'post1', deps);
    expect(!outcome.ok && outcome.message).toContain('at most 100');
    expect(calls).toHaveLength(1);
  });

  it('tells a busy post from other errors', () => {
    expect(postFailureText(failure('failed', 409))).toContain('being saved');
    expect(postFailureText(failure('failed', 0))).toContain(
      'couldn’t be reached',
    );
    expect(postFailureText(failure('forbidden', 403))).toContain('Editors');
  });
});

describe('uploadPostPhotos', () => {
  it('uploads several photos one at a time, each finished before the next starts', async () => {
    const { calls, deps } = fakes();
    const seen: string[] = [];
    const outcomes = await uploadPostPhotos(
      [file('a.jpg'), file('b.jpg'), file('c.jpg')],
      'post1',
      deps,
      (chosen) => {
        seen.push(chosen.name);
      },
    );
    expect(calls).toEqual([
      'request post1 image/jpeg 5000',
      'put 1',
      'complete post1 m1',
      'request post1 image/jpeg 5000',
      'put 2',
      'complete post1 m2',
      'request post1 image/jpeg 5000',
      'put 3',
      'complete post1 m3',
    ]);
    expect(outcomes.every((outcome) => outcome.ok)).toBe(true);
    expect(seen).toEqual(['a.jpg', 'b.jpg', 'c.jpg']);
  });

  it('stops at the first failure and leaves the rest untouched', async () => {
    const { calls, deps } = fakes({
      request: (call) =>
        call === 2
          ? failure('failed', 409)
          : { ok: true, data: { media: item('m1'), upload: grant } },
    });
    const outcomes = await uploadPostPhotos(
      [file('a.jpg'), file('b.jpg'), file('c.jpg')],
      'post1',
      deps,
    );
    expect(outcomes.map((outcome) => outcome.ok)).toEqual([true, false]);
    expect(calls.filter((call) => call.startsWith('request'))).toHaveLength(2);
  });
});

describe('what the helper may never do', () => {
  it('never switches the strip mode off or touches the note-photo switch', () => {
    const source = readFileSync(
      new URL(
        '../../../../Webs/NashaSite/src/lib/post-media.ts',
        import.meta.url,
      ),
      'utf8',
    );
    expect(source).not.toMatch(/NOTE_PHOTO_METADATA|metadata:\s*'keep'/);
  });
});

describe('uploadPostPhoto progress and cancel', () => {
  it('reports the share sent, never above one, and hands the cancel signal to the transfer', async () => {
    const { deps } = fakes();
    const fractions: number[] = [];
    const cancel = new AbortController();
    let seenSignal: AbortSignal | undefined;
    const transfer: Transfer = {
      blocks: () => Promise.reject(new Error('not used')),
      sleep: () => Promise.resolve(),
      now: () => 0,
      put: (_grant, _data, onProgress, signal) => {
        onProgress(2500);
        onProgress(9999);
        seenSignal = signal;
        return Promise.resolve();
      },
    };
    const outcome = await uploadPostPhoto(file('a.jpg'), 'post1', {
      ...deps,
      transfer,
      onProgress: (fraction) => {
        fractions.push(fraction);
      },
      signal: cancel.signal,
    });
    expect(outcome.ok).toBe(true);
    expect(fractions).toEqual([0.5, 1]);
    expect(seenSignal).toBe(cancel.signal);
  });
});

describe('uploadPostPdf', () => {
  const pdf = (bytes: string, name = 'card.pdf'): File =>
    new File([bytes, new Uint8Array(100)], name, { type: 'application/pdf' });

  it('sends the file as it is: asks as application/pdf, writes, completes', async () => {
    const { calls, deps } = fakes();
    const outcome = await uploadPostPdf(pdf('%PDF-1.7'), 'post1', deps);
    expect(calls).toEqual([
      'request post1 application/pdf 108',
      'put 1',
      'complete post1 m1',
    ]);
    expect(outcome.ok && outcome.mediaId).toBe('m1');
  });

  it('refuses a renamed file whose first bytes are not %PDF- and sends nothing', async () => {
    const { calls, deps } = fakes();
    const outcome = await uploadPostPdf(
      pdf('\u00ff\u00d8\u00ff'),
      'post1',
      deps,
    );
    expect(outcome).toEqual({ ok: false, message: 'That file is not a PDF.' });
    expect(calls).toEqual([]);
  });

  it('refuses an empty file and one above the size limit, sending nothing', async () => {
    const { calls, deps } = fakes();
    const empty = new File([], 'a.pdf', { type: 'application/pdf' });
    expect((await uploadPostPdf(empty, 'post1', deps)).ok).toBe(false);
    const big = new File(['%PDF-'], 'big.pdf', { type: 'application/pdf' });
    Object.defineProperty(big, 'size', { value: PDF_MAX_BYTES + 1 });
    expect((await uploadPostPdf(big, 'post1', deps)).ok).toBe(false);
    expect(calls).toEqual([]);
  });

  it('says what the server said when it refuses the file', async () => {
    const { deps } = fakes({
      request: () => failure('validation', 400, 'A PDF must be smaller.'),
    });
    const outcome = await uploadPostPdf(pdf('%PDF-'), 'post1', deps);
    expect(!outcome.ok && outcome.message).toContain('A PDF must be smaller.');
  });
});
