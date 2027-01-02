/*
 * Module Name
 *
 *      attach.test.ts
 *
 * Abstract
 *
 *      Tests: the list; what a file may be.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  ATTACHMENTS_PER_NOTE,
  attachReducer,
  countOf,
  existingItems,
  attachmentsToRemove,
  attachmentsToSend,
  isPreparing,
  linkItem,
  linkRequestOf,
  pdfItem,
  photoItem,
  runUploads,
  saveProblem,
  uploadRequestOf,
  validateLinkItems,
  type AttachItem,
} from '@site/components/logbook/attach/attach';
import type { Attachment } from '@site/components/logbook/data/logbook-api';
import { DEFAULT_MEDIA_LIMITS } from '@site/components/logbook/attach/limits';
import type { UploadOutcome } from '@site/components/logbook/attach/media-upload';

const pdf = (name = 'manual.pdf', size = 1000) =>
  pdfItem(new File([new Uint8Array(size)], name, { type: 'application/pdf' }));

const ready = (items: AttachItem[]) =>
  items.map((item) =>
    item.phase === 'preparing'
      ? {
          ...item,
          phase: 'ready' as const,
          data: new Blob([new Uint8Array(10)]),
        }
      : item,
  );

const attachment = (patch: Partial<Attachment>): Attachment => ({
  id: 'a1',
  kind: 'Photo',
  fileName: 'sea-chest.jpg',
  contentType: 'image/jpeg',
  sizeBytes: 640_000,
  isMoney: false,
  status: 'Ready',
  ...patch,
});

describe('the list', () => {
  it('adds photos, PDFs and links as one list, in the order they were added', () => {
    let items: AttachItem[] = [];
    items = attachReducer(items, {
      type: 'add',
      items: [photoItem(new File([], 'a.heic'))],
    });
    items = attachReducer(items, { type: 'add', items: [pdf(), linkItem()] });
    expect(items.map((item) => item.kind)).toEqual(['photo', 'pdf', 'link']);
    expect(countOf(items)).toBe(3);
  });

  it('removes a new item at once, and only marks a file or link the note already has', () => {
    const [stored, link] = existingItems([
      attachment({ id: 'a1' }),
      attachment({
        id: 'l1',
        kind: 'Link',
        url: 'https://example.com',
        title: 'T',
      }),
    ]) as [AttachItem, AttachItem];
    const fresh = pdf();
    let items = [stored, link, fresh];
    items = attachReducer(items, { type: 'remove', key: fresh.key });
    expect(items).toHaveLength(2);
    items = attachReducer(items, { type: 'remove', key: stored.key });
    expect(items).toHaveLength(2);
    expect(attachmentsToRemove(items).map((item) => item.existing?.id)).toEqual(
      ['a1'],
    );
    expect(countOf(items)).toBe(1);
    items = attachReducer(items, { type: 'restore', key: stored.key });
    expect(attachmentsToRemove(items)).toEqual([]);
    // A link the note already has is marked like a file, and removed by id.
    items = attachReducer(items, { type: 'remove', key: link.key });
    expect(attachmentsToRemove(items).map((item) => item.existing?.id)).toEqual(
      ['l1'],
    );
    expect(countOf(items)).toBe(1);
  });
});

describe('what a file may be', () => {
  it('refuses a PDF that is the wrong type, empty or over the limit, in words', () => {
    const wrong = pdfItem(new File(['x'], 'photo.png', { type: 'image/png' }));
    expect(wrong.phase).toBe('unreadable');
    expect(wrong.message).toMatch(/Only PDF/);
    expect(pdfItem(new File([], 'empty.pdf')).message).toMatch(/empty/);
    const big = pdfItem({
      name: 'big.pdf',
      size: DEFAULT_MEDIA_LIMITS.maxPdfBytes + 1,
      type: 'application/pdf',
    } as File);
    expect(big.phase).toBe('unreadable');
    expect(big.message).toMatch(/over 50 MB/);
    expect(
      pdfItem({
        name: 'edge.pdf',
        size: DEFAULT_MEDIA_LIMITS.maxPdfBytes,
        type: 'application/pdf',
      } as File).phase,
    ).toBe('ready');
  });

  it('checks a PDF against the served limit, in words', () => {
    const file = {
      name: 'a.pdf',
      size: 21 * 1024 * 1024,
      type: 'application/pdf',
    } as File;
    expect(pdfItem(file, 20 * 1024 * 1024).message).toMatch(/over 20 MB/);
    expect(pdfItem(file, 25 * 1024 * 1024).phase).toBe('ready');
  });

  it('accepts a PDF by its name when the browser gave no type', () => {
    expect(pdfItem(new File(['x'], 'scan.PDF')).phase).toBe('ready');
  });
});

describe('saving', () => {
  it('waits for photos still being shrunk, and for a file that can’t be used to be removed', () => {
    const photo = photoItem(new File([], 'a.jpg'));
    expect(isPreparing([photo])).toBe(true);
    expect(saveProblem([photo])).toMatchObject({ key: photo.key });
    const bad: AttachItem = { ...photo, phase: 'unreadable', message: 'x' };
    expect(saveProblem([bad])?.message).toMatch(/Remove the files/);
    expect(saveProblem(ready([photo]))).toBeNull();
    // A removed item no longer blocks.
    expect(
      saveProblem([{ ...bad, removed: true, existing: attachment({}) }]),
    ).toBeNull();
  });

  it('asks for a link as one add with an address and a title, and no file fields', () => {
    expect(linkRequestOf(linkItem(' https://example.com ', '  '))).toEqual({
      kind: 'Link',
      sizeBytes: 0,
      isMoney: false,
      url: 'https://example.com',
      title: null,
    });
    expect(linkRequestOf(linkItem('https://a.b', ' T '))).toMatchObject({
      url: 'https://a.b',
      title: 'T',
    });
  });

  it('checks each link by its key', () => {
    const good = linkItem('https://example.com');
    const bad = linkItem('http://example.com', 't'.repeat(121));
    const found = validateLinkItems([good, bad]);
    expect(Object.keys(found.rows)).toEqual([bad.key]);
    expect(found.rows[bad.key]?.url).toBeDefined();
    expect(found.rows[bad.key]?.title).toBeDefined();
    expect(found.total).toBeUndefined();
  });

  it('allows a thousand attachments and refuses one more, with the server’s number', () => {
    const many = (count: number) =>
      Array.from({ length: count }, () => linkItem('https://example.com/x'));
    expect(validateLinkItems(many(ATTACHMENTS_PER_NOTE)).total).toBeUndefined();
    expect(validateLinkItems(many(ATTACHMENTS_PER_NOTE + 1)).total).toBe(
      'A note can have at most 1000 attachments.',
    );
    expect(ATTACHMENTS_PER_NOTE).toBe(1000);
  });

  it('builds the upload request: a photo has a caption and capture, a PDF has neither', () => {
    const capture = {
      capturedAt: '2026-12-03T23:02:11.000Z',
      latitude: 24.5,
      longitude: -81.8,
    };
    const photo: AttachItem = {
      ...photoItem(new File([], 'IMG.heic')),
      phase: 'ready',
      fileName: 'IMG.jpg',
      data: new Blob([new Uint8Array(123)]),
      caption: ' Sea chest ',
      isMoney: true,
      capture,
    };
    expect(uploadRequestOf(photo)).toEqual({
      kind: 'Photo',
      fileName: 'IMG.jpg',
      contentType: 'image/jpeg',
      sizeBytes: 123,
      isMoney: true,
      caption: 'Sea chest',
      capture,
    });
    expect(
      uploadRequestOf({
        ...pdf('receipt.pdf', 50),
        caption: 'ignored',
        capture,
      }),
    ).toMatchObject({
      kind: 'Document',
      contentType: 'application/pdf',
      sizeBytes: 50,
      caption: null,
      capture: null,
    });
    expect(uploadRequestOf({ ...photo, caption: '   ' }).caption).toBeNull();
  });

  it('sends what is new or failed, links too, and nothing that is already on the note', () => {
    const [stored] = existingItems([attachment({})]) as [AttachItem];
    const failed: AttachItem = { ...pdf('b.pdf'), phase: 'failed' };
    const done: AttachItem = { ...pdf('c.pdf'), phase: 'uploaded' };
    const items = [
      stored,
      pdf('a.pdf'),
      failed,
      done,
      linkItem('https://example.com'),
    ];
    expect(attachmentsToSend(items).map((item) => item.fileName)).toEqual([
      'a.pdf',
      'b.pdf',
      '',
    ]);
    expect(attachmentsToSend(items).map((item) => item.kind)).toEqual([
      'pdf',
      'pdf',
      'link',
    ]);
  });
});

describe('runUploads', () => {
  it('sends the files one at a time, in order, and reports each failure on its own file', async () => {
    const files = [pdf('a.pdf'), pdf('b.pdf'), pdf('c.pdf')];
    let running = 0;
    let mostAtOnce = 0;
    const order: string[] = [];
    const seen = new Map<string, Partial<AttachItem>>();
    const failed = await runUploads(
      files,
      async (item, onProgress) => {
        running += 1;
        mostAtOnce = Math.max(mostAtOnce, running);
        order.push(item.fileName);
        onProgress(500);
        await Promise.resolve();
        running -= 1;
        return item.fileName === 'b.pdf'
          ? ({
              ok: false,
              message: 'Lost the connection.',
            } satisfies UploadOutcome)
          : ({ ok: true, note: {} } satisfies UploadOutcome);
      },
      (key, change) => {
        seen.set(key, { ...seen.get(key), ...change });
      },
    );
    expect(mostAtOnce).toBe(1);
    expect(order).toEqual(['a.pdf', 'b.pdf', 'c.pdf']);
    expect(failed).toBe(1);
    expect(seen.get(files[0]?.key ?? '')).toMatchObject({ phase: 'uploaded' });
    expect(seen.get(files[1]?.key ?? '')).toMatchObject({
      phase: 'failed',
      message: 'Lost the connection.',
    });
    expect(seen.get(files[2]?.key ?? '')).toMatchObject({ phase: 'uploaded' });
  });

  it('turns an unexpected exception into that file’s message and carries on', async () => {
    const files = [pdf('a.pdf'), pdf('b.pdf')];
    const phases: string[] = [];
    const failed = await runUploads(
      files,
      (item) =>
        item.fileName === 'a.pdf'
          ? Promise.reject(new Error('boom'))
          : Promise.resolve({ ok: true, note: {} }),
      (_key, change) => {
        if (change.phase !== undefined) phases.push(change.phase);
      },
    );
    expect(failed).toBe(1);
    expect(phases).toEqual(['uploading', 'failed', 'uploading', 'uploaded']);
  });

  it('sends a failed file again on the next run, and skips what is done', async () => {
    const items = [
      { ...pdf('a.pdf'), phase: 'uploaded' as const },
      { ...pdf('b.pdf'), phase: 'failed' as const },
    ];
    const sent: string[] = [];
    await runUploads(
      items,
      (item) => {
        sent.push(item.fileName);
        return Promise.resolve({ ok: true, note: {} });
      },
      () => undefined,
    );
    expect(sent).toEqual(['b.pdf']);
  });
});
