/*
 * Module Name
 *
 *      PopupMenu.tsx
 *
 * Abstract
 *
 *      One popup menu for the whole site: a button that opens a short list,
 *      closes on a pick, Escape (focus back on the button), Tab or a click
 *      outside, and moves with the arrow keys, Home and End.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The logbook's Attach control and the Owner's Stay kind button both use it, so
// they behave alike on a keyboard and on a phone. Styling is passed in.
import {
  useEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type ReactNode,
  type RefObject,
} from 'react';

export interface PopupMenuItem {
  key: string;
  content: ReactNode;
  // The pick that is in force, for a menu that chooses a value: marked, and the
  // one focused when the menu opens.
  current?: boolean;
}

interface Props {
  idPrefix: string;
  // The menu's own accessible name.
  menuLabel: string;
  items: readonly PopupMenuItem[];
  onPick: (key: string) => void;
  buttonChildren: ReactNode;
  buttonClassName: string;
  buttonRef?: RefObject<HTMLButtonElement | null>;
  buttonLabel?: string;
  buttonTitle?: string;
  buttonBusy?: boolean;
  disabled?: boolean;
  wrapClassName?: string;
  menuClassName: string;
  itemClassName: string;
  // A menu that chooses a value uses radio items, so a screen reader says which
  // is current.
  itemRole?: 'menuitem' | 'menuitemradio';
  // Put focus back on the button after a pick (a value menu); Attach leaves it,
  // the file dialog takes it.
  refocusOnPick?: boolean;
  // Extra props the wrapper needs, for example a data attribute for tests.
  wrapProps?: Record<string, string>;
  // Rendered inside the wrapper after the menu (Attach keeps its hidden file
  // inputs here).
  children?: ReactNode;
}

export function PopupMenu({
  idPrefix,
  menuLabel,
  items,
  onPick,
  buttonChildren,
  buttonClassName,
  buttonRef,
  buttonLabel,
  buttonTitle,
  buttonBusy,
  disabled,
  wrapClassName,
  menuClassName,
  itemClassName,
  itemRole = 'menuitem',
  refocusOnPick = false,
  wrapProps,
  children,
}: Props) {
  const [open, setOpen] = useState(false);
  const wrapRef = useRef<HTMLDivElement>(null);
  const ownButton = useRef<HTMLButtonElement>(null);
  const button = buttonRef ?? ownButton;
  const menuId = `${idPrefix}-menu`;

  useEffect(() => {
    if (!open) {
      return;
    }
    const entries = [
      ...(wrapRef.current?.querySelectorAll<HTMLElement>(
        '[role^="menuitem"]',
      ) ?? []),
    ];
    (
      entries.find((entry) => entry.getAttribute('aria-checked') === 'true') ??
      entries[0]
    )?.focus();
    const outside = (event: MouseEvent) => {
      if (
        !(event.target instanceof Node) ||
        wrapRef.current?.contains(event.target) !== true
      ) {
        setOpen(false);
      }
    };
    document.addEventListener('click', outside);
    return () => {
      document.removeEventListener('click', outside);
    };
  }, [open]);

  const close = (refocus: boolean) => {
    setOpen(false);
    if (refocus) {
      button.current?.focus();
    }
  };

  const onMenuKey = (event: KeyboardEvent<HTMLUListElement>) => {
    const entries = [
      ...event.currentTarget.querySelectorAll<HTMLElement>(
        '[role^="menuitem"]',
      ),
    ];
    const at = entries.indexOf(document.activeElement as HTMLElement);
    if (event.key === 'Escape') {
      event.preventDefault();
      close(true);
    } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      const step = event.key === 'ArrowDown' ? 1 : -1;
      entries[(at + step + entries.length) % entries.length]?.focus();
    } else if (event.key === 'Home' || event.key === 'End') {
      event.preventDefault();
      entries[event.key === 'Home' ? 0 : entries.length - 1]?.focus();
    } else if (event.key === 'Tab') {
      setOpen(false);
    }
  };

  return (
    <div className={wrapClassName} ref={wrapRef} {...wrapProps}>
      <button
        ref={button}
        type="button"
        id={`${idPrefix}-button`}
        className={buttonClassName}
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        aria-label={buttonLabel}
        aria-busy={buttonBusy === true ? 'true' : undefined}
        title={buttonTitle}
        disabled={disabled}
        onClick={(event) => {
          // Inside a clickable card: opening the menu must not pick the card.
          event.stopPropagation();
          if (buttonBusy !== true) {
            setOpen((now) => !now);
          }
        }}
        onKeyDown={(event) => {
          if (event.key === 'ArrowDown' && !open && buttonBusy !== true) {
            event.preventDefault();
            setOpen(true);
          }
        }}
      >
        {buttonChildren}
      </button>
      {open && (
        <ul
          className={menuClassName}
          role="menu"
          id={menuId}
          aria-label={menuLabel}
          onKeyDown={onMenuKey}
        >
          {items.map((entry) => (
            <li key={entry.key} role="none">
              <button
                type="button"
                role={itemRole}
                aria-checked={
                  itemRole === 'menuitemradio'
                    ? entry.current === true
                    : undefined
                }
                className={itemClassName}
                onClick={(event) => {
                  event.stopPropagation();
                  close(refocusOnPick);
                  onPick(entry.key);
                }}
              >
                {entry.content}
              </button>
            </li>
          ))}
        </ul>
      )}
      {children}
    </div>
  );
}
