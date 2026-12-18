/*
 * Module Name
 *
 *      LinkedText.tsx
 *
 * Abstract
 *
 *      A note's text, with its https addresses as links (autolink.ts). Parts
 *      are React nodes, so the text is always escaped.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { splitLinks } from './autolink';

export function LinkedText({ text }: { text: string }) {
  return (
    <>
      {splitLinks(text).map((part, partIdx) =>
        part.kind === 'text' ? (
          part.text
        ) : (
          <a
            key={`${String(partIdx)}-${part.url}`}
            href={part.url}
            target="_blank"
            rel="noopener noreferrer nofollow"
          >
            {part.label}
            <span className="sr-only"> (opens in a new tab)</span>
          </a>
        ),
      )}
    </>
  );
}
