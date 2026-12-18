/*
 * Module Name
 *
 *      media-upload.test.ts
 *
 * Abstract
 *
 *      Tests: blocks; uploadFile.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import type {
  ApiFailure,
  ApiResult,
  Attachment,
  Note,
} from '@site/components/logbook/data/logbook-api';
import {
  BLOCK_TRIES,
  TransferError,
  blockCount,
  blockId,
  newResume,
  uploadFile,
  type BlockTarget,
  type Transfer,
  type UploadApi,
  type UploadGrant,
  type UploadRequest,
  type UploadSlot,
} from '@site/components/logbook/attach/media-upload';

const MIB = 1024 * 1024;
const NOW = Date.parse('2026-12-09T12:00:00Z');

const grant = (patch: Partial<UploadGrant> = {}): UploadGrant => ({
  url: 'https://storage.example/media/v/n/a?sig=1',
  method: 'PUT',
  headers: { 'x-ms-blob-type': 'BlockBlob' },
  expiresAt: new Date(NOW + 30 * 60_000).toISOString(),
  blockUpload: true,
  blockSizeBytes: 4 * MIB,
  ...patch,
});

const slot = (patch: Partial<UploadGrant> = {}): UploadSlot => ({
  attachment: { id: 'att-1' } as Attachment,
  upload: grant(patch),
  noteEtag: '"e"',
});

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

const request = (
  kind: 'Photo' | 'Document',
  sizeBytes: number,
): UploadRequest => ({
  kind,
  fileName: 'f',
  contentType: kind === 'Photo' ? 'image/jpeg' : 'application/pdf',
  sizeBytes,
  isMoney: false,
  caption: null,
  capture: null,
});

interface Log {
  calls: string[];
  staged: number[];
  committed: string[][];
  puts: number;
}

function harness(
  options: {
    api?: Partial<UploadApi>;
    stage?: (blockIdx: number, attempt: number) => void;
    put?: () => void;
    nowMs?: number;
    slot?: UploadSlot;
  } = {},
) {
  const log: Log = { calls: [], staged: [], committed: [], puts: 0 };
  const attempts = new Map<number, number>();
  const api: UploadApi = {
    requestUpload: (): Promise<ApiResult<UploadSlot>> => {
      log.calls.push('request');
      return Promise.resolve({ ok: true, data: options.slot ?? slot() });
    },
    renewUpload: (): Promise<ApiResult<UploadSlot>> => {
      log.calls.push('renew');
      return Promise.resolve({ ok: true, data: slot() });
    },
    completeUpload: (): Promise<ApiResult<Note>> => {
      log.calls.push('complete');
      return Promise.resolve({ ok: true, data: { id: 'n' } as Note });
    },
    discardUpload: () => {
      log.calls.push('discard');
      return Promise.resolve();
    },
    ...options.api,
  };
  const target: BlockTarget = {
    stage: (id, data) => {
      const index = Number(atob(id));
      attempts.set(index, (attempts.get(index) ?? 0) + 1);
      options.stage?.(index, attempts.get(index) ?? 1);
      log.staged.push(index);
      expect(data.size).toBeGreaterThan(0);
      return Promise.resolve();
    },
    commit: (ids) => {
      log.committed.push(ids.map((id) => Number(atob(id)).toString()));
      return Promise.resolve();
    },
  };
  const transfer: Transfer = {
    put: () => {
      log.puts += 1;
      options.put?.();
      return Promise.resolve();
    },
    blocks: () => Promise.resolve(target),
    sleep: () => Promise.resolve(),
    now: () => options.nowMs ?? NOW,
  };
  return { api, transfer, log };
}

describe('blocks', () => {
  it('counts blocks and gives every id the same length', () => {
    expect(blockCount(50 * MIB, 4 * MIB)).toBe(13);
    expect(blockCount(1, 4 * MIB)).toBe(1);
    expect(blockCount(4 * MIB, 4 * MIB)).toBe(1);
    expect(blockCount(4 * MIB + 1, 4 * MIB)).toBe(2);
    expect(blockId(0).length).toBe(blockId(12345).length);
  });
});

describe('uploadFile', () => {
  it('sends a photo as one write, then completes', async () => {
    const { api, transfer, log } = harness();
    const resume = newResume();
    const result = await uploadFile(
      {
        data: new Blob([new Uint8Array(800_000)]),
        request: request('Photo', 800_000),
        resume,
      },
      api,
      transfer,
      () => undefined,
    );
    expect(result.ok).toBe(true);
    expect(log.puts).toBe(1);
    expect(log.staged).toEqual([]);
    expect(log.calls).toEqual(['request', 'complete']);
  });

  it('sends a PDF in 4 MiB blocks and commits the list in order', async () => {
    const { api, transfer, log } = harness();
    const progress: number[] = [];
    const size = 10 * MIB;
    const result = await uploadFile(
      {
        data: new Blob([new Uint8Array(size)]),
        request: request('Document', size),
        resume: newResume(),
      },
      api,
      transfer,
      (sent) => progress.push(sent),
    );
    expect(result.ok).toBe(true);
    expect(log.staged).toEqual([0, 1, 2]);
    expect(log.committed).toEqual([['0', '1', '2']]);
    expect(progress).toEqual([4 * MIB, 8 * MIB, 10 * MIB]);
    expect(log.puts).toBe(0);
  });

  it('writes a PDF in one go when the storage takes no blocks (local) or it fits one block', async () => {
    const local = harness({ slot: slot({ blockUpload: false }) });
    await uploadFile(
      {
        data: new Blob([new Uint8Array(9 * MIB)]),
        request: request('Document', 9 * MIB),
        resume: newResume(),
      },
      local.api,
      local.transfer,
      () => undefined,
    );
    expect(local.log.puts).toBe(1);
    const small = harness();
    await uploadFile(
      {
        data: new Blob([new Uint8Array(2 * MIB)]),
        request: request('Document', 2 * MIB),
        resume: newResume(),
      },
      small.api,
      small.transfer,
      () => undefined,
    );
    expect(small.log.puts).toBe(1);
  });

  it('tries a failed block again, and gives up with a message after the last try', async () => {
    const flaky = harness({
      stage: (blockIdx, attempt) => {
        if (blockIdx === 1 && attempt < 3)
          throw new TransferError('lost', null);
      },
    });
    const size = 10 * MIB;
    const ok = await uploadFile(
      {
        data: new Blob([new Uint8Array(size)]),
        request: request('Document', size),
        resume: newResume(),
      },
      flaky.api,
      flaky.transfer,
      () => undefined,
    );
    expect(ok.ok).toBe(true);
    expect(flaky.log.staged).toEqual([0, 1, 2]);

    const dead = harness({
      stage: (blockIdx) => {
        if (blockIdx === 1) throw new TransferError('lost', null);
      },
    });
    const bad = await uploadFile(
      {
        data: new Blob([new Uint8Array(size)]),
        request: request('Document', size),
        resume: newResume(),
      },
      dead.api,
      dead.transfer,
      () => undefined,
    );
    expect(bad).toMatchObject({ ok: false });
    expect(!bad.ok && bad.message).toMatch(/interrupted/);
    expect(dead.log.calls).not.toContain('complete');
  });

  it('carries on from the blocks already staged when the person tries again', async () => {
    let failTail = true;
    const size = 14 * MIB;
    const first = harness({
      stage: (blockIdx) => {
        if (failTail && blockIdx === 2) throw new TransferError('lost', null);
      },
    });
    const resume = newResume();
    const file = {
      data: new Blob([new Uint8Array(size)]),
      request: request('Document', size),
      resume,
    };
    const lost = await uploadFile(
      file,
      first.api,
      first.transfer,
      () => undefined,
    );
    expect(lost.ok).toBe(false);
    expect([...resume.stagedBlocks]).toEqual([0, 1]);
    const stagedBefore = first.log.staged.filter(
      (blockIdx) => blockIdx < 2,
    ).length;
    expect(stagedBefore).toBe(2);

    failTail = false;
    first.log.staged.length = 0;
    first.log.calls.length = 0;
    const done = await uploadFile(
      file,
      first.api,
      first.transfer,
      () => undefined,
    );
    expect(done.ok).toBe(true);
    // Blocks 0 and 1 are not sent again, and no new slot is asked for.
    expect(first.log.staged).toEqual([2, 3]);
    expect(first.log.calls).toEqual(['complete']);
    expect(first.log.committed.at(-1)).toEqual(['0', '1', '2', '3']);
    expect(BLOCK_TRIES).toBeGreaterThan(1);
  });

  it('renews a link that is about to run out, before using it', async () => {
    const { api, transfer, log } = harness({
      slot: slot({ expiresAt: new Date(NOW + 20_000).toISOString() }),
    });
    const result = await uploadFile(
      {
        data: new Blob([new Uint8Array(1000)]),
        request: request('Photo', 1000),
        resume: newResume(),
      },
      api,
      transfer,
      () => undefined,
    );
    expect(result.ok).toBe(true);
    expect(log.calls).toEqual(['request', 'renew', 'complete']);
  });

  it('renews once when storage refuses a link that ran out, then sends the rest', async () => {
    let refuse = true;
    const size = 10 * MIB;
    const { api, transfer, log } = harness({
      stage: (blockIdx) => {
        if (blockIdx === 1 && refuse) {
          refuse = false;
          throw new TransferError('expired', 403);
        }
      },
    });
    const result = await uploadFile(
      {
        data: new Blob([new Uint8Array(size)]),
        request: request('Document', size),
        resume: newResume(),
      },
      api,
      transfer,
      () => undefined,
    );
    expect(result.ok).toBe(true);
    expect(log.calls).toEqual(['request', 'renew', 'complete']);
    // Block 0 was already there; block 1 was tried twice (the refused try and
    // the retry), then block 2.
    expect(log.staged).toEqual([0, 1, 2]);
  });

  it('says what went wrong when the slot is refused, in words', async () => {
    for (const [kind, status, detail, text] of [
      [
        'validation',
        400,
        'A note can have at most 1000 attachments.',
        /at most 1000/,
      ],
      ['forbidden', 403, null, /Editors and the Owner/],
      ['unauthorized', 401, null, /sign-in has ended/],
      ['notFound', 404, null, /no longer in the logbook/],
      ['failed', 0, null, /couldn’t be reached/],
    ] as const) {
      const { api, transfer, log } = harness({
        api: {
          requestUpload: () => Promise.resolve(failure(kind, status, detail)),
        },
      });
      const result = await uploadFile(
        {
          data: new Blob([new Uint8Array(10)]),
          request: request('Photo', 10),
          resume: newResume(),
        },
        api,
        transfer,
        () => undefined,
      );
      expect(result.ok).toBe(false);
      expect(!result.ok && result.message).toMatch(text);
      expect(log.puts).toBe(0);
    }
  });

  it('starts clean after the server refuses the file it was sent', async () => {
    const { api, transfer, log } = harness({
      api: {
        completeUpload: () =>
          Promise.resolve(
            failure(
              'validation',
              400,
              'The file isn’t a genuine JPEG or WebP photo.',
            ),
          ),
      },
    });
    const resume = newResume();
    const result = await uploadFile(
      {
        data: new Blob([new Uint8Array(10)]),
        request: request('Photo', 10),
        resume,
      },
      api,
      transfer,
      () => undefined,
    );
    expect(!result.ok && result.message).toMatch(/genuine JPEG/);
    expect(log.calls).toEqual(['request', 'discard']);
    expect(resume.slot).toBeNull();
    expect(resume.uploaded).toBe(false);
  });

  it('keeps the upload when only the completing call was lost, and completes on the next try', async () => {
    let lose = true;
    const { api, transfer, log } = harness({
      api: {
        completeUpload: () => {
          if (lose) {
            lose = false;
            return Promise.resolve(failure('failed', 0));
          }
          return Promise.resolve({ ok: true, data: {} as Note });
        },
      },
    });
    const resume = newResume();
    const file = {
      data: new Blob([new Uint8Array(10)]),
      request: request('Photo', 10),
      resume,
    };
    expect((await uploadFile(file, api, transfer, () => undefined)).ok).toBe(
      false,
    );
    expect((await uploadFile(file, api, transfer, () => undefined)).ok).toBe(
      true,
    );
    expect(log.puts).toBe(1);
    expect(log.calls.filter((call) => call === 'request')).toHaveLength(1);
  });
});
