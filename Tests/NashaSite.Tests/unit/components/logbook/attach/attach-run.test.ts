/*
 * Module Name
 *
 *      attach-run.test.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *
 * Abstract
 *
 *      Tests: a link is added through the same add call as a file, removed by
 *      id, and a failure stays on its own row.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import {
  existingItems,
  linkItem,
  type AttachItem,
} from '@site/components/logbook/attach/attach';
import type { AttachAction } from '@site/components/logbook/attach/attach';
import {
  runAttachments,
  type AttachTarget,
} from '@site/components/logbook/attach/attach-run';
import type { Attachment } from '@site/components/logbook/data/logbook-api';

const stored = (id: string): Attachment => ({
  id,
  kind: 'Link',
  fileName: '',
  contentType: '',
  sizeBytes: 0,
  isMoney: false,
  status: 'Ready',
  url: 'https://example.com/old',
});

function target(overrides: Partial<AttachTarget> = {}): AttachTarget {
  return {
    requestUpload: vi.fn(),
    addLink: vi.fn(() => Promise.resolve({ ok: true as const, data: {} })),
    renewUpload: vi.fn(),
    completeUpload: vi.fn(),
    discardUpload: vi.fn(),
    removeFile: vi.fn(() => Promise.resolve({ ok: true as const, data: {} })),
    ...overrides,
  };
}

describe('runAttachments with links', () => {
  it('adds a new link with its address and title, and no file fields', async () => {
    const add = target();
    const actions: AttachAction[] = [];

    const failed = await runAttachments({
      target: add,
      items: [linkItem(' https://example.com/a ', ' Manual ')],
      dispatch: (action) => actions.push(action),
    });

    expect(failed).toBe(0);
    expect(add.addLink).toHaveBeenCalledWith({
      kind: 'Link',
      sizeBytes: 0,
      isMoney: false,
      url: 'https://example.com/a',
      title: 'Manual',
    });
    expect(add.requestUpload).not.toHaveBeenCalled();
    expect(actions).toContainEqual(
      expect.objectContaining({
        type: 'patch',
        patch: expect.objectContaining({ phase: 'uploaded' }) as object,
      }),
    );
  });

  it('removes a link the note has by its id, like a file', async () => {
    const remove = target();
    const [existing] = existingItems([stored('l1')]) as [AttachItem];
    const actions: AttachAction[] = [];

    const failed = await runAttachments({
      target: remove,
      items: [{ ...existing, removed: true }],
      dispatch: (action) => actions.push(action),
    });

    expect(failed).toBe(0);
    expect(remove.removeFile).toHaveBeenCalledWith('l1');
    expect(actions).toContainEqual({ type: 'drop', key: existing.key });
  });

  it('keeps a refused link on its row with the reason, and counts it', async () => {
    const refused = target({
      addLink: vi.fn(() =>
        Promise.resolve({
          ok: false as const,
          kind: 'validation' as const,
          status: 400,
          problem: {
            title: 'Bad Request',
            status: 400,
            detail: 'A link must start with https://.',
            errors: {},
          } as never,
        }),
      ),
    });
    const actions: AttachAction[] = [];

    const failed = await runAttachments({
      target: refused,
      items: [linkItem('http://example.com')],
      dispatch: (action) => actions.push(action),
    });

    expect(failed).toBe(1);
    expect(actions).toContainEqual(
      expect.objectContaining({
        patch: expect.objectContaining({
          phase: 'failed',
          message: expect.stringContaining('https://') as string,
        }) as object,
      }),
    );
  });
});
