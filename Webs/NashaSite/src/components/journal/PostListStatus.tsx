/*
 * Module Name
 *
 *      PostListStatus.tsx
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 8
 *
 * Abstract
 *
 *      The one polite live line of a post list ("10 more posts loaded."),
 *      always in the page so it is announced when its words change.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export function PostListStatus({ announcement }: { announcement: string }) {
  return (
    <p className="sr-only" role="status" aria-live="polite">
      {announcement}
    </p>
  );
}
