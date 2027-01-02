/*
 * Module Name
 *
 *      AttachmentTextDialog.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      The one control for changing a file's caption or a link's title: a
 *      small dialog with one text field, Save and Cancel. The focus goes back
 *      to the Edit control that opened it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useId, useState, type SubmitEvent } from 'react';
import { Modal } from '../project/Dialogs';
import { Icon } from '../project/Icons';
import type { Attachment } from '../data/logbook-api';
import { LINK_LIMITS, isLinkAttachment, linkLabel } from './links';

// Saves the text; the answer is the message to show when it was refused, or
// null when it is saved.
export type SaveText = (
  item: Attachment,
  text: string,
) => Promise<string | null>;

const CAPTION_LIMIT = 300;

export function textLabelOf(item: Attachment): 'caption' | 'title' {
  return isLinkAttachment(item) ? 'title' : 'caption';
}

export const editButtonIdOf = (item: Attachment) => `lb-att-edit-${item.id}`;

// One control for a file's caption and a link's title.
export function EditButton({
  item,
  onClick,
}: {
  item: Attachment;
  onClick: () => void;
}) {
  const what = textLabelOf(item);
  return (
    <button
      type="button"
      id={editButtonIdOf(item)}
      className="lb-btn lb-small"
      aria-haspopup="dialog"
      onClick={onClick}
    >
      <Icon name="pencil" /> Edit {what}
      <span className="sr-only">
        {' '}
        of{' '}
        {item.kind === 'Photo' || item.kind === 'Document'
          ? item.fileName
          : linkLabel(item)}
      </span>
    </button>
  );
}

interface Props {
  item: Attachment;
  onSave: SaveText;
  onClose: () => void;
}

export function AttachmentTextDialog({ item, onSave, onClose }: Props) {
  const kind = textLabelOf(item);
  const current = kind === 'title' ? item.title : item.caption;
  const [text, setText] = useState(current ?? '');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const fieldId = useId();
  const errorId = useId();
  const helpId = useId();
  const limit = kind === 'title' ? LINK_LIMITS.title : CAPTION_LIMIT;
  const heading = kind === 'title' ? 'Change link title' : 'Change caption';

  const submit = (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    setBusy(true);
    setMessage(null);
    void onSave(item, text.trim()).then((refused) => {
      if (refused === null) {
        onClose();
      } else {
        setBusy(false);
        setMessage(refused);
      }
    });
  };

  return (
    <Modal title={heading} onClose={onClose} className="lb-form-dialog">
      <form onSubmit={submit} noValidate>
        <div className="lb-field">
          <label htmlFor={fieldId}>
            {kind === 'title' ? 'Title' : 'Caption'}
          </label>
          <input
            id={fieldId}
            type="text"
            autoComplete="off"
            maxLength={limit}
            value={text}
            disabled={busy}
            aria-invalid={message !== null}
            aria-describedby={
              message === null ? helpId : `${helpId} ${errorId}`
            }
            onChange={(event) => {
              setText(event.target.value);
            }}
          />
          <p className="lb-help" id={helpId}>
            {kind === 'title'
              ? 'Leave it empty to show the address.'
              : 'Leave it empty for no caption.'}
          </p>
        </div>
        {message !== null && (
          <p className="lb-field-err" id={errorId} role="alert">
            {message}
          </p>
        )}
        <div className="lb-actions">
          <button type="submit" className="lb-btn lb-primary" disabled={busy}>
            {busy ? 'Saving…' : 'Save'}
          </button>
          <button type="button" className="lb-btn" onClick={onClose}>
            Cancel
          </button>
        </div>
      </form>
    </Modal>
  );
}
