/*
 * Module Name
 *
 *      attachment-text.test.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      Tests: the one Edit control on a file and on a link is drawn only when
 *      the caller may save the text, and names what it changes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { NoteAttachments } from '@site/components/logbook/notes/NoteAttachments';
import {
  editButtonIdOf,
  textLabelOf,
} from '@site/components/logbook/notes/AttachmentTextDialog';
import type { Attachment } from '@site/components/logbook/data/logbook-api';

const PDF: Attachment = {
  id: 'a-pdf',
  kind: 'Document',
  fileName: 'manual.pdf',
  contentType: 'application/pdf',
  sizeBytes: 1000,
  isMoney: false,
  status: 'Ready',
  caption: 'Owner manual',
};

const LINK: Attachment = {
  id: 'a-link',
  kind: 'Link',
  fileName: '',
  contentType: '',
  sizeBytes: 0,
  isMoney: false,
  status: 'Ready',
  url: 'https://example.com/guide',
  title: 'Guide',
};

const api = { readLink: () => Promise.resolve({ ok: false as const }) };

function markup(withSave: boolean): string {
  return renderToStaticMarkup(
    <NoteAttachments
      api={api as never}
      projectId="p"
      projectTitle="Project"
      note={{ id: 'n', attachments: [PDF, LINK], authorName: 'Alex' }}
      timeZone="UTC"
      onSaveText={withSave ? () => Promise.resolve(null) : undefined}
    />,
  );
}

describe('the Edit control on an attachment', () => {
  it('says caption for a file and title for a link', () => {
    expect(textLabelOf(PDF)).toBe('caption');
    expect(textLabelOf(LINK)).toBe('title');
    expect(editButtonIdOf(PDF)).toBe('lb-att-edit-a-pdf');
  });

  it('is drawn on a PDF and on a link when the text can be saved', () => {
    const html = markup(true);
    expect(html).toContain('Edit caption');
    expect(html).toContain('of manual.pdf');
    expect(html).toContain('Edit title');
    expect(html).toContain('of Guide');
    expect(html).toContain('Owner manual');
  });

  it('is not drawn when the caller cannot edit', () => {
    const html = markup(false);
    expect(html).not.toContain('Edit caption');
    expect(html).not.toContain('Edit title');
  });
});
