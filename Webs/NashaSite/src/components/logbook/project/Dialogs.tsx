/*
 * Module Name
 *
 *      Dialogs.tsx
 *
 * Abstract
 *
 *      Native modal dialogs (focus kept inside, Esc closes) and the message
 *      shown when something is refused.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  useEffect,
  useId,
  useRef,
  type KeyboardEvent,
  type ReactNode,
} from 'react';
import type { FailureView } from '../data/forms';
import { Icon } from './Icons';
import { hereSignInHref } from '../data/session';

interface ModalProps {
  title: string;
  onClose: () => void;
  children: ReactNode;
  className?: string;
  describedBy?: string;
  onKeyDown?: (event: KeyboardEvent<HTMLDialogElement>) => void;
}

// The opener gets focus back when the dialog closes, as in prototype D.
export function Modal(props: ModalProps) {
  const {
    title,
    onClose,
    children,
    className = '',
    describedBy,
    onKeyDown,
  } = props;
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const onCloseRef = useRef(onClose);
  useEffect(() => {
    onCloseRef.current = onClose;
  });

  useEffect(() => {
    const dialog = ref.current;
    if (dialog === null) {
      return;
    }
    const opener =
      document.activeElement instanceof HTMLElement
        ? document.activeElement
        : null;
    dialog.showModal();
    const handleClose = () => {
      onCloseRef.current();
    };
    dialog.addEventListener('close', handleClose);
    return () => {
      dialog.removeEventListener('close', handleClose);
      if (dialog.open) {
        dialog.close();
      }
      if (opener?.isConnected === true) {
        opener.focus();
      }
    };
  }, []);

  return (
    <dialog
      ref={ref}
      className={`lb-dialog ${className}`}
      aria-labelledby={titleId}
      {...(describedBy === undefined
        ? {}
        : { 'aria-describedby': describedBy })}
      {...(onKeyDown === undefined ? {} : { onKeyDown })}
    >
      <div className="lb-dialog-head">
        <h2 id={titleId}>{title}</h2>
        <button
          type="button"
          className="lb-x"
          aria-label={`Close ${title.toLowerCase()}`}
          onClick={() => ref.current?.close()}
        >
          <Icon name="close" />
        </button>
      </div>
      {children}
    </dialog>
  );
}

interface FailureNoteProps {
  failure: FailureView | null;
  onReload?: () => void;
}

// role="alert" so a screen reader hears why it didn't happen; the way on is a
// button or a link.
export function FailureNote({ failure, onReload }: FailureNoteProps) {
  return (
    <div className="lb-err" role="alert">
      {failure !== null && (
        <>
          <p>{failure.message}</p>
          {failure.action === 'reload' && onReload !== undefined && (
            <button
              type="button"
              className="lb-btn lb-small"
              onClick={onReload}
            >
              {failure.actionLabel ?? 'Reload'}
            </button>
          )}
          {failure.action === 'signIn' && (
            <a className="lb-btn lb-small" href={hereSignInHref()}>
              Sign in
            </a>
          )}
        </>
      )}
    </div>
  );
}

interface ConfirmProps {
  title: string;
  body: string;
  confirmLabel: string;
  busy: boolean;
  failure: FailureView | null;
  onConfirm: () => void;
  onCancel: () => void;
  onReload?: () => void;
}

export function ConfirmDialog(props: ConfirmProps) {
  const {
    title,
    body,
    confirmLabel,
    busy,
    failure,
    onConfirm,
    onCancel,
    onReload,
  } = props;
  const bodyId = useId();
  return (
    <Modal title={title} onClose={onCancel} describedBy={bodyId}>
      <p id={bodyId}>{body}</p>
      <FailureNote
        failure={failure}
        {...(onReload === undefined ? {} : { onReload })}
      />
      <div className="lb-actions">
        <button
          type="button"
          className="lb-btn lb-primary"
          disabled={busy}
          onClick={onConfirm}
        >
          {busy ? 'Working…' : confirmLabel}
        </button>
        <button type="button" className="lb-btn" onClick={onCancel}>
          Cancel
        </button>
      </div>
    </Modal>
  );
}
