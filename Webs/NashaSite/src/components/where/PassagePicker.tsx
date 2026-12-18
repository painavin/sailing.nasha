/*
 * Module Name
 *
 *      PassagePicker.tsx
 *
 * Abstract
 *
 *      The phone's Passage picker: an accordion row at the top of the card in
 *      place of the Passages list. It shows the open passage and opens into
 *      every loaded passage, newest first; choosing one does what a click on
 *      its list row does.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ReactNode } from 'react';
import { legTitle } from '../map/geo';
import { STAY_KIND_LABEL, stayTitle } from '../map/stay-kind';
import { StayKindIcon } from '../map/stay-kind-icons';
import { AccordionPicker, type AccordionItem } from '../ui/AccordionPicker';
import type { PassageItem } from './passage-items';
import { legSummaryLine, staySummaryLine } from './PassageCard';

// A Leg: a line between two points.
function LegIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      <circle cx="5" cy="18" r="2" />
      <circle cx="19" cy="6" r="2" />
      <path d="M7 17c6-1 2-7 8-10" />
    </svg>
  );
}

// Newest first, as the list shows them; the same title and one-line summary as
// the list's rows.
export function passageAccordionItems(
  items: readonly PassageItem[],
  timeZone: string,
): AccordionItem[] {
  return items
    .slice()
    .reverse()
    .map((item) =>
      item.type === 'leg'
        ? {
            id: item.id,
            label: legTitle(item.feature),
            meta: legSummaryLine(item.feature, timeZone),
            icon: <LegIcon />,
            kind: 'Leg',
          }
        : {
            id: item.id,
            label: stayTitle(item.stay),
            meta: staySummaryLine(item.stay, timeZone),
            icon: <StayKindIcon kind={item.stay.kind} />,
            kind: `Stay, ${STAY_KIND_LABEL[item.stay.kind].toLowerCase()}`,
          },
    );
}

interface Props {
  items: readonly PassageItem[];
  selectedId: string | null;
  // null: the open passage was chosen again, so none is open.
  onSelect: (id: string | null) => void;
  timeZone: string;
  // Passages for crew, Past passages for the public (with or without the
  // delay); the same word as the card heading.
  listLabel: string;
  // Load older passages, or the note that no more are shown.
  footer?: ReactNode;
}

export function PassagePicker({
  items,
  selectedId,
  onSelect,
  timeZone,
  listLabel,
  footer,
}: Props) {
  return (
    <AccordionPicker
      items={passageAccordionItems(items, timeZone)}
      selectedId={selectedId}
      onSelect={onSelect}
      allowDeselect
      label="Passage"
      listLabel={listLabel}
      placeholder="Pick a passage"
      footer={footer}
    />
  );
}
