/*
 * Module Name
 *
 *      undo-redo-button.tsx
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 5
 *
 * Abstract
 *
 *      Copied from TipTap's Simple Editor template (MIT licence) and adapted as the reference describes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { forwardRef, useCallback } from 'react';

// --- Lib ---
import { parseShortcutKeys } from '@site/components/tiptap/tiptap-utils';

// --- Hooks ---
import { useTiptapEditor } from '@site/components/tiptap/hooks/use-tiptap-editor';

// --- Tiptap UI ---
import type {
  UndoRedoAction,
  UseUndoRedoConfig,
} from '@site/components/tiptap/ui/undo-redo-button';
import {
  UNDO_REDO_SHORTCUT_KEYS,
  useUndoRedo,
} from '@site/components/tiptap/ui/undo-redo-button';

// --- UI Primitives ---
import type { ButtonProps } from '@site/components/tiptap/ui-primitive/button';
import { Button } from '@site/components/tiptap/ui-primitive/button';
import { Badge } from '@site/components/tiptap/ui-primitive/badge';

export interface UndoRedoButtonProps
  extends Omit<ButtonProps, 'type'>, UseUndoRedoConfig {
  /**
   * Optional text to display alongside the icon.
   */
  text?: string | undefined;
  /**
   * Optional show shortcut keys in the button.
   * @default false
   */
  showShortcut?: boolean | undefined;
}

export function HistoryShortcutBadge({
  action,
  shortcutKeys = UNDO_REDO_SHORTCUT_KEYS[action],
}: {
  action: UndoRedoAction;
  shortcutKeys?: string | undefined;
}) {
  return <Badge>{parseShortcutKeys({ shortcutKeys })}</Badge>;
}

/**
 * Button component for triggering undo/redo actions in a Tiptap editor.
 *
 * For custom button implementations, use the `useHistory` hook instead.
 */
export const UndoRedoButton = forwardRef<
  HTMLButtonElement,
  UndoRedoButtonProps
>(
  (
    {
      editor: providedEditor,
      action,
      text,
      hideWhenUnavailable = false,
      onExecuted,
      showShortcut = false,
      onClick,
      children,
      ...buttonProps
    },
    ref,
  ) => {
    const { editor } = useTiptapEditor(providedEditor);
    const { isVisible, handleAction, label, canExecute, Icon, shortcutKeys } =
      useUndoRedo({
        editor,
        action,
        hideWhenUnavailable,
        onExecuted,
      });

    const handleClick = useCallback(
      (event: React.MouseEvent<HTMLButtonElement>) => {
        onClick?.(event);
        if (event.defaultPrevented) return;
        handleAction();
      },
      [handleAction, onClick],
    );

    if (!isVisible) {
      return null;
    }

    return (
      <Button
        type="button"
        disabled={!canExecute}
        variant="ghost"
        data-disabled={!canExecute}
        role="button"
        tabIndex={-1}
        aria-label={label}
        tooltip={label}
        onClick={handleClick}
        {...buttonProps}
        ref={ref}
      >
        {children ?? (
          <>
            <Icon className="tiptap-button-icon" />
            {text && <span className="tiptap-button-text">{text}</span>}
            {showShortcut && (
              <HistoryShortcutBadge
                action={action}
                shortcutKeys={shortcutKeys}
              />
            )}
          </>
        )}
      </Button>
    );
  },
);

UndoRedoButton.displayName = 'UndoRedoButton';
