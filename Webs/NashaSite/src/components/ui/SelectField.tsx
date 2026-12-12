// A labelled drop-down, the look of the Stats page's Year picker; the Passage picker on the phone uses it too.
import { useId } from 'react';

export interface SelectOption {
  value: string;
  label: string;
  disabled?: boolean;
}

interface Props {
  label: string;
  value: string;
  options: readonly SelectOption[];
  onChange: (value: string) => void;
  // Extra classes for the select itself, for example a taller touch target.
  selectClassName?: string;
  // The label is for screen readers only, where a heading beside the select already says what it chooses.
  hideLabel?: boolean;
}

export function SelectField({
  label,
  value,
  options,
  onChange,
  selectClassName = '',
  hideLabel = false,
}: Props) {
  const selectId = useId();
  return (
    <label htmlFor={selectId} className="flex items-center gap-2 text-sm font-medium">
      {hideLabel ? <span className="sr-only">{label}</span> : label}
      <select
        id={selectId}
        value={value}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        className={`rounded-lg border border-line bg-surface px-3 py-1.5 text-base focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent ${selectClassName}`.trimEnd()}
      >
        {options.map((option) => (
          <option key={option.value} value={option.value} disabled={option.disabled}>
            {option.label}
          </option>
        ))}
      </select>
    </label>
  );
}
