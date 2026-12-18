/*
 * Module Name
 *
 *      PublicText.tsx
 *
 * Reference
 *
 *      docs/architecture/site/public-site-values.md section 1
 *
 * Abstract
 *
 *      The changeable region texts on static pages: never a
 *      built-in value, so no stale text and no flash of an old one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { usePublicSite } from '../lib/public-site/use-public-site';

interface Props {
  /**
   * Which public site text to show: the Owner's cruising region, or the
   * computed region of the last public GPS fix.
   */
  readonly field: 'cruisingRegion' | 'region';
  /** Text before and after the value, only when there is one. */
  readonly prefix?: string;
  readonly suffix?: string;
  /**
   * What shows until the answer arrives, when the call failed, and when the
   * text is empty.
   */
  readonly empty?: string;
}

// The changeable region texts on static pages: never a built-in value, so no
// stale text and no flash of an old one.
export default function PublicText({
  field,
  prefix = '',
  suffix = '',
  empty = '',
}: Props) {
  const { known, values } = usePublicSite();
  const text = values[field];
  return <>{known && text !== '' ? `${prefix}${text}${suffix}` : empty}</>;
}
