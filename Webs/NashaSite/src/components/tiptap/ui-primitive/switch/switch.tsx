/*
 * Module Name
 *
 *      switch.tsx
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
import { Switch as SwitchPrimitive } from '@base-ui/react/switch';

import { cn } from '@site/components/tiptap/tiptap-utils';

import './switch.scss';

function Switch({
  className,
  size = 'default',
  ...props
}: SwitchPrimitive.Root.Props & {
  size?: 'sm' | 'default' | undefined;
}) {
  return (
    <SwitchPrimitive.Root
      data-slot="tiptap-switch"
      data-size={size}
      className={cn('tiptap-switch', className)}
      {...props}
    >
      <SwitchPrimitive.Thumb
        data-slot="tiptap-switch-thumb"
        className="tiptap-switch-thumb"
      />
    </SwitchPrimitive.Root>
  );
}

export { Switch };
