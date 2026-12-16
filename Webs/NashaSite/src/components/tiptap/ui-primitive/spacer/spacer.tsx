/*
 * Module Name
 *
 *      spacer.tsx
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
export type SpacerOrientation = 'horizontal' | 'vertical';

export function Spacer({
  orientation = 'horizontal',
  size,
  style = {},
  ...props
}: React.ComponentProps<'div'> & {
  orientation?: SpacerOrientation | undefined;
  size?: string | number | undefined;
}) {
  const computedStyle = {
    ...style,
    ...(orientation === 'horizontal' && !size && { flex: 1 }),
    ...(size && {
      width: orientation === 'vertical' ? '1px' : size,
      height: orientation === 'horizontal' ? '1px' : size,
    }),
  };

  return <div {...props} style={computedStyle} />;
}
