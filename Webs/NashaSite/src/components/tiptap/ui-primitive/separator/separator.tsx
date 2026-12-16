/*
 * Module Name
 *
 *      separator.tsx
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
import '@site/components/tiptap/ui-primitive/separator/separator.scss';
import { cn } from '@site/components/tiptap/tiptap-utils';

export type Orientation = 'horizontal' | 'vertical';

export function Separator({
  decorative,
  orientation = 'vertical',
  className,
  ...props
}: React.ComponentProps<'div'> & {
  orientation?: Orientation | undefined;
  decorative?: boolean | undefined;
}) {
  const ariaOrientation = orientation === 'vertical' ? orientation : undefined;
  const semanticProps = decorative
    ? { role: 'none' }
    : { 'aria-orientation': ariaOrientation, role: 'separator' };

  return (
    <div
      className={cn('tiptap-separator', className)}
      data-orientation={orientation}
      {...semanticProps}
      {...props}
    />
  );
}
