/*
 * Module Name
 *
 *      textarea.tsx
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
import { cn } from '@site/components/tiptap/tiptap-utils';
import './textarea.scss';

function Textarea({ className, ...props }: React.ComponentProps<'textarea'>) {
  return (
    <textarea
      data-slot="tiptap-textarea"
      className={cn('tiptap-textarea', className)}
      {...props}
    />
  );
}

export { Textarea };
