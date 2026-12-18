/*
 * Module Name
 *
 *      card.tsx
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
import { cn } from '@site/components/tiptap/tiptap-utils';
import '@site/components/tiptap/ui-primitive/card/card.scss';

const Card = forwardRef<HTMLDivElement, React.ComponentProps<'div'>>(
  ({ className, ...props }, ref) => {
    return (
      <div ref={ref} className={cn('tiptap-card', className)} {...props} />
    );
  },
);
Card.displayName = 'Card';

const CardHeader = forwardRef<HTMLDivElement, React.ComponentProps<'div'>>(
  ({ className, ...props }, ref) => {
    return (
      <div
        ref={ref}
        className={cn('tiptap-card-header', className)}
        {...props}
      />
    );
  },
);
CardHeader.displayName = 'CardHeader';

const CardBody = forwardRef<HTMLDivElement, React.ComponentProps<'div'>>(
  ({ className, ...props }, ref) => {
    return (
      <div ref={ref} className={cn('tiptap-card-body', className)} {...props} />
    );
  },
);
CardBody.displayName = 'CardBody';

const CardItemGroup = forwardRef<
  HTMLDivElement,
  React.ComponentProps<'div'> & {
    orientation?: 'horizontal' | 'vertical' | undefined;
  }
>(({ className, orientation = 'vertical', ...props }, ref) => {
  return (
    <div
      ref={ref}
      data-orientation={orientation}
      className={cn('tiptap-card-item-group', className)}
      {...props}
    />
  );
});
CardItemGroup.displayName = 'CardItemGroup';

const CardGroupLabel = forwardRef<HTMLDivElement, React.ComponentProps<'div'>>(
  ({ className, ...props }, ref) => {
    return (
      <div
        ref={ref}
        className={cn('tiptap-card-group-label', className)}
        {...props}
      />
    );
  },
);
CardGroupLabel.displayName = 'CardGroupLabel';

const CardFooter = forwardRef<HTMLDivElement, React.ComponentProps<'div'>>(
  ({ className, ...props }, ref) => {
    return (
      <div
        ref={ref}
        className={cn('tiptap-card-footer', className)}
        {...props}
      />
    );
  },
);
CardFooter.displayName = 'CardFooter';

export {
  Card,
  CardHeader,
  CardFooter,
  CardBody,
  CardItemGroup,
  CardGroupLabel,
};
