/*
 * Module Name
 *
 *      chevron-up-icon.tsx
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
import { memo } from 'react';
import { ChevronDownIcon } from '@site/components/tiptap/icons/chevron-down-icon';

type SvgProps = React.ComponentPropsWithoutRef<'svg'>;

export const ChevronUpIcon = memo(
  ({ className, style, ...props }: SvgProps) => {
    return (
      <ChevronDownIcon
        className={className}
        style={{
          transform: 'rotate(180deg)',
          transformOrigin: '50% 50%',
          ...style,
        }}
        {...props}
      />
    );
  },
);

ChevronUpIcon.displayName = 'ChevronUpIcon';
