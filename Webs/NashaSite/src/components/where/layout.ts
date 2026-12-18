/*
 * Module Name
 *
 *      layout.ts
 *
 * Abstract
 *
 *      The one grid of /where-we-are, shared by the public cards and the crew
 *      cards so the two audiences fill exactly the same boxes and nothing moves
 *      when the audience is decided.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Desktop is 12 columns; below lg it is one column in DOM order: Season, Map,
// Passage, Play, How we share.
export const GRID = 'mt-9 grid grid-cols-1 gap-5 lg:grid-cols-12';

export const SLOT = {
  season: 'min-w-0 lg:col-span-4 lg:col-start-1 lg:row-start-1',
  map: 'min-w-0 lg:col-span-8 lg:col-start-5 lg:row-span-2 lg:row-start-1',
  // Relative, so the card inside can fill the two rows it spans without adding
  // to the row heights. Below lg the Passages list and the Play card are
  // replaced by the map's Passage picker and Play ribbon.
  passage:
    'relative min-w-0 max-lg:hidden lg:col-span-4 lg:col-start-1 lg:row-span-2 lg:row-start-2',
  play: 'min-w-0 max-lg:hidden lg:col-span-8 lg:col-start-5 lg:row-start-3',
  privacy: 'min-w-0 lg:col-span-12 lg:row-start-4',
} as const;

// The titled card of the Stats page's season timelapse; the phone's Passage
// card on Where we are wears the same.
export const TITLED_CARD = {
  box: 'rounded-[20px] border border-line bg-surface p-5 sm:p-6',
  header: 'flex flex-wrap items-center justify-between gap-3',
  title: 'text-xl font-semibold tracking-tight',
  facts: 'mt-1 text-sm text-ink-muted tabular-nums',
} as const;

const CARD = 'rounded-[20px] border border-line bg-surface';

export const FRAME = {
  map: 'relative h-[min(62dvh,560px)] min-h-[340px] overflow-hidden rounded-[20px] border border-line bg-surface lg:h-[min(72dvh,680px)]',
  // A fixed 26 rem on small screens; on desktop it fills its cell (the rows
  // beside the map and the Play card).
  passage: `flex h-[26rem] flex-col overflow-hidden ${CARD} lg:absolute lg:inset-0 lg:h-auto`,
  // Fixed so the empty public card and the crew card are the same size at every
  // width.
  play: `h-[19rem] overflow-hidden p-5 sm:h-[12.5rem] ${CARD}`,
} as const;

// On the wrapper of the crew cards, so the island can tell whether the roles
// check has shown it.
export const CREW_CARDS_ATTRIBUTE = 'data-crew-cards';

// The same for the public cards, which the roles check hides from crew.
export const PUBLIC_CARDS_ATTRIBUTE = 'data-public-cards';
