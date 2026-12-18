/*
 * Module Name
 *
 *      text-align-button.tsx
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
  TextAlign,
  UseTextAlignConfig,
} from '@site/components/tiptap/ui/text-align-button';
import {
  TEXT_ALIGN_SHORTCUT_KEYS,
  useTextAlign,
} from '@site/components/tiptap/ui/text-align-button';

// --- UI Primitives ---
import type { ButtonProps } from '@site/components/tiptap/ui-primitive/button';
import { Button } from '@site/components/tiptap/ui-primitive/button';
import { Badge } from '@site/components/tiptap/ui-primitive/badge';

type IconProps = React.SVGProps<SVGSVGElement>;
type IconComponent = ({ className, ...props }: IconProps) => React.ReactElement;

export interface TextAlignButtonProps
  extends Omit<ButtonProps, 'type'>, UseTextAlignConfig {
  /**
   * Optional text to display alongside the icon.
   */
  text?: string | undefined;
  /**
   * Optional show shortcut keys in the button.
   * @default false
   */
  showShortcut?: boolean | undefined;
  /**
   * Optional custom icon component to render instead of the default.
   */
  icon?:
    React.MemoExoticComponent<IconComponent> | React.FC<IconProps> | undefined;
}

export function TextAlignShortcutBadge({
  align,
  shortcutKeys = TEXT_ALIGN_SHORTCUT_KEYS[align],
}: {
  align: TextAlign;
  shortcutKeys?: string | undefined;
}) {
  return <Badge>{parseShortcutKeys({ shortcutKeys })}</Badge>;
}

/**
 * Button component for setting text alignment in a Tiptap editor.
 *
 * For custom button implementations, use the `useTextAlign` hook instead.
 */
export const TextAlignButton = forwardRef<
  HTMLButtonElement,
  TextAlignButtonProps
>(
  (
    {
      editor: providedEditor,
      align,
      text,
      hideWhenUnavailable = false,
      onAligned,
      showShortcut = false,
      onClick,
      icon: CustomIcon,
      children,
      ...buttonProps
    },
    ref,
  ) => {
    const { editor } = useTiptapEditor(providedEditor);
    const {
      isVisible,
      handleTextAlign,
      label,
      canAlign,
      isActive,
      Icon,
      shortcutKeys,
    } = useTextAlign({
      editor,
      align,
      hideWhenUnavailable,
      onAligned,
    });

    const handleClick = useCallback(
      (event: React.MouseEvent<HTMLButtonElement>) => {
        onClick?.(event);
        if (event.defaultPrevented) return;
        handleTextAlign();
      },
      [handleTextAlign, onClick],
    );

    if (!isVisible) {
      return null;
    }

    const RenderIcon = CustomIcon ?? Icon;

    return (
      <Button
        type="button"
        disabled={!canAlign}
        variant="ghost"
        data-active-state={isActive ? 'on' : 'off'}
        data-disabled={!canAlign}
        role="button"
        tabIndex={-1}
        aria-label={label}
        aria-pressed={isActive}
        tooltip={label}
        onClick={handleClick}
        {...buttonProps}
        ref={ref}
      >
        {children ?? (
          <>
            <RenderIcon className="tiptap-button-icon" />
            {text && <span className="tiptap-button-text">{text}</span>}
            {showShortcut && (
              <TextAlignShortcutBadge
                align={align}
                shortcutKeys={shortcutKeys}
              />
            )}
          </>
        )}
      </Button>
    );
  },
);

TextAlignButton.displayName = 'TextAlignButton';
