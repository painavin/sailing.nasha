/*
 * Module Name
 *
 *      badge.tsx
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
import { forwardRef } from 'react';
import '@site/components/tiptap/ui-primitive/badge/badge-colors.scss';
import '@site/components/tiptap/ui-primitive/badge/badge-group.scss';
import '@site/components/tiptap/ui-primitive/badge/badge.scss';

/** The same four steps as the button, so the two line up side by side. */
export type BadgeSize = 'small' | 'compact' | 'default' | 'large';

export interface BadgeProps extends React.HTMLAttributes<HTMLDivElement> {
  variant?:
    'ghost' | 'white' | 'gray' | 'green' | 'yellow' | 'default' | undefined;
  size?: BadgeSize | undefined;
  appearance?: 'default' | 'subdued' | 'emphasized' | undefined;
  trimText?: boolean | undefined;
}

export const Badge = forwardRef<HTMLDivElement, BadgeProps>(
  (
    {
      variant,
      size = 'default',
      appearance = 'default',
      trimText = false,
      className,
      children,
      ...props
    },
    ref,
  ) => {
    return (
      <div
        ref={ref}
        className={`tiptap-badge ${className || ''}`}
        data-style={variant}
        data-size={size}
        data-appearance={appearance}
        data-text-trim={trimText ? 'on' : 'off'}
        {...props}
      >
        {children}
      </div>
    );
  },
);

Badge.displayName = 'Badge';

export default Badge;
