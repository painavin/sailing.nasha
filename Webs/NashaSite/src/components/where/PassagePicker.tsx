// The phone's Passage picker: a drop-down at the top right of the map in place of the Passages list. Choosing one does
// what a click on its row does (it opens and the map goes to it); the list is hidden below the lg breakpoint.
import { legTitle } from '../map/geo';
import { stayLabel } from '../map/stay-kind';
import { SelectField, type SelectOption } from '../ui/SelectField';
import type { PassageItem } from './passage-items';
import { boatDay } from './playback';

const NONE_PICKED = '';

// Newest first, as the list shows them; only what the list's rows already show.
export function passageOptions(
  items: readonly PassageItem[],
  selectedId: string | null,
  timeZone: string,
): SelectOption[] {
  const options: SelectOption[] = items
    .slice()
    .reverse()
    .map((item) => {
      const name =
        item.type === 'leg'
          ? legTitle(item.feature)
          : stayLabel(item.stay.kind, false, item.stay.place);
      return { value: item.id, label: `${name} · ${boatDay(item.startedAt, timeZone)}` };
    });
  return selectedId === null
    ? [{ value: NONE_PICKED, label: 'Pick a passage', disabled: true }, ...options]
    : options;
}

interface Props {
  items: readonly PassageItem[];
  selectedId: string | null;
  onSelect: (id: string) => void;
  timeZone: string;
  // Passages for crew, Past passages for the public; the same word as the list's heading.
  label: string;
}

export function PassagePicker({ items, selectedId, onSelect, timeZone, label }: Props) {
  return (
    <SelectField
      label={label}
      value={selectedId ?? NONE_PICKED}
      options={passageOptions(items, selectedId, timeZone)}
      onChange={onSelect}
      hideLabel
      selectClassName="min-h-11 max-w-36"
    />
  );
}
