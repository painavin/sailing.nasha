/*
 * Module Name
 *
 *      input.tsx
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
import '@site/components/tiptap/ui-primitive/input/input.scss';

function Input({ className, type, ...props }: React.ComponentProps<'input'>) {
  return (
    <input
      type={type}
      data-slot="tiptap-input"
      className={cn('tiptap-input', className)}
      {...props}
    />
  );
}

export { Input };
