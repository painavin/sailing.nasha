/*
 * Module Name
 *
 *      GeneralPlans.tsx
 *
 * Reference
 *
 *      docs/architecture/boat/boat-data.md section 1
 *
 * Abstract
 *
 *      The general plans text from the public site values;
 *      plain text only, never HTML or links.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { usePublicSite } from '../../lib/public-site/use-public-site';

// The general plans text from the public site values; plain text only, never
// HTML or links. The heading is always there; until an answer is known the text
// holds its space so the card does not jump.
export default function GeneralPlans() {
  const { known, values } = usePublicSite();
  const text = values.generalPlans;
  return (
    <div className="mt-5 min-w-0 border-t border-line pt-4">
      <p className="eyebrow text-ink-muted">General plans</p>
      {!known && <div className="mt-1.5 min-h-[3lh]" aria-hidden="true" />}
      {known && text !== '' && (
        <p className="mt-1.5 break-words" data-testid="general-plans">
          {text}
        </p>
      )}
    </div>
  );
}
